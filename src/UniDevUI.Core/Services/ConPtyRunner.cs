using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using UniDevUI.Core.Models;

namespace UniDevUI.Core.Services;

public sealed class ConPtyLaunchException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class WingetExitException(int exitCode, string message) : Exception(message)
{
    public int ExitCode { get; } = exitCode;
}

public static partial class ConPtyRunner
{
    private const uint ExtendedStartupInfoPresent = 0x00080000;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint StartfUseShowWindow = 0x00000001;
    private const uint PipeBufferBytes = 65536;
    private const int ReadBufferBytes = 16384;
    private const int MaxPendingCharsWithoutBreak = 4096;
    private const double ProgressThrottleSeconds = 0.15;
    private const ushort SwHide = 0;
    private const uint Infinite = 0xFFFFFFFF;
    private static readonly nint ProcThreadAttributePseudoConsole = 0x00020016;
    private static readonly byte[] CursorPosReplyBytes = Encoding.ASCII.GetBytes("\x1b[1;1R");

    [GeneratedRegex(@"\x1b\[[0-9;]*[HfGKJ]")]
    private static partial Regex VtFrameBreakRegex();

    [GeneratedRegex(@"\x1b\][^\x07\x1b]*(?:\x07|\x1b\\)|\x1b\[[0-9;?]*[ -/]*[@-~]|\x1b[@-Z\\-_]")]
    private static partial Regex AnsiSeqRegex();

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*(B|KB|KiB|MB|MiB|GB|GiB)\s*/\s*(\d+(?:[.,]\d+)?)\s*(B|KB|KiB|MB|MiB|GB|GiB)", RegexOptions.IgnoreCase)]
    private static partial Regex WingetRatioRegex();

    [GeneratedRegex(@"^[█▒░\s]*(\d+(?:[.,]\d+)?)\s*(B|KB|KiB|MB|MiB|GB|GiB)[█▒░\s]*$", RegexOptions.IgnoreCase)]
    private static partial Regex WingetSingleBytesRegex();

    [GeneratedRegex(@"^[█▒░\s]*(\d{1,3}(?:\.\d+)?)\s*%[█▒░\s]*$")]
    private static partial Regex WingetPctOnlyRegex();

    [GeneratedRegex(@"\b(\d{1,3}(?:\.\d+)?)\s*%")]
    private static partial Regex WingetPctRegex();

    [GeneratedRegex(@"^[█▒░\s]*(?:[.,]?\d+(?:[.,]\d*)?(?:\s*(?:B|KB|KiB|MB|MiB|GB|GiB|%|/))?|(?:B|KB|KiB|MB|MiB|GB|GiB|%|/))[█▒░\s]*$", RegexOptions.IgnoreCase)]
    private static partial Regex ProgressFragmentRegex();

    public static string StripAnsi(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }
        return AnsiSeqRegex().Replace(text, string.Empty);
    }

    public static List<string> SplitConsoleFrames(string chunk)
    {
        if (string.IsNullOrEmpty(chunk))
        {
            return [];
        }

        var broken = VtFrameBreakRegex().Replace(chunk, "\n");
        var cleaned = AnsiSeqRegex().Replace(broken, string.Empty)
            .Replace("\r\n", "\n")
            .Replace("\r", "\n");

        var rawLines = cleaned.Split('\n');
        var output = new List<string>(rawLines.Length);
        foreach (var line in rawLines)
        {
            var sb = new StringBuilder(line.Length);
            foreach (var ch in line)
            {
                if (ch >= 0x20 || ch == '\t')
                {
                    sb.Append(ch);
                }
            }
            var trimmed = sb.ToString().Trim();
            if (!string.IsNullOrEmpty(trimmed))
            {
                output.Add(trimmed);
            }
        }
        return output;
    }

    /// <summary>
    /// Extracts all complete console frames from a ConPTY stream buffer.
    /// Flushes immediately on CR/LF as well as VT cursor-positioning / erase breaks
    /// so ConPTY progress bars that redraw without CR/LF never stall in O(N^2) buffering.
    /// </summary>
    public static string ExtractReadyConsoleChunk(StringBuilder pending)
    {
        if (pending.Length == 0)
        {
            return string.Empty;
        }

        var chunk = pending.ToString();
        var splitEnd = -1;

        var lastLineBreak = chunk.LastIndexOfAny(['\r', '\n']);
        if (lastLineBreak >= 0)
        {
            splitEnd = lastLineBreak + 1;
        }

        // ConPTY Windows 11 sering menggambar ulang progress bar winget memakai VT cursor/erase (\x1b[...H/G/K/J) tanpa CR/LF.
        var vtMatches = VtFrameBreakRegex().Matches(chunk);
        if (vtMatches.Count > 0)
        {
            var lastVt = vtMatches[^1];
            var vtEnd = lastVt.Index + lastVt.Length;
            if (vtEnd > splitEnd)
            {
                splitEnd = vtEnd;
            }
        }

        if (splitEnd <= 0)
        {
            if (chunk.Length < MaxPendingCharsWithoutBreak)
            {
                return string.Empty;
            }

            // Batasi ukuran buffer bila output panjang tidak mengandung CR/LF atau VT break, tanpa memotong ESC sequence di ekor.
            splitEnd = FindSafeEscapeSplitEnd(chunk);
            if (splitEnd <= 0)
            {
                return string.Empty;
            }
        }

        var ready = chunk[..splitEnd];
        pending.Clear();
        if (splitEnd < chunk.Length)
        {
            pending.Append(chunk, splitEnd, chunk.Length - splitEnd);
        }
        return ready;
    }

    private static int FindSafeEscapeSplitEnd(string chunk)
    {
        var scanStart = Math.Max(0, chunk.Length - 32);
        var lastEsc = chunk.LastIndexOf('\x1b');
        if (lastEsc >= scanStart)
        {
            var hasTerminator = false;
            for (var i = lastEsc + 1; i < chunk.Length; i++)
            {
                var c = chunk[i];
                if (i > lastEsc + 1 && c >= '@' && c <= '~')
                {
                    hasTerminator = true;
                    break;
                }
            }
            if (!hasTerminator)
            {
                return lastEsc;
            }
        }
        return chunk.Length;
    }

    public static bool ShouldEmitThrottledProgress(
        double nowSec,
        double lastPushSec,
        double percent,
        long downloaded,
        long total,
        double minIntervalSec = ProgressThrottleSeconds)
    {
        var isComplete = percent >= 99.99 || (total > 0 && downloaded >= total);
        return lastPushSec < 0 || isComplete || (nowSec - lastPushSec) >= minIntervalSec;
    }

    public static (long Downloaded, long Total, double Percent, bool Ok) ParseWingetProgressLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return (0, 0, 0, false);
        }

        var ratioMatch = WingetRatioRegex().Match(line);
        if (ratioMatch.Success &&
            TryParseLocaleDouble(ratioMatch.Groups[1].Value, out var dlVal) &&
            TryParseLocaleDouble(ratioMatch.Groups[3].Value, out var totVal) &&
            totVal > 0)
        {
            var dlBytes = (long)(dlVal * UnitMultiplier(ratioMatch.Groups[2].Value));
            var totBytes = (long)(totVal * UnitMultiplier(ratioMatch.Groups[4].Value));
            if (totBytes > 0)
            {
                if (dlBytes > totBytes)
                {
                    dlBytes = totBytes;
                }
                var pct = dlBytes * 100.0 / totBytes;
                return (dlBytes, totBytes, pct, true);
            }
        }

        var singleMatch = WingetSingleBytesRegex().Match(line);
        if (singleMatch.Success &&
            TryParseLocaleDouble(singleMatch.Groups[1].Value, out var singleVal) &&
            singleVal >= 0)
        {
            var dlBytes = (long)(singleVal * UnitMultiplier(singleMatch.Groups[2].Value));
            return (dlBytes, -1, -1, true);
        }

        if (((line.Contains('█') || line.Contains('▒') || line.Contains('░')) && WingetPctRegex().IsMatch(line)) ||
            WingetPctOnlyRegex().IsMatch(line))
        {
            var pctMatch = WingetPctRegex().Match(line);
            if (pctMatch.Success &&
                double.TryParse(pctMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var pct) &&
                pct >= 0 && pct <= 100)
            {
                return (0, 0, pct, true);
            }
        }

        return (0, 0, 0, false);
    }

    public static bool IsMeaningfulWingetLine(string? line)
    {
        var trimmed = (line ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed is "-" or "\\" or "|" or "/")
        {
            return false;
        }
        if (trimmed.Contains('█') || trimmed.Contains('▒') || trimmed.Contains('░'))
        {
            return false;
        }
        if (WingetRatioRegex().IsMatch(trimmed) ||
            WingetSingleBytesRegex().IsMatch(trimmed) ||
            WingetPctOnlyRegex().IsMatch(trimmed) ||
            ProgressFragmentRegex().IsMatch(trimmed))
        {
            return false;
        }
        return true;
    }

    public static readonly TimeSpan DefaultConPtyTimeout = TimeSpan.FromMinutes(30);

    public static async Task RunWithConPtyAsync(
        string detailPrefix,
        long knownTotal,
        BiLogger? log,
        Action<ProgressEvent>? onProgress,
        string exe,
        IReadOnlyList<string> args,
        CancellationToken ct = default,
        TimeSpan? timeout = null)
    {
        var effectiveTimeout = timeout ?? DefaultConPtyTimeout;
        nint inRead = 0, inWrite = 0, outRead = 0, outWrite = 0;
        nint hPc = 0;
        nint attrList = 0;
        nint hProcess = 0;
        uint childPid = 0;
        var handleLock = new object();

        void ClosePseudoConsoleAndInputOnce()
        {
            nint pcToClose;
            nint inToClose;
            lock (handleLock)
            {
                pcToClose = hPc;
                hPc = 0;
                inToClose = inWrite;
                inWrite = 0;
            }
            if (pcToClose != 0)
            {
                ClosePseudoConsole(pcToClose);
            }
            if (inToClose != 0)
            {
                CloseHandle(inToClose);
            }
        }

        void TerminateChildTree()
        {
            var pid = childPid;
            if (pid != 0)
            {
                try
                {
                    using var p = Process.GetProcessById(unchecked((int)pid));
                    p.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Process may have already exited or access denied; fall back to handle terminate.
                }
            }

            lock (handleLock)
            {
                if (hProcess != 0)
                {
                    TerminateProcess(hProcess, 1);
                }
            }
        }

        try
        {
            if (!CreatePipe(out inRead, out inWrite, 0, PipeBufferBytes))
            {
                throw new ConPtyLaunchException($"CreatePipe(in) failed: {Marshal.GetLastWin32Error()}");
            }
            if (!CreatePipe(out outRead, out outWrite, 0, PipeBufferBytes))
            {
                throw new ConPtyLaunchException($"CreatePipe(out) failed: {Marshal.GetLastWin32Error()}");
            }

            var hr = CreatePseudoConsole(new Coord { X = 160, Y = 40 }, inRead, outWrite, 0, out hPc);
            if (hr != 0 || hPc == 0)
            {
                throw new ConPtyLaunchException($"CreatePseudoConsole failed: 0x{hr:X}");
            }

            CloseHandle(inRead);
            inRead = 0;
            CloseHandle(outWrite);
            outWrite = 0;

            nint attrSize = 0;
            InitializeProcThreadAttributeList(0, 1, 0, ref attrSize);
            attrList = Marshal.AllocHGlobal(attrSize);
            if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref attrSize))
            {
                throw new ConPtyLaunchException($"InitializeProcThreadAttributeList failed: {Marshal.GetLastWin32Error()}");
            }

            if (!UpdateProcThreadAttribute(
                    attrList,
                    0,
                    ProcThreadAttributePseudoConsole,
                    hPc,
                    (nint)IntPtr.Size,
                    0,
                    0))
            {
                throw new ConPtyLaunchException($"UpdateProcThreadAttribute failed: {Marshal.GetLastWin32Error()}");
            }

            var cmdLine = BuildWindowsCommandLine(exe, args);
            var si = new StartupInfoEx
            {
                StartupInfo = new StartupInfo
                {
                    cb = Marshal.SizeOf<StartupInfoEx>(),
                    // Jangan pasang STARTF_USESTDHANDLES saat memakai PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE dengan handle std null.
                    dwFlags = StartfUseShowWindow,
                    wShowWindow = SwHide,
                },
                lpAttributeList = attrList,
            };

            if (!CreateProcessW(
                    null,
                    cmdLine,
                    0,
                    0,
                    false,
                    ExtendedStartupInfoPresent | CreateUnicodeEnvironment,
                    0,
                    null,
                    ref si,
                    out var pi))
            {
                throw new ConPtyLaunchException($"CreateProcessW({Path.GetFileName(exe)}) failed: {Marshal.GetLastWin32Error()}");
            }

            hProcess = pi.hProcess;
            childPid = pi.dwProcessId;
            CloseHandle(pi.hThread);
            DeleteProcThreadAttributeList(attrList);
            Marshal.FreeHGlobal(attrList);
            attrList = 0;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (effectiveTimeout > TimeSpan.Zero && effectiveTimeout != Timeout.InfiniteTimeSpan)
            {
                timeoutCts.CancelAfter(effectiveTimeout);
            }

            using var ctReg = timeoutCts.Token.Register(() =>
            {
                TerminateChildTree();
                ClosePseudoConsoleAndInputOnce();
            });

            var exitCodeTask = Task.Run(() =>
            {
                var procHandle = Volatile.Read(ref hProcess);
                if (procHandle != 0)
                {
                    WaitForSingleObject(procHandle, Infinite);
                    GetExitCodeProcess(procHandle, out var code);
                    ClosePseudoConsoleAndInputOnce();
                    return unchecked((int)code);
                }
                ClosePseudoConsoleAndInputOnce();
                return -1;
            }, CancellationToken.None);

            void ReplyCursorPositionQuery()
            {
                lock (handleLock)
                {
                    if (inWrite != 0)
                    {
                        WriteFile(inWrite, CursorPosReplyBytes, (uint)CursorPosReplyBytes.Length, out _, 0);
                    }
                }
            }

            var safeOut = new SafeFileHandle(Interlocked.Exchange(ref outRead, 0), ownsHandle: true);
            var readerTask = Task.Run(() =>
            {
                using (safeOut)
                {
                    using var fs = new FileStream(safeOut, FileAccess.Read, ReadBufferBytes, isAsync: false);
                    var state = new WingetStreamState(detailPrefix, knownTotal, log, onProgress);
                    var buf = new byte[ReadBufferBytes];
                    var pending = new StringBuilder(ReadBufferBytes);
                    var decoder = Encoding.UTF8.GetDecoder();
                    var charBuf = new char[ReadBufferBytes];
                    var dsrTail = string.Empty;

                    while (!timeoutCts.IsCancellationRequested)
                    {
                        int read;
                        try
                        {
                            read = fs.Read(buf, 0, buf.Length);
                        }
                        catch (Exception ex) when (ex is IOException or ObjectDisposedException && timeoutCts.IsCancellationRequested)
                        {
                            break;
                        }
                        if (read <= 0)
                        {
                            break;
                        }
                        var chars = decoder.GetChars(buf, 0, read, charBuf, 0);
                        if (chars > 0)
                        {
                            var slice = new string(charBuf, 0, chars);
                            var probe = dsrTail.Length > 0 ? dsrTail + slice : slice;
                            // Balas query posisi kursor VT (\x1b[6n) agar conhost tidak menunggu timeout di awal sesi ConPTY.
                            if (probe.Contains("\x1b[6n", StringComparison.Ordinal) ||
                                probe.Contains("\x1b[?6n", StringComparison.Ordinal))
                            {
                                ReplyCursorPositionQuery();
                            }
                            dsrTail = slice.Length >= 5 ? slice[^5..] : probe[^Math.Min(5, probe.Length)..];

                            pending.Append(charBuf, 0, chars);
                            var ready = ExtractReadyConsoleChunk(pending);
                            if (ready.Length > 0)
                            {
                                foreach (var frame in SplitConsoleFrames(ready))
                                {
                                    state.HandleLine(frame);
                                }
                            }
                        }
                    }

                    if (pending.Length > 0 && !timeoutCts.IsCancellationRequested)
                    {
                        foreach (var frame in SplitConsoleFrames(pending.ToString()))
                        {
                            state.HandleLine(frame);
                        }
                    }
                }
            }, CancellationToken.None);

            await Task.WhenAll(readerTask, exitCodeTask).ConfigureAwait(false);
            var exitCode = await exitCodeTask.ConfigureAwait(false);

            if (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                throw new TimeoutException($"winget command timed out after {effectiveTimeout.TotalMinutes:0.#} minutes.");
            }
            ct.ThrowIfCancellationRequested();

            if (exitCode != 0)
            {
                throw new WingetExitException(exitCode, $"winget exited with code {exitCode} (0x{unchecked((uint)exitCode):X})");
            }
        }
        finally
        {
            if (attrList != 0)
            {
                DeleteProcThreadAttributeList(attrList);
                Marshal.FreeHGlobal(attrList);
            }
            ClosePseudoConsoleAndInputOnce();
            if (inRead != 0) CloseHandle(inRead);
            if (outRead != 0) CloseHandle(outRead);
            if (outWrite != 0) CloseHandle(outWrite);
            lock (handleLock)
            {
                if (hProcess != 0)
                {
                    CloseHandle(hProcess);
                    hProcess = 0;
                }
            }
        }
    }

    private sealed class WingetStreamState(
        string detailPrefix,
        long knownTotal,
        BiLogger? log,
        Action<ProgressEvent>? onProgress)
    {
        private long _knownTotal = knownTotal;
        private string _lastLogged = string.Empty;
        private readonly Stopwatch _sw = Stopwatch.StartNew();
        private double _startSec = -1;
        private long _firstBytes;
        private double _lastEmitSec;
        private double _lastProgressPushSec = -1;
        private long _lastBytes;
        private double _lastSpeed;

        public void HandleLine(string line)
        {
            var (dl, tot, pct, ok) = ParseWingetProgressLine(line);
            if (ok)
            {
                if (tot > 0)
                {
                    _knownTotal = tot;
                }
                else if (_knownTotal > 0)
                {
                    tot = _knownTotal;
                    if (dl > 0)
                    {
                        if (dl > tot) dl = tot;
                        pct = dl * 100.0 / tot;
                    }
                    else if (pct >= 0)
                    {
                        dl = (long)(tot * (pct / 100.0));
                    }
                }

                if (onProgress is not null)
                {
                    var nowSec = _sw.Elapsed.TotalSeconds;
                    if (dl > 0)
                    {
                        if (_startSec < 0)
                        {
                            _startSec = nowSec;
                            _firstBytes = dl;
                            _lastEmitSec = nowSec;
                            _lastBytes = dl;
                        }
                        var dt = nowSec - _lastEmitSec;
                        if (dl > _lastBytes && dt >= 0.65)
                        {
                            var instSpeed = (dl - _lastBytes) / dt;
                            _lastSpeed = _lastSpeed == 0 ? instSpeed : 0.6 * _lastSpeed + 0.4 * instSpeed;
                            _lastEmitSec = nowSec;
                            _lastBytes = dl;
                        }
                        else if (_lastSpeed == 0 && dl > _firstBytes)
                        {
                            var elapsed = nowSec - _startSec;
                            if (elapsed >= 0.3)
                            {
                                _lastSpeed = (dl - _firstBytes) / elapsed;
                            }
                        }
                    }

                    // Throttle pembaruan progres UI per 150 ms agar UI thread tidak dibanjiri frame ConPTY.
                    if (ShouldEmitThrottledProgress(nowSec, _lastProgressPushSec, pct, dl, tot))
                    {
                        _lastProgressPushSec = nowSec;
                        onProgress(new ProgressEvent(
                            Stage: "download",
                            Percent: pct,
                            Downloaded: dl,
                            Total: tot > 0 ? tot : -1,
                            SpeedBps: _lastSpeed,
                            Detail: detailPrefix));
                    }
                }
                return;
            }

            if (!IsMeaningfulWingetLine(line))
            {
                return;
            }

            if (onProgress is not null &&
                (line.Contains("starting package install", StringComparison.OrdinalIgnoreCase) ||
                 line.Contains("successfully verified installer hash", StringComparison.OrdinalIgnoreCase)))
            {
                _lastProgressPushSec = -1;
                onProgress(new ProgressEvent("install", -1, Detail: detailPrefix));
            }

            if (line == _lastLogged)
            {
                return;
            }
            _lastLogged = line;
            log?.Invoke("STDOUT", line, line);
        }
    }

    private static bool TryParseLocaleDouble(string raw, out double value) =>
        double.TryParse(raw.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static double UnitMultiplier(string unit) => unit.Trim().ToUpperInvariant() switch
    {
        "B" => 1,
        "KB" or "KIB" => 1024,
        "MB" or "MIB" => 1024 * 1024,
        "GB" or "GIB" => 1024.0 * 1024 * 1024,
        _ => 1,
    };

    private static string BuildWindowsCommandLine(string exe, IReadOnlyList<string> args)
    {
        var sb = new StringBuilder();
        AppendQuotedArg(sb, exe);
        foreach (var arg in args)
        {
            sb.Append(' ');
            AppendQuotedArg(sb, arg);
        }
        return sb.ToString();
    }

    private static void AppendQuotedArg(StringBuilder sb, string arg)
    {
        if (string.IsNullOrEmpty(arg))
        {
            sb.Append("\"\"");
            return;
        }
        if (arg.IndexOfAny([' ', '\t', '"']) < 0)
        {
            sb.Append(arg);
            return;
        }
        sb.Append('"');
        var backslashes = 0;
        foreach (var ch in arg)
        {
            if (ch == '\\')
            {
                backslashes++;
            }
            else if (ch == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
                backslashes = 0;
            }
            else
            {
                sb.Append('\\', backslashes);
                sb.Append(ch);
                backslashes = 0;
            }
        }
        sb.Append('\\', backslashes * 2);
        sb.Append('"');
    }

    // --- Win32 ConPTY P/Invoke ---

    [StructLayout(LayoutKind.Sequential)]
    private struct Coord
    {
        public short X;
        public short Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public uint dwFlags;
        public ushort wShowWindow;
        public ushort cbReserved2;
        public nint lpReserved2;
        public nint hStdInput;
        public nint hStdOutput;
        public nint hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public StartupInfo StartupInfo;
        public nint lpAttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint hProcess;
        public nint hThread;
        public uint dwProcessId;
        public uint dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(out nint hReadPipe, out nint hWritePipe, nint lpPipeAttributes, uint nSize);

    [DllImport("kernel32.dll")]
    private static extern int CreatePseudoConsole(Coord size, nint hInput, nint hOutput, uint dwFlags, out nint phPC);

    [DllImport("kernel32.dll")]
    private static extern void ClosePseudoConsole(nint hPC);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(nint lpAttributeList, int dwAttributeCount, uint dwFlags, ref nint lpSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(
        nint lpAttributeList,
        uint dwFlags,
        nint attribute,
        nint lpValue,
        nint cbSize,
        nint lpPreviousValue,
        nint lpReturnSize);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(nint lpAttributeList);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(
        string? lpApplicationName,
        string lpCommandLine,
        nint lpProcessAttributes,
        nint lpThreadAttributes,
        bool bInheritHandles,
        uint dwCreationFlags,
        nint lpEnvironment,
        string? lpCurrentDirectory,
        ref StartupInfoEx lpStartupInfo,
        out ProcessInformation lpProcessInformation);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(nint hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(nint hProcess, out uint lpExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(nint hProcess, uint uExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(
        nint hFile,
        byte[] lpBuffer,
        uint nNumberOfBytesToWrite,
        out uint lpNumberOfBytesWritten,
        nint lpOverlapped);
}

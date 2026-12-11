using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using SkiaSharp;
using UniDevUI.Core.Services;

namespace UniDevUI.App.Services;

/// <summary>
/// Extracts crisp RGBA Avalonia bitmaps from installed Windows application icons:
/// - MSIX / Store PNG/SVG assets directly from disk
/// - Win32 .exe / .dll / .ico icons via PrivateExtractIconsW + GetDIBits (zero GDI leaks)
/// </summary>
internal static class WindowsSystemIconExtractor
{
    private const int MaxDirectImageBytes = 4 * 1024 * 1024;
    private const uint BiRgb = 0;
    private const uint DibRgbColors = 0;

    public static Bitmap? TryExtractBitmap(SystemIconReference iconRef, Func<byte[], Bitmap?> decodeImageBytes)
    {
        if (string.IsNullOrWhiteSpace(iconRef.FilePath) || !File.Exists(iconRef.FilePath))
        {
            return null;
        }

        if (iconRef.IsImageFile)
        {
            try
            {
                var info = new FileInfo(iconRef.FilePath);
                if (info.Length is <= 0 or > MaxDirectImageBytes)
                {
                    return null;
                }
                var bytes = File.ReadAllBytes(iconRef.FilePath);
                return decodeImageBytes(bytes);
            }
            catch
            {
                return null;
            }
        }

        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            int[] preferredSizes = [64, 48, 32];
            foreach (var size in preferredSizes)
            {
                var extracted = PrivateExtractIconsW(
                    iconRef.FilePath,
                    iconRef.IconIndex,
                    size,
                    size,
                    out var hIcon,
                    out _,
                    1,
                    0);

                if (extracted == 0 || extracted == uint.MaxValue || hIcon == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    var bmp = ConvertHIconToAvaloniaBitmap(hIcon);
                    if (bmp is not null)
                    {
                        return bmp;
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }
        catch
        {
            // Non-fatal fallback to next icon source.
        }

        return null;
    }

    private static Bitmap? ConvertHIconToAvaloniaBitmap(IntPtr hIcon)
    {
        if (!GetIconInfo(hIcon, out var iconInfo))
        {
            return null;
        }

        var hdc = IntPtr.Zero;
        try
        {
            var colorBitmap = iconInfo.hbmColor;
            var maskBitmap = iconInfo.hbmMask;
            if (colorBitmap == IntPtr.Zero && maskBitmap == IntPtr.Zero)
            {
                return null;
            }

            int width;
            int height;
            if (colorBitmap != IntPtr.Zero)
            {
                if (GetObjectW(colorBitmap, Marshal.SizeOf<Win32Bitmap>(), out var bm) == 0 ||
                    bm.bmWidth <= 0 || bm.bmHeight <= 0)
                {
                    return null;
                }
                width = bm.bmWidth;
                height = bm.bmHeight;
            }
            else
            {
                if (GetObjectW(maskBitmap, Marshal.SizeOf<Win32Bitmap>(), out var bm) == 0 ||
                    bm.bmWidth <= 0 || bm.bmHeight <= 1)
                {
                    return null;
                }
                width = bm.bmWidth;
                height = bm.bmHeight / 2;
            }

            if (width > 512 || height > 512)
            {
                return null;
            }

            hdc = GetDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero)
            {
                return null;
            }

            var pixels = new byte[width * height * 4];
            var bmi = new BitmapInfoHeader
            {
                biSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                biWidth = width,
                biHeight = -height, // top-down DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BiRgb,
            };

            if (colorBitmap != IntPtr.Zero)
            {
                var lines = GetDIBits(hdc, colorBitmap, 0, (uint)height, pixels, ref bmi, DibRgbColors);
                if (lines == 0)
                {
                    return null;
                }

                // Detect whether the icon has an explicit 32-bit alpha channel.
                var hasAlpha = false;
                for (var i = 3; i < pixels.Length; i += 4)
                {
                    if (pixels[i] != 0)
                    {
                        hasAlpha = true;
                        break;
                    }
                }

                // Legacy 24-bit/8-bit icons carry 0 in the alpha byte and rely on hbmMask (0 = opaque, 255 = transparent).
                if (!hasAlpha && maskBitmap != IntPtr.Zero)
                {
                    var maskPixels = new byte[width * height * 4];
                    var maskBmi = bmi;
                    if (GetDIBits(hdc, maskBitmap, 0, (uint)height, maskPixels, ref maskBmi, DibRgbColors) > 0)
                    {
                        for (var i = 0; i < pixels.Length; i += 4)
                        {
                            var isTransparent = maskPixels[i] > 127 && maskPixels[i + 1] > 127 && maskPixels[i + 2] > 127;
                            pixels[i + 3] = isTransparent ? (byte)0 : (byte)255;
                        }
                    }
                    else
                    {
                        for (var i = 3; i < pixels.Length; i += 4)
                        {
                            pixels[i] = 255;
                        }
                    }
                }
            }
            else
            {
                // Monochrome icon without color bitmap: skip to let higher-quality online/bundled icons handle it.
                return null;
            }

            var hasVisiblePixel = false;
            for (var i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] > 8)
                {
                    hasVisiblePixel = true;
                    break;
                }
            }
            if (!hasVisiblePixel)
            {
                return null;
            }

            using var skBitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            Marshal.Copy(pixels, 0, skBitmap.GetPixels(), pixels.Length);

            using var img = SKImage.FromBitmap(skBitmap);
            using var encoded = img.Encode(SKEncodedImageFormat.Png, 100);
            if (encoded is null)
            {
                return null;
            }

            using var pngMs = new MemoryStream(encoded.ToArray(), writable: false);
            return new Bitmap(pngMs);
        }
        finally
        {
            if (hdc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, hdc);
            if (iconInfo.hbmColor != IntPtr.Zero) DeleteObject(iconInfo.hbmColor);
            if (iconInfo.hbmMask != IntPtr.Zero) DeleteObject(iconInfo.hbmMask);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Bitmap
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint PrivateExtractIconsW(
        string szFileName,
        int nIconIndex,
        int cxIcon,
        int cyIcon,
        out IntPtr phicon,
        out uint piconid,
        uint nIcons,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetIconInfo(IntPtr hIcon, out IconInfo piconinfo);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetObjectW(IntPtr hObject, int nCount, out Win32Bitmap lpObject);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(
        IntPtr hdc,
        IntPtr hbm,
        uint start,
        uint cLines,
        [Out] byte[] lpvBits,
        ref BitmapInfoHeader lpbmi,
        uint usage);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);
}

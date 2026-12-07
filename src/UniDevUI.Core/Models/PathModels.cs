namespace UniDevUI.Core.Models;

public sealed record ConflictInfo(string Scope, string FullPath);

public sealed record UserPathEntry(
    int Index,
    string Path,
    string Expanded,
    bool Exists,
    bool Managed,
    bool Duplicate);

namespace XenonKiln;

/// <summary>
/// Projects and tools use Windows paths. On Windows these are the real paths; on Linux they are Wine's view
/// (Z:\ is the root folder), so every file access converts through <see cref="ToHost"/>.
/// </summary>
internal static class WinPath
{
    public static string FromHost(string path) => FromHost(path, OperatingSystem.IsWindows());
    public static string ToHost(string path) => ToHost(path, OperatingSystem.IsWindows());

    internal static string FromHost(string path, bool windows) => windows ? path : "Z:" + path.Replace('/', '\\');

    internal static string ToHost(string path, bool windows)
    {
        if (windows) return path;
        if (path.StartsWith(@"Z:\", StringComparison.OrdinalIgnoreCase)) path = path[2..];
        else if (path.Length > 1 && path[1] == ':') path = "/" + path; // other drives don't exist here, and must not look relative
        return AsOnDisk(path.Replace('\\', '/'));
    }

    /// <summary>
    /// Windows ignores upper and lower case in file names, and projects rely on that. Linux doesn't, so this finds the
    /// spelling that's on the disk. It also ignores dots and spaces at the end of a name. Parts that don't exist are left as they are.
    /// </summary>
    static string AsOnDisk(string path)
    {
        if (path.Length == 0 || path[0] != '/' || Path.Exists(path)) return path;
        string found = "/";
        string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            string next = Path.Combine(found, parts[i]);
            if (!Path.Exists(next))
            {
                string? other = null;
                string plain = parts[i].TrimEnd('.', ' ') is { Length: > 0 } trimmed ? trimmed : parts[i];
                try { other = Directory.EnumerateFileSystemEntries(found).Where(e => Path.GetFileName(e) is var name && (name.Equals(parts[i], StringComparison.OrdinalIgnoreCase) || name.Equals(plain, StringComparison.OrdinalIgnoreCase))).Min(StringComparer.Ordinal); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                if (other == null) return found.TrimEnd('/') + "/" + string.Join('/', parts[i..]) + (path.EndsWith('/') ? "/" : "");
                next = other;
            }
            found = next;
        }
        return found + (path.EndsWith('/') ? "/" : "");
    }

    public static bool IsRooted(string path) => path.Length > 2 && path[1] == ':' && path[2] is '\\' or '/' || path.StartsWith(@"\\");

    /// <summary>Resolves a path against a folder and removes "." and ".." parts.</summary>
    public static string Full(string folder, string path)
    {
        path = path.Replace('/', '\\');
        if (!IsRooted(path)) path = folder.TrimEnd('\\') + "\\" + path;
        string root = path.StartsWith(@"\\") ? @"\\" : path[..3];
        var parts = new List<string>();
        foreach (string part in path[root.Length..].Split('\\'))
        {
            if (part is "" or ".") continue;
            if (part == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
            else parts.Add(part);
        }
        return root + string.Join('\\', parts) + (path.EndsWith('\\') && parts.Count > 0 ? "\\" : "");
    }

    public static string FileName(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
    public static string Folder(string path) => path[..(path.LastIndexOfAny(['\\', '/']) + 1)];
    public static string Extension(string path) { string n = FileName(path); int dot = n.LastIndexOf('.'); return dot < 0 ? "" : n[dot..]; }
    public static string Stem(string path) { string n = FileName(path); int dot = n.LastIndexOf('.'); return dot < 0 ? n : n[..dot]; }
    public static bool FileExists(string path) => File.Exists(ToHost(path));
}

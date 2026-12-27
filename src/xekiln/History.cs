using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace XenonKiln;

/// <summary>What files contained when they were first looked at in this run. Project commands and tools can change them.</summary>
internal sealed class FileContents
{
    public sealed record Seen(string Hash, DateTime Modified, DateTime Read)
    {
        /// <summary>False if the file may have changed after a tool that started then could have read it.</summary>
        public bool SettledBefore(DateTime start) => Read < start || Modified < start.AddMilliseconds(-50); // file times are slightly coarse
    }

    static readonly string[] NoNames = [];
    readonly ConcurrentDictionary<string, Seen?> _files = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, string[]> _folders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Null when the file is missing or can't be read.</summary>
    public Seen? Get(string path) => _files.GetOrAdd(path, static path =>
    {
        try
        {
            var read = DateTime.UtcNow;
            // The debug-information helper keeps these open and may still be adding to them, so only their presence counts.
            if (WinPath.Extension(path).Equals(".pdb", StringComparison.OrdinalIgnoreCase))
                return WinPath.FileExists(path) ? new("present", File.GetLastWriteTimeUtc(WinPath.ToHost(path)), read) : null;
            using var stream = new FileStream(WinPath.ToHost(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var modified = File.GetLastWriteTimeUtc(stream.SafeFileHandle);
            return new(Convert.ToHexString(SHA256.HashData(stream)), modified, read);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    });

    public string[] NamesIn(string folder) => _folders.GetOrAdd(folder, static folder =>
    {
        try { return [.. Directory.EnumerateFiles(WinPath.ToHost(folder + "\\")).Select(f => Path.GetFileName(f))]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return NoNames; }
    });

    public void Forget(string path) => _files.TryRemove(path, out _);
    public void ForgetAll() { _files.Clear(); _folders.Clear(); }
}

/// <summary>
/// Remembers how each output was made: the command, and the contents of every file that went in and came out. A step is
/// skipped only if all of that is the same. Anything uncertain is left out, which means the step runs again.
/// </summary>
internal sealed class History
{
    const string Format = "x360 build history 2"; // 1 could lack the headers inside a precompiled header

    public sealed class Entry(string command)
    {
        public string Command { get; } = command;
        public Dictionary<string, string> Inputs { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Outputs { get; } = new(StringComparer.OrdinalIgnoreCase);
        public SortedSet<string> Rivals { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    readonly string _path;
    readonly FileContents _files;
    readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="path">A Windows path, or on Linux Wine's view of it.</param>
    public History(string path, FileContents files, bool forget)
    {
        (_path, _files) = (path, files);
        if (!forget) Load();
    }

    public static string Digest(params string[] command) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', command))));

    public Entry? this[string output] => _entries.GetValueOrDefault(output);
    public void Remove(string output) => _entries.TryRemove(output, out _);

    public bool IsCurrent(string output, string command) => this[output] is { } entry && entry.Command == command
        && entry.Outputs.Concat(entry.Inputs).All(f => _files.Get(f.Key)?.Hash == f.Value);

    /// <summary>Records a finished step, unless a file it used is missing or may have changed while it ran.</summary>
    public void Add(string output, string command, DateTime started, IEnumerable<string> inputs, IEnumerable<string> outputs, IEnumerable<string>? rivals = null)
    {
        Remove(output);
        var entry = new Entry(command);
        foreach (string file in inputs)
        {
            if (_files.Get(file) is not { } seen || !seen.SettledBefore(started)) return;
            entry.Inputs[file] = seen.Hash;
        }
        foreach (string file in outputs)
        {
            if (_files.Get(file) is not { } seen) return;
            entry.Outputs[file] = seen.Hash;
        }
        if (rivals != null) entry.Rivals = new(rivals, StringComparer.OrdinalIgnoreCase);
        _entries[output] = entry;
    }

    /// <summary>
    /// Finds files with the same name as one that was used, wherever a search could look. If another appears, the tool
    /// might pick that one next time, which the files it used last time can't show.
    /// </summary>
    public Func<IEnumerable<string>, SortedSet<string>> RivalFinder(IEnumerable<string> used, IEnumerable<string> searched)
    {
        static string Trim(string folder) => folder.TrimEnd('\\');
        var from = used.Select(f => Trim(WinPath.Folder(f))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var roots = searched.Select(Trim).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var below = from.SelectMany(f => roots.Where(r => f.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase)).Select(r => f[r.Length..])).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var folders = roots.Concat(from).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var byName = folders.Concat(folders.SelectMany(f => below.Select(b => f + b))).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(f => _files.NamesIn(f).Select(n => (Name: n, Path: f + "\\" + n))).ToLookup(f => f.Name, f => f.Path, StringComparer.OrdinalIgnoreCase);
        return files => new(files.SelectMany(f => byName[WinPath.FileName(f)].Where(o => !o.Equals(f, StringComparison.OrdinalIgnoreCase))), StringComparer.OrdinalIgnoreCase);
    }

    void Load()
    {
        string[] lines;
        try { lines = File.ReadAllLines(WinPath.ToHost(_path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        // The last line shows that the file is whole.
        if (lines.Length < 2 || lines[0] != Format || lines[^1] != "end") return;
        Entry? entry = null;
        foreach (string line in lines[1..^1])
        {
            string[] parts = line.Split('\t');
            if (parts.Length != 3) { _entries.Clear(); return; }
            if (parts[0] == "made") _entries[parts[2]] = entry = new(parts[1]);
            else if (parts[0] == "in") entry!.Inputs[parts[2]] = parts[1];
            else if (parts[0] == "out") entry!.Outputs[parts[2]] = parts[1];
            else if (parts[0] == "rival") entry!.Rivals.Add(parts[2]);
        }
    }

    public void Save()
    {
        var text = new StringBuilder(Format).Append('\n');
        foreach (var (output, entry) in _entries.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase))
        {
            text.Append($"made\t{entry.Command}\t{output}\n");
            foreach (var (file, hash) in entry.Inputs) text.Append($"in\t{hash}\t{file}\n");
            foreach (var (file, hash) in entry.Outputs) text.Append($"out\t{hash}\t{file}\n");
            foreach (string file in entry.Rivals) text.Append($"rival\t-\t{file}\n");
        }
        string path = WinPath.ToHost(_path), partial = path + ".new";
        File.WriteAllText(partial, text.Append("end\n").ToString());
        File.Move(partial, path, true);
    }
}

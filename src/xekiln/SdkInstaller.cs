using System.Text;

namespace XenonKiln;

/// <summary>
/// Unpacks a user-supplied Xbox 360 SDK installer without running it. The installer's own manifest lists every
/// action it would take; only the "file" and "copy" rows that stay inside the SDK folder are followed.
/// </summary>
internal sealed class SdkInstaller
{
    /// <summary>Folders needed to compile, link and create XEX files.</summary>
    static readonly string[] BuildFolders = [@"XDK\bin\win32\", @"XDK\include\xbox\", @"XDK\lib\xbox\", @"XDK\Source\Samples\Common\", @"XDK\Source\Samples\Media\Fonts\"];

    /// <summary>Tools that only exist to talk to a console. Builds never contact one, so these aren't unpacked.</summary>
    static readonly string[] ConsoleTools =
    [
        "DeepLinkingTestTool", "NetGrove", "xbcapture", "xbconsoletype", "xbcp", "xbdel", "xbdir", "xbecopy", "xbEmulate", "xbEmulateGUI", "xbmanage", "xbmemdump",
        "xbmkdir", "xbmovie", "xbnetstat", "xbperfview", "xbreboot", "xbren", "xbsetcfg", "XBTrigger", "xbwatson", "xkd",
    ];

    public sealed record Plan(Dictionary<string, List<string>> Targets, int Ignored);

    /// <summary>The only version whose results have been compared with Visual Studio's.</summary>
    public const string TestedVersion = "2.0.21256.3";

    /// <summary>What to tell someone whose installer isn't the tested one; null when it is.</summary>
    internal static string? VersionNote(string version) => version.Trim() == TestedVersion ? null
        : $"this installer's version is {version}, but xekiln is only tested with {TestedVersion}. Builds may fail or differ from Visual Studio's.";

    readonly List<Cabinet> _cabinets;
    public string Version { get; }

    public SdkInstaller(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        long offset = EndOfExecutable(reader), programEnd = offset;
        _cabinets = [];
        while (offset + 36 < stream.Length)
        {
            stream.Position = offset;
            if (reader.ReadUInt32() != 0x4643534D) break;
            reader.ReadUInt32();
            uint size = reader.ReadUInt32();
            if (size < 36 || offset + size > stream.Length) throw new UserError("The installer is incomplete. Try copying or downloading it again.");
            _cabinets.Add(new Cabinet(path, offset));
            offset += size;
        }
        if (_cabinets.Count == 0 || !_cabinets.Any(c => c.Entries.Any(IsManifest)))
            throw new UserError($"'{Path.GetFileName(path)}' doesn't look like an Xbox 360 SDK installer.");
        Version = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileVersion ?? ReadVersion(reader, programEnd);
    }

    /// <summary>.NET only reads this on Windows. It's a fixed record in the program part of the installer.</summary>
    static string ReadVersion(BinaryReader reader, long programEnd)
    {
        reader.BaseStream.Position = 0;
        var program = reader.ReadBytes((int)Math.Min(programEnd, 64 << 20));
        int at = program.AsSpan().IndexOf((ReadOnlySpan<byte>)[0xBD, 0x04, 0xEF, 0xFE, 0x00, 0x00, 0x01, 0x00]);
        if (at < 0 || at + 16 > program.Length) return "unknown";
        int Part(int offset) => BitConverter.ToUInt16(program, at + offset);
        return $"{Part(10)}.{Part(8)}.{Part(14)}.{Part(12)}";
    }

    static bool IsManifest(Cabinet.Entry entry) => entry.Name.Equals("manifest.csv", StringComparison.OrdinalIgnoreCase);

    static long EndOfExecutable(BinaryReader reader)
    {
        var stream = reader.BaseStream;
        if (stream.Length < 1024 || reader.ReadUInt16() != 0x5A4D) throw new UserError("That file isn't a Windows installer (.exe).");
        stream.Position = 60;
        uint pe = reader.ReadUInt32();
        stream.Position = pe + 6;
        int sections = reader.ReadUInt16();
        stream.Position = pe + 20;
        long table = pe + 24 + reader.ReadUInt16(), end = 0;
        for (int i = 0; i < sections; i++)
        {
            stream.Position = table + i * 40 + 16;
            uint size = reader.ReadUInt32(), start = reader.ReadUInt32();
            end = Math.Max(end, (long)start + size);
        }
        return end;
    }

    public string ReadManifest()
    {
        var buffer = new MemoryStream();
        foreach (var cabinet in _cabinets.Where(c => c.Entries.Any(IsManifest)))
        {
            cabinet.Extract(e => IsManifest(e) ? buffer : null);
            break;
        }
        return Encoding.Latin1.GetString(buffer.ToArray());
    }

    /// <summary>Maps each packed file to the places it belongs, relative to the SDK folder.</summary>
    public static Plan MakePlan(string manifest)
    {
        var targets = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        int ignored = 0;
        foreach (string line in manifest.Split('\n'))
        {
            var row = SplitCsv(line.TrimEnd('\r'));
            if (row.Count < 5) continue;
            string language = row[0], action = row[2];
            if (action is not ("file" or "copy")) { if (action is not ("remove" or "removedir" or "nextcab")) ignored++; continue; }
            if (language is not ("0000" or "0409")) continue; // neutral and English
            string source = row[4], target = action == "copy" && row.Count > 5 ? row[5] : source;
            if (!IsWanted(target)) continue;
            if (!targets.TryGetValue(source, out var list)) targets[source] = list = [];
            string relative = target[4..];
            if (!list.Contains(relative, StringComparer.OrdinalIgnoreCase)) list.Add(relative);
        }
        if (targets.Count == 0) throw new UserError("The installer's file list is empty or in an unknown format.");
        return new(targets, ignored);
    }

    static bool IsWanted(string target)
    {
        if (!target.StartsWith(@"XDK\", StringComparison.OrdinalIgnoreCase)) return false;
        if (target.Split('\\', '/').Any(p => p is "" or "." or "..") || target.Contains(':') || target.Any(char.IsControl)) return false;
        string name = target[(target.LastIndexOf('\\') + 1)..];
        if (ConsoleTools.Any(t => name.Equals(t + ".exe", StringComparison.OrdinalIgnoreCase))) return false;
        return BuildFolders.Any(f => target.StartsWith(f, StringComparison.OrdinalIgnoreCase));
    }

    static List<string> SplitCsv(string line)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        bool quoted = false;
        foreach (char c in line)
        {
            if (c == '"') quoted = !quoted;
            else if (c == ',' && !quoted) { fields.Add(field.ToString()); field.Clear(); }
            else field.Append(c);
        }
        fields.Add(field.ToString());
        return fields;
    }

    /// <summary>Unpacks into an empty folder and returns the number of files written.</summary>
    public int Unpack(Plan plan, string destination)
    {
        // English and Japanese variants share a path; the English one comes first in the cabinets.
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var chosen = new HashSet<Cabinet.Entry>(ReferenceEqualityComparer.Instance);
        foreach (var entry in _cabinets.SelectMany(c => c.Entries))
            if (plan.Targets.ContainsKey(entry.Name) && claimed.Add(entry.Name)) chosen.Add(entry);
        var missing = plan.Targets.Keys.Where(k => !claimed.Contains(k)).ToList();
        if (missing.Count > 0) throw new UserError($"The installer is missing {missing.Count} listed file(s), such as '{missing[0]}'.");

        string InSdk(string relative) => Path.Combine([destination, .. relative.Split('\\')]);
        foreach (string folder in plan.Targets.Values.SelectMany(t => t).Select(t => Path.GetDirectoryName(InSdk(t))!).Distinct())
            Directory.CreateDirectory(folder);

        int written = 0;
        try
        {
            Parallel.ForEach(_cabinets, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6) }, cabinet =>
            {
                cabinet.Extract(e => chosen.Contains(e) ? File.Create(InSdk(plan.Targets[e.Name][0])) : null);
                foreach (var entry in cabinet.Entries.Where(chosen.Contains))
                {
                    var places = plan.Targets[entry.Name];
                    File.SetLastWriteTime(InSdk(places[0]), entry.Modified);
                    foreach (string copy in places.Skip(1)) File.Copy(InSdk(places[0]), InSdk(copy));
                    Interlocked.Add(ref written, places.Count);
                }
            });
        }
        catch (AggregateException e) { throw e.InnerExceptions[0]; }
        return written;
    }
}

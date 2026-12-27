using System.Text.RegularExpressions;

namespace XenonKiln;

/// <summary>The projects in a Visual Studio .sln and which of their configurations each solution configuration builds.</summary>
internal sealed partial class Solution
{
    public sealed record Entry(string Name, string Path, string Id) { public List<string> Needs { get; } = []; }

    public required string Path { get; init; }
    public List<Entry> Projects { get; } = [];
    public List<string> Configurations { get; } = [];
    readonly Dictionary<string, string> _map = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex("^\\s*Project\\(\"[^\"]*\"\\)\\s*=\\s*\"([^\"]*)\",\\s*\"([^\"]*)\",\\s*\"([^\"]*)\"")]
    private static partial Regex ProjectLine();

    public const string ConvertFirst = "Convert it with Visual Studio 2010 first, then build the result.";

    public static Solution Load(string path)
    {
        var solution = new Solution { Path = path };
        string section = "";
        Entry? current = null;
        foreach (string raw in File.ReadLines(WinPath.ToHost(path)))
        {
            string line = raw.Trim();
            if (ProjectLine().Match(raw) is { Success: true } m)
            {
                current = null;
                if (WinPath.Extension(m.Groups[2].Value).Equals(".vcxproj", StringComparison.OrdinalIgnoreCase))
                    solution.Projects.Add(current = new(m.Groups[1].Value, WinPath.Full(WinPath.Folder(path), m.Groups[2].Value), m.Groups[3].Value));
            }
            else if (line.StartsWith("GlobalSection(") || line.StartsWith("ProjectSection(")) section = line;
            else if (line is "EndGlobalSection" or "EndProjectSection") section = "";
            else if (line.IndexOf('=') is > 0 and var at)
            {
                string left = line[..at].Trim(), right = line[(at + 1)..].Trim();
                if (section.Contains("SolutionConfigurationPlatforms")) solution.Configurations.Add(left);
                else if (section.Contains("ProjectDependencies")) current?.Needs.Add(left);
                else if (section.Contains("ProjectConfigurationPlatforms")) solution._map[left] = right;
            }
        }
        if (solution.Projects.Count == 0 && File.ReadAllText(WinPath.ToHost(path)).Contains(".vcproj\"", StringComparison.OrdinalIgnoreCase))
            throw new UserError($"{path} is a Visual Studio 2008 solution. {ConvertFirst}");
        if (solution.Projects.Count == 0) throw new UserError($"{path} has no Visual Studio 2010 C++ projects (.vcxproj).");
        return solution;
    }

    /// <summary>The project configuration name, or null when the solution configuration doesn't build this project.</summary>
    public string? ConfigurationFor(Entry project, string configuration, bool evenIfNotSelected = false)
    {
        string key = $"{project.Id}.{configuration}|Xbox 360";
        if (!evenIfNotSelected && !_map.ContainsKey(key + ".Build.0")) return null;
        if (!_map.TryGetValue(key + ".ActiveCfg", out var value)) return evenIfNotSelected ? configuration : null;
        int bar = value.IndexOf('|');
        return value[(bar + 1)..].Equals("Xbox 360", StringComparison.OrdinalIgnoreCase) ? value[..bar] : null;
    }
}

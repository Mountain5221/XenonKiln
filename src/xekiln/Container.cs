using System.Text.RegularExpressions;

namespace XenonKiln;

/// <summary>
/// Makes a container from an .xlast file with the SDK's blast. Its "install" modes make the container first and then try to
/// copy it to a console, which can't work here (see ConsoleStub). So the result is judged by the files it leaves in the
/// "Online" folder beside the .xlast file, not only by blast's exit code, which can be 0 after a failure.
/// </summary>
internal sealed class Container
{
    public string File { get; }
    public string[] Switches { get; }

    public Container(IEnumerable<string> args)
    {
        string? file = null;
        var switches = new List<string>();
        foreach (string arg in args)
        {
            // On Linux a full path starts with a slash too, but it ends in .xlast.
            if (arg.EndsWith(".xlast", StringComparison.OrdinalIgnoreCase))
            {
                if (file != null) throw new UserError("Give one .xlast file at a time.");
                file = arg;
            }
            else if (Regex.IsMatch(arg, "^/install:live$", RegexOptions.IgnoreCase)) throw new UserError("/install:Live sends the container over the internet, so xekiln doesn't allow it.");
            else if (Regex.IsMatch(arg, "^/x$", RegexOptions.IgnoreCase)) throw new UserError("/x chooses a console, and xekiln never contacts one. Copy the container over yourself.");
            else if (Regex.IsMatch(arg, "^/(build(:dvd|:live)?|install(:local|:downloader|:sd|:hd)?|clean|nologo|l:[0-3])$", RegexOptions.IgnoreCase)) switches.Add(arg);
            else throw new UserError($"Unexpected argument '{arg}'. xekiln blast needs an .xlast file and, if you like, blast's own switches.");
        }
        File = file ?? throw new UserError("Give the .xlast file that describes the container: xekiln blast game.xlast");
        if (!switches.Any(s => Regex.IsMatch(s, "^/(build|install|clean)", RegexOptions.IgnoreCase))) switches.Add("/install:Local");
        Switches = [.. switches];
    }

    public int Make(string sdk, string home)
    {
        string path = Path.GetFullPath(File), folder = Path.GetDirectoryName(path)!;
        if (!System.IO.File.Exists(path)) throw new UserError($"There's no file at {path}");
        string online = Path.Combine(folder, "Online");
        var before = FilesIn(online);
        using var tools = new Toolbox(sdk, home, Console.WriteLine);
        int exit = tools.Run(tools.ToolPath("blast"), $"\"{Path.GetFileName(path)}\" {string.Join(' ', Switches)}", folder, tools.Environment(), Console.WriteLine, sdkTool: true);
        if (Switches.Contains("/clean", StringComparer.OrdinalIgnoreCase)) return exit;

        var made = FilesIn(online).Except(before).Select(f => f.Path).Where(f => Kind(f) != null).ToList();
        if (made.Count == 0) throw new UserError($"blast didn't make a container (exit code {exit}). Its messages above say why.");
        foreach (string file in made) Console.WriteLine($"  -> {file}  ({Kind(file)}, {new FileInfo(file).Length:N0} bytes)");
        return exit;
    }

    /// <summary>What identifies each file, so that one left by an earlier run isn't taken for a new one, however recent it is.</summary>
    internal static List<(string Path, DateTime Written, long Size)> FilesIn(string folder) =>
        Directory.Exists(folder) ? [.. new DirectoryInfo(folder).GetFiles().Select(f => (f.FullName, f.LastWriteTimeUtc, f.Length))] : [];

    /// <summary>What a file is, from its first four letters; null if it isn't something blast makes.</summary>
    internal static string? Kind(string file)
    {
        var start = new byte[4];
        using var stream = System.IO.File.OpenRead(file);
        if (stream.ReadAtLeast(start, 4, throwOnEndOfStream: false) < 4) return null;
        return System.Text.Encoding.ASCII.GetString(start) switch
        {
            "LIVE" => "LIVE container", "PIRS" => "PIRS container", "CON " => "CON container",
            "MSCF" => "cabinet for submitting to Xbox Live, not a container", _ => null,
        };
    }
}

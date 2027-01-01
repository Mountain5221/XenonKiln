using System.Diagnostics;
using System.Security.Cryptography;

namespace XenonKiln;

internal static class Program
{
    const string Help = """
        xekiln builds Visual Studio 2010 Xbox 360 projects on Windows 11 and Fedora.
        Use your own licensed Xbox 360 SDK 21256.3 installer. Only build projects you trust.

          xekiln setup <SDK installer.exe>     Unpack the SDK tools without running the installer
          xekiln setup --xextool <file>        Add your own xextool, for projects that use it
          xekiln setup --download-xextool <https-url> --sha256 <hash>
                                             Download an EXE or ZIP and verify its SHA-256 before installing
          xekiln build [path] [options]        Build a .sln or .vcxproj. Default: current folder
                                               In a folder, look for one .sln first, then one .vcxproj
          xekiln blast <file.xlast> [switches] Make a container with the SDK's blast (default: /install:Local)
          xekiln info                          Show versions, SDK location and size, and xextool status
          xekiln remove [--yes]                Delete the entire sdk folder and private Wine setup on Linux
                                               Use --yes to skip confirmation

        Build options:
          -c, --config <name>        Configuration to build (default: Release)
          --project <name>           Select a solution project and its dependencies (repeatable)
          -p:<Name>=<value>          Override a project setting
          --link-arg <switch>        Add a linker switch (repeatable)
          -j, --jobs <number>        Compile 1 to 64 files at once (default: half the threads, at least 1)
          --rebuild                  Build again without reusing previous results
          --fast                     Use /Z7 instead of /Zi for compiler debug info. Can speed up Wine builds
          -v, --verbose              Show every command

        The SDK lives in the 'sdk' folder beside xekiln. Set XEKILN_HOME to keep it somewhere else.
        """;

    const string Marker = "x360-sdk.txt";
    static string Home => Path.GetFullPath(
        Environment.GetEnvironmentVariable("XEKILN_HOME") is { Length: > 0 } home ? home :
        Environment.GetEnvironmentVariable("X360_HOME") is { Length: > 0 } legacy ? legacy : AppContext.BaseDirectory);
    static string Sdk => Path.Combine(Home, "sdk");

    static int Main(string[] args)
    {
        try
        {
            var rest = args.Skip(1).ToList();
            switch (args.FirstOrDefault())
            {
                case "setup": return Setup(rest);
                case "build": return Build(rest);
                case "blast": return new Container(args.Skip(1)).Make(InstalledSdk(), Home);
                case "info": return Info(rest);
                case "remove": return Remove(rest);
                case null or "help" or "-h" or "--help" or "/?": Console.WriteLine(Help); return 0;
                default: throw new UserError($"Unknown command '{args[0]}'. Run 'xekiln help' to see the commands.");
            }
        }
        catch (Exception e) when (e is UserError or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"xekiln: {e.Message}");
            return 1;
        }
    }

    static string InstalledSdk() => File.Exists(Path.Combine(Sdk, Marker)) ? Sdk
        : throw new UserError("The SDK isn't set up yet. Run: xekiln setup \"<your SDK installer>.exe\"");

    static string FullPath(string path) => path.Trim().Length > 0 ? Path.GetFullPath(path) : throw new UserError("One of the paths is empty.");

    static void NoMore(List<string> args) { if (args.Count > 0) throw new UserError($"Unexpected argument '{args[0]}'."); }

    static int Setup(List<string> args)
    {
        if (args.Contains("--download-xextool"))
        {
            if (args.Count != 4 || args[0] != "--download-xextool" || args[2] != "--sha256")
                throw new UserError("Use: xekiln setup --download-xextool <https-url> --sha256 <hash>");
            using var client = new HttpClient();
            XexToolDownload.Install(client, InstalledSdk(), args[1], args[3]);
            Console.WriteLine("Verified and added xextool. Projects that use it will find it.");
            return 0;
        }
        string? xextool = null;
        if (args.IndexOf("--xextool") is >= 0 and var at)
        {
            if (at + 1 >= args.Count) throw new UserError("--xextool needs the path to your xextool.exe.");
            xextool = FullPath(args[at + 1]);
            Toolbox.CheckXexTool(xextool);
            args.RemoveRange(at, 2);
            if (args.Count == 0)
            {
                Toolbox.AddXexTool(InstalledSdk(), xextool);
                Console.WriteLine("Added xextool. Projects that use it will find it.");
                return 0;
            }
        }
        if (args.Count != 1) throw new UserError("Give the path to your SDK installer: xekiln setup \"XBOX360 SDK 21256.3.exe\"");
        string installer = FullPath(args[0]);
        if (!File.Exists(installer)) throw new UserError($"There's no file at {installer}");
        if (Directory.Exists(Sdk)) throw new UserError($"There's already something at {Sdk}. Run 'xekiln remove' first.");

        var clock = Stopwatch.StartNew();
        var source = new SdkInstaller(installer);
        var plan = SdkInstaller.MakePlan(source.ReadManifest());
        if (SdkInstaller.VersionNote(source.Version) is { } note) Console.WriteLine($"note: {note}");
        // There's no published hash to check against, but this lets people compare installers with a copy they trust.
        string hash;
        using (var stream = File.OpenRead(installer)) hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        Console.WriteLine($"Installer SHA-256: {hash}");
        Console.WriteLine($"Unpacking Xbox 360 SDK {source.Version} into {Sdk}");
        Directory.CreateDirectory(Home);
        ReportCleared(Unfinished.Clear(Home));
        using (var unfinished = new Unfinished(Home))
        {
            string partial = unfinished.Folder;
            int files = source.Unpack(plan, partial);
            Toolbox.ReplaceConsoleLibrary(partial);
            if (xextool != null) Toolbox.AddXexTool(partial, xextool);
            File.WriteAllText(Path.Combine(partial, Marker), $"version={source.Version}\nfiles={files}\ninstaller-sha256={hash}\n");
            Directory.Move(partial, Sdk);
            Console.WriteLine($"Done: {files} files in {clock.Elapsed.TotalSeconds:0.0}s. Skipped {plan.Ignored} installer steps that would have changed this PC.");
        }
        return 0;
    }

    static void ReportCleared(int count) { if (count > 0) Console.WriteLine($"Deleted what {(count == 1 ? "an unfinished setup" : $"{count} unfinished setups")} left behind."); }

    static int Build(List<string> args)
    {
        string configuration = "Release";
        string? target = null;
        bool verbose = false, rebuild = false, fast = false;
        int jobs = Math.Max(1, Environment.ProcessorCount / 2);
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<string> projects = [], linkArguments = [];
        for (int i = 0; i < args.Count; i++)
        {
            string Next() => ++i < args.Count ? args[i] : throw new UserError($"{args[i - 1]} needs a value.");
            string arg = args[i];
            if (arg is "-c" or "--config") configuration = Next().Split('|')[0];
            else if (arg == "--project") projects.Add(Next());
            else if (arg == "--link-arg") linkArguments.Add(Next());
            else if (arg is "-j" or "--jobs")
            {
                if (!int.TryParse(Next(), out jobs) || jobs is < 1 or > 64) throw new UserError($"{arg} needs a number from 1 to 64.");
            }
            else if (arg == "--rebuild") rebuild = true;
            else if (arg == "--fast") fast = true;
            else if (arg is "-v" or "--verbose") verbose = true;
            else if (arg.StartsWith("-p:") && arg.IndexOf('=') is > 3 and var at) properties[arg[3..at]] = arg[(at + 1)..];
            else if (arg.StartsWith('-') || target != null) throw new UserError($"Unexpected argument '{arg}'.");
            else target = arg;
        }

        string path = FindTarget(FullPath(target ?? "."));
        var clock = Stopwatch.StartNew();
        using var tools = new Toolbox(InstalledSdk(), Home, Console.WriteLine);
        var builder = new Builder(tools, new(configuration, properties, projects, linkArguments, verbose, jobs, rebuild, fast), Console.Out);
        string project = WinPath.FromHost(path);
        int count = 1;
        if (path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)) count = builder.BuildSolution(Solution.Load(project));
        else if (projects.Count > 0) throw new UserError("--project only works with a .sln file.");
        else
        {
            if (FindSolution(path) is { } solution)
            {
                Console.WriteLine($"Using {WinPath.ToHost(solution.Path)}");
                builder.Use(solution);
            }
            builder.Build(project, configuration);
        }
        Console.WriteLine($"Built {count} project{(count == 1 ? "" : "s")} in {clock.Elapsed.TotalSeconds:0.0}s.");
        if (builder.Failed.Count == 0) return 0;
        Console.Error.WriteLine($"xekiln: {builder.Failed.Count} failed: {string.Join(", ", builder.Failed.Select(WinPath.Stem))}");
        return 1;
    }

    /// <summary>The nearest solution, up to two folders above, that contains the project; none if that's unclear.</summary>
    internal static Solution? FindSolution(string project)
    {
        string? folder = Path.GetDirectoryName(project);
        for (int i = 0; i < 3 && folder != null; i++, folder = Path.GetDirectoryName(folder))
        {
            var found = Directory.GetFiles(folder, "*.sln", AnyCase).Select(s => TryLoad(WinPath.FromHost(s))).OfType<Solution>()
                .Where(s => s.Projects.Any(p => p.Path.Equals(WinPath.FromHost(project), StringComparison.OrdinalIgnoreCase))).ToList();
            if (found.Count > 0) return found.Count == 1 ? found[0] : null;
        }
        return null;
    }

    /// <summary>Null for a solution xekiln can't use, such as a C# one that happens to be nearby.</summary>
    static Solution? TryLoad(string path)
    {
        try { return Solution.Load(path); }
        catch (UserError) { return null; }
    }

    static readonly EnumerationOptions AnyCase = new() { MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = 0, IgnoreInaccessible = false };

    static string FindTarget(string path)
    {
        if (File.Exists(path))
            return Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".sln" or ".vcxproj" => path,
                ".vcproj" => throw new UserError($"{path} is a Visual Studio 2008 project. {Solution.ConvertFirst}"),
                _ => throw new UserError("xekiln builds .sln and .vcxproj files."),
            };
        if (!Directory.Exists(path)) throw new UserError($"There's nothing at {path}");
        foreach (string pattern in new[] { "*.sln", "*.vcxproj" })
        {
            var found = Directory.GetFiles(path, pattern, AnyCase);
            if (found.Length == 1) return found[0];
            if (found.Length > 1) throw new UserError($"{path} has more than one {pattern[1..]} file. Say which one to build.");
        }
        throw new UserError($"{path} has no .sln or .vcxproj file.");
    }

    static int Info(List<string> args)
    {
        NoMore(args);
        string sdk = InstalledSdk();
        Console.WriteLine($"xekiln={typeof(Program).Assembly.GetName().Version!.ToString(3)}");
        Console.WriteLine($"location={sdk}");
        Console.Write(File.ReadAllText(Path.Combine(sdk, Marker)));
        Console.WriteLine($"xextool={(Toolbox.HasXexTool(sdk) ? "yes" : "no")}");
        long size = new DirectoryInfo(sdk).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        Console.WriteLine($"size={size / 1e9:0.0} GB");
        return 0;
    }

    static int Remove(List<string> args)
    {
        bool yes = args.Remove("--yes");
        NoMore(args);
        // Without an SDK, there may still be something from a setup that was stopped.
        if (!File.Exists(Path.Combine(Sdk, Marker)) && Unfinished.Clear(Home) is > 0 and var only) { ReportCleared(only); return 0; }
        string sdk = InstalledSdk(); // the marker proves xekiln made this folder
        if (!yes)
        {
            string wine = !OperatingSystem.IsWindows() && Wine.IsOurs(Home) ? $" and the private Wine setup in {Path.Combine(Home, "wine")}" : "";
            Console.Write($"Delete {sdk}{wine}, with everything inside? [y/N] ");
            if (Console.ReadLine()?.Trim().ToLowerInvariant() is not ("y" or "yes")) { Console.WriteLine("Nothing was deleted."); return 1; }
        }
        // Renaming fails as a whole while anything is in use, so a running build can't leave a half-deleted SDK.
        string doomed = Path.Combine(Home, "sdk.removing-" + Guid.NewGuid().ToString("N")[..8]);
        const string inUse = "The SDK is in use, so nothing was deleted. Close any builds and try again.";
        try
        {
            // Linux allows renaming files that are in use, so there builds hold a lock instead.
            if (OperatingSystem.IsWindows()) Directory.Move(sdk, doomed);
            else if (!Wine.Remove(Home, () => Directory.Move(sdk, doomed))) throw new UserError(inUse);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UserError(inUse); }
        Directory.Delete(doomed, true);
        ReportCleared(Unfinished.Clear(Home));
        Console.WriteLine("The SDK was removed.");
        return 0;
    }
}

using System.Diagnostics;
using System.Text;

namespace XenonKiln;

/// <summary>
/// Runs Windows programs on Linux through a private Wine setup inside XEKILN_HOME. ~/.wine is never used, Wine gets a home
/// folder of its own, and everything it started is stopped afterwards, even if xekiln is killed.
/// </summary>
internal sealed class Wine : IDisposable
{
    /// <summary>
    /// Waits for xekiln to finish or die, which closes its input. Then stops this Wine setup, unless another build is using
    /// it, and removes the folder Wine leaves in /tmp. Ctrl+C reaches it too, so it ignores that.
    /// </summary>
    const string Watcher = """
        trap '' INT TERM HUP
        read -r _
        exec 9<>"$1" || exit 0
        flock -n 9 || exit 0
        [ -d "$WINEPREFIX" ] || exit 0
        wineserver -k
        used="/tmp/.wine-$(id -u)"
        server="$used/server-$(stat -c %D "$WINEPREFIX")-$(printf %x "$(stat -c %i "$WINEPREFIX")")"
        rm -f "$server/lock" "$server/socket"
        rmdir "$server" "$used"
        exit 0
        """;

    // Linux keeps only 8 bits of an exit code, and Wine ignores TEMP from outside, so a script inside Wine handles both.
    const string Wrapper = "@echo off\r\nset \"TEMP=%XEKILN_TEMP%\"\r\nset \"TMP=%XEKILN_TEMP%\"\r\n%XEKILN_COMMAND%\r\n>\"%XEKILN_EXIT%\" echo %errorlevel%\r\n";

    readonly string _folder, _lockFile;
    readonly Process _watcher;
    FileStream? _use;
    int _runs;
    int _commandCodePage;

    static string FolderOf(string home) => Path.Combine(home, "wine");
    static string LockOf(string home) => Path.Combine(home, "wine.lock");
    string Prefix => Path.Combine(_folder, "prefix");
    const string ReadyMarker = "x360-wine.txt", OwnerMarker = "xekiln-owned.txt";
    string Ready => Path.Combine(_folder, ReadyMarker);
    string EncodingSample => Path.Combine(_folder, "cmd-encoding.txt");

    /// <summary>True if xekiln made the Wine folder. The ready marker alone covers setups made before the owner marker existed.</summary>
    internal static bool IsOurs(string home) => new[] { OwnerMarker, ReadyMarker }.Any(m => File.Exists(Path.Combine(FolderOf(home), m)));

    /// <summary>Refuses to use, and so to replace, a "wine" folder that something else made.</summary>
    internal static void CheckFolder(string home)
    {
        string folder = FolderOf(home);
        if (Directory.Exists(folder) && !IsOurs(home) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new UserError($"{folder} wasn't made by this version of xekiln, so it was left alone. Move or rename it, or set XEKILN_HOME to a folder of its own.");
    }

    /// <summary>Renames the Wine folder before deleting it, so an interrupted delete can't leave part of it without its marker.</summary>
    static void Delete(string home)
    {
        string doomed = FolderOf(home) + ".removing-" + Guid.NewGuid().ToString("N")[..8];
        Directory.Move(FolderOf(home), doomed);
        Directory.Delete(doomed, true);
    }

    public Wine(string home, Action<string> say)
    {
        (_folder, _lockFile) = (FolderOf(home), LockOf(home));
        foreach (string tool in new[] { "wine", "wineboot", "wineserver", "flock" })
            if (!(Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Any(f => f.Length > 0 && File.Exists(Path.Combine(f, tool))))
                throw new UserError($"Building on Linux needs '{tool}', which isn't installed. On Fedora: sudo dnf install {(tool == "flock" ? "util-linux" : "wine")}");

        CheckFolder(home); // before the watcher, which would stop a Wine session using that folder
        var watch = Prepare("/bin/sh", ["-c", Watcher, "xekiln-watcher", _lockFile]);
        watch.RedirectStandardInput = watch.RedirectStandardOutput = watch.RedirectStandardError = true;
        _watcher = Process.Start(watch)!;
        try
        {
            while (true)
            {
                _use = Lock(_lockFile, alone: false);
                if (File.Exists(Ready))
                {
                    CheckRuntime(Prefix);
                    // Older setups used the Fedora default and have no sample.
                    _commandCodePage = File.Exists(EncodingSample) ? CommandCodePage(File.ReadAllBytes(EncodingSample)) : 437;
                    return;
                }
                _use.Dispose();
                using (Lock(_lockFile, alone: true))
                    if (!File.Exists(Ready)) Create(home, say);
            }
        }
        catch { Dispose(); throw; }
    }

    /// <summary>Builds share the lock. Creating, stopping and deleting the Wine setup need it alone.</summary>
    static FileStream Lock(string file, bool alone)
    {
        for (var clock = Stopwatch.StartNew(); ; Thread.Sleep(100))
            if (TryLock(file, alone) is { } held) return held;
            else if (clock.Elapsed.TotalMinutes > 3) throw new UserError($"Another xekiln has been holding {file} for too long. Close it and try again.");
    }

    static FileStream? TryLock(string file, bool alone)
    {
        try { return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, alone ? FileShare.None : FileShare.ReadWrite); }
        catch (IOException) when (File.Exists(file)) { return null; }
    }

    /// <summary>Deletes xekiln's own Wine setup and runs an action while no build can be using it. False when one is.</summary>
    public static bool Remove(string home, Action action)
    {
        using var held = TryLock(LockOf(home), alone: true);
        if (held == null) return false;
        action();
        if (IsOurs(home)) Delete(home);
        File.Delete(LockOf(home));
        return true;
    }

    /// <summary>Wine can finish wineboot successfully with only the 64-bit tools installed. The SDK needs 32-bit Wine.</summary>
    internal static void CheckRuntime(string prefix)
    {
        string windows = Path.Combine(prefix, "drive_c", "windows");
        foreach (string file in new[] { "cmd.exe", "kernel32.dll" })
            if (!File.Exists(Path.Combine(windows, "system32", file)) || !File.Exists(Path.Combine(windows, "syswow64", file)))
                throw new UserError($"Wine setup in {prefix} is incomplete. Building on Linux needs Wine with 32-bit Windows support. On Fedora: sudo dnf install wine. If this is an old setup, move the 'wine' folder aside and build again.");
    }

    void Create(string home, Action<string> say)
    {
        say("Preparing Wine. This happens once.");
        CheckFolder(home);
        if (Directory.Exists(_folder)) Delete(home); // an unfinished one
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, OwnerMarker), "Made by xekiln, which may delete this folder.\n");
        Directory.CreateDirectory(Path.Combine(_folder, "home"));
        Finish(Prepare("wineboot", ["-i"], "mscoree=d;")); // without .NET, which would add a separate installation
        // Tools never need a window, and without this Wine complains about the missing desktop.
        Finish(Prepare("wine", ["reg", "add", @"HKCU\Software\Wine\Drivers", "/v", "Graphics", "/d", "null", "/f"]));
        // Wine versions differ in how cmd encodes redirected output. Sample it once inside the private setup.
        var probe = Prepare("wine", ["cmd", "/d", "/c", "echo é>cmd-encoding.txt"]);
        probe.WorkingDirectory = _folder;
        Finish(probe);
        Finish(Prepare("wineserver", ["-k"])); // also saves the registry
        CheckRuntime(Prefix);
        CommandCodePage(File.ReadAllBytes(EncodingSample));
        File.WriteAllText(Ready, "Made by xekiln. Deleted by 'xekiln remove'.\n");

        static void Finish(ProcessStartInfo start)
        {
            // Wine's background programs inherit the output, so discard it in a shell instead of waiting for its end.
            string[] command = [start.FileName, .. start.ArgumentList];
            start.FileName = "/bin/sh";
            start.ArgumentList.Clear();
            foreach (string part in (string[])["-c", "exec \"$@\" </dev/null >/dev/null 2>&1", "sh", .. command]) start.ArgumentList.Add(part);
            using var process = Process.Start(start)!;
            if (!process.WaitForExit(TimeSpan.FromMinutes(2))) { process.Kill(true); throw new UserError($"Wine didn't finish starting ({command[0]})."); }
            if (process.ExitCode != 0) throw new UserError($"Wine couldn't be prepared: {command[0]} returned {process.ExitCode}.");
        }
    }

    ProcessStartInfo Prepare(string program, IEnumerable<string> arguments, string overrides = "")
    {
        var start = new ProcessStartInfo(program, arguments) { UseShellExecute = false };
        start.Environment.Clear();
        start.Environment["PATH"] = Environment.GetEnvironmentVariable("PATH"); // for Wine itself; Windows programs don't get it
        start.Environment["HOME"] = Path.Combine(_folder, "home");
        start.Environment["LANG"] = "C.UTF-8";
        start.Environment["WINEPREFIX"] = Prefix;
        start.Environment["WINEDEBUG"] = "-all";
        start.Environment["WINEDLLOVERRIDES"] = overrides + "winemenubuilder.exe=d;mshtml=d"; // no menu entries or file types
        return start;
    }

    /// <summary>Describes how to run a Windows program. Afterwards, <see cref="ExitCode"/> reads the result from the same file.</summary>
    public ProcessStartInfo Command(string program, string arguments, string folder, IDictionary<string, string> environment, string temp, out string exitFile)
    {
        string wrapper = Path.Combine(temp, "run.cmd");
        lock (_watcher) if (!File.Exists(wrapper)) File.WriteAllText(wrapper, Wrapper);
        exitFile = Path.Combine(temp, $"{Interlocked.Increment(ref _runs)}.exit");
        var start = Prepare("wine", ["cmd", "/d", "/c", "%XEKILN_RUN%"]);
        start.WorkingDirectory = folder;
        foreach (var (name, value) in environment)
            if (name.ToUpperInvariant() is not ("TEMP" or "TMP")) start.Environment[name.Equals("PATH", StringComparison.OrdinalIgnoreCase) ? "WINEPATH" : name] = value;
        start.Environment["XEKILN_RUN"] = $"\"{WinPath.FromHost(wrapper)}\"";
        start.Environment["XEKILN_TEMP"] = WinPath.FromHost(temp);
        start.Environment["XEKILN_EXIT"] = WinPath.FromHost(exitFile);
        start.Environment["XEKILN_COMMAND"] = Escape($"\"{program}\" {arguments}");
        return start;
    }

    public static int ExitCode(string exitFile, int seen)
    {
        if (File.Exists(exitFile) && int.TryParse(File.ReadAllText(exitFile).Trim(), out int full)) return full;
        return seen == 0 ? 1 : seen; // no result means it never finished
    }

    /// <summary>Keeps cmd from acting on special characters outside quotes, so the program receives them as they are.</summary>
    internal static string Escape(string command)
    {
        var result = new StringBuilder();
        bool quoted = false;
        foreach (char c in command)
        {
            if (c == '"') quoted = !quoted;
            else if (!quoted && "&|<>^()".Contains(c)) result.Append('^');
            result.Append(c);
        }
        return result.ToString();
    }

    internal static int CommandCodePage(byte[] sample) => sample switch
    {
        [0x82, 13, 10] => 437,
        [0xe9, 13, 10] => 1252,
        _ => throw new UserError("Wine's cmd returned an unexpected encoding for redirected output."),
    };

    // The SDK tools use Windows-1252 even when launched by cmd.
    internal static Encoding OutputEncoding(bool sdkTool, int commandCodePage) =>
        CodePagesEncodingProvider.Instance.GetEncoding(sdkTool ? 1252 : commandCodePage)!;

    public Encoding OutputEncoding(bool sdkTool) => OutputEncoding(sdkTool, _commandCodePage);

    /// <summary>
    /// False if the tools can't write a path as it is. They swap other letters for similar ones, which could name another file.
    /// </summary>
    internal static bool IsWestern(string text) => text.All(c => c < 0x80 || c is >= '\xA0' and <= '\xFF' || c > 0xFF && Differ.Contains(c));

    const string Differ = "\u20AC\u0081\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\u008D\u017D\u008F"
        + "\u0090\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\u009D\u017E\u0178";

    /// <summary>
    /// Wine's cmd reads scripts in an old DOS character set. Other characters are moved into variables, which keep them intact.
    /// </summary>
    internal static string MoveUnicode(string script, IDictionary<string, string> environment) =>
        System.Text.RegularExpressions.Regex.Replace(script, @"[^\x00-\x7F]+", found =>
        {
            string name = $"XEKILN_TEXT{environment.Count}";
            environment[name] = found.Value;
            return $"%{name}%";
        });

    public void Dispose()
    {
        _use?.Dispose();
        try { _watcher.StandardInput.Close(); } catch (IOException) { }
        _watcher.WaitForExit(TimeSpan.FromSeconds(30));
        _watcher.Dispose();
    }
}

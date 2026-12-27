using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace XenonKiln;

/// <summary>
/// Runs SDK tools in a private environment: only the SDK and Windows itself are visible, temporary files go to a
/// session folder that is deleted afterwards, and no process outlives xekiln. On Linux the tools run through Wine.
/// </summary>
internal sealed class Toolbox : IDisposable
{
    readonly string _endpoint = "xekiln-" + Guid.NewGuid().ToString("N");
    readonly string _temp;
    readonly Wine? _wine;
    int _responses;

    /// <summary>
    /// Every tool that can reach a console does it through xbdm.dll, and some ordinary build tools need that library just
    /// to start. Swapping it for a stand-in that can't connect keeps scripts inside a project away from consoles.
    /// </summary>
    public static void ReplaceConsoleLibrary(string sdk)
    {
        string library = Path.Combine(BinOf(sdk), "xbdm.dll");
        if (File.Exists(library)) File.WriteAllBytes(library, ConsoleStub.Generate(File.ReadAllBytes(library)));
    }

    public string Sdk { get; }
    static string BinOf(string sdk) => Path.Combine(sdk, "bin", "win32");
    string Bin => BinOf(Sdk);

    // The user's own xextool goes where projects expect it: beside the SDK's tools, which are first in PATH.
    internal static string XexTool(string sdk) => Path.Combine(BinOf(sdk), "xextool.exe");
    public static bool HasXexTool(string sdk) => File.Exists(XexTool(sdk));

    public static void CheckXexTool(string file)
    {
        if (!File.Exists(file)) throw new UserError($"There's no file at {file}");
        using var stream = File.OpenRead(file);
        if (stream.ReadByte() != 'M' || stream.ReadByte() != 'Z') throw new UserError($"{file} isn't a Windows program. Give the path to xextool.exe itself.");
    }

    public static void AddXexTool(string sdk, string file)
    {
        CheckXexTool(file);
        if (!Path.GetFullPath(file).Equals(Path.GetFullPath(XexTool(sdk)), StringComparison.OrdinalIgnoreCase)) File.Copy(file, XexTool(sdk), true);
    }

    /// <summary>Extra help for a failed project command, when a missing xextool may be why.</summary>
    public string Hint(string command) => command.Contains("xextool", StringComparison.OrdinalIgnoreCase) && !HasXexTool(Sdk)
        ? " It uses xextool, which isn't part of the SDK. To add yours: xekiln setup --xextool <path to xextool.exe>" : "";

    public Toolbox(string sdk, string home, Action<string> say)
    {
        Sdk = sdk;
        if (!OperatingSystem.IsWindows()) _wine = new(home, say);
        string sessions = Path.Combine(home, "xekiln-tmp"); // a plain "tmp" could be the user's own
        ClearAbandoned(sessions);
        _temp = Path.Combine(sessions, Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_temp);
        File.WriteAllText(Path.Combine(_temp, SessionMarker), "Made by xekiln. Deleted when the build ends.\n");
        if (_wine == null) TieChildrenToThisProcess();
    }

    internal const string SessionMarker = "xekiln-session.txt";

    /// <summary>
    /// Removes session folders left by a build that was killed. A day's grace protects builds still running, and folders
    /// without the marker aren't xekiln's to delete.
    /// </summary>
    internal static void ClearAbandoned(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (string old in Directory.GetDirectories(folder).Where(d => File.Exists(Path.Combine(d, SessionMarker)) && Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-1)))
            try { Directory.Delete(old, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public Dictionary<string, string> Environment(string? include = null, string? library = null)
    {
        string windows = _wine != null ? @"C:\windows" : System.Environment.GetFolderPath(System.Environment.SpecialFolder.Windows), system = windows + @"\System32";
        string sdk = WinPath.FromHost(Sdk), temp = WinPath.FromHost(_temp);
        return new(StringComparer.OrdinalIgnoreCase)
        {
            ["SystemRoot"] = windows, ["windir"] = windows, ["SystemDrive"] = windows[..2],
            ["ComSpec"] = system + @"\cmd.exe", ["PATHEXT"] = ".COM;.EXE;.BAT;.CMD",
            ["NUMBER_OF_PROCESSORS"] = System.Environment.ProcessorCount.ToString(), ["PROCESSOR_ARCHITECTURE"] = "AMD64", ["OS"] = "Windows_NT",
            ["PATH"] = $"{WinPath.FromHost(Bin)};{system};{windows}",
            ["XEDK"] = sdk,
            ["INCLUDE"] = include ?? sdk + @"\include\xbox",
            ["LIB"] = library ?? sdk + @"\lib\xbox",
            ["TEMP"] = temp, ["TMP"] = temp,
            ["XBECOPY_SUPPRESS_COPY"] = "1",
            ["_MSPDBSRV_ENDPOINT_"] = _endpoint, // a private debug-info helper, never shared with another build
        };
    }

    /// <summary>Some projects name the SDK's usual install folder outright. Point those at this SDK instead.</summary>
    string UseThisSdk(string text) => System.Text.RegularExpressions.Regex.Replace(text,
        @"[A-Z]:\\Program Files( \(x86\))?\\Microsoft Xbox 360 SDK(?=[\\/""\s;]|$)", WinPath.FromHost(Sdk).Replace("$", "$$"), System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// Many projects expect xextool in their own folder. Where it isn't there, their command uses the user's copy instead;
    /// a project's own copy always wins, and nothing is written into the project.
    /// </summary>
    internal static string UseXexTool(string commands, string folder, string xextool)
    {
        bool moves = System.Text.RegularExpressions.Regex.IsMatch(commands, @"\b(cd|chdir|pushd)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return System.Text.RegularExpressions.Regex.Replace(commands, @"""(?<path>[^""\r\n]*[\\/]xextool(\.exe)?)""|(?<![^\s&|(])(?<path>[^\s""&|<>()]*[\\/]xextool(\.exe)?)(?=[\s&|)]|$)", found =>
        {
            string path = found.Groups["path"].Value;
            if (path.Contains('%') || moves && !WinPath.IsRooted(path)) return found.Value; // can't tell where it points
            string full = WinPath.Full(WinPath.FromHost(folder), path);
            return WinPath.FileExists(full) || WinPath.FileExists(full + ".exe") ? found.Value : $"\"{xextool}\"";
        }, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    public string ToolPath(string tool) => WinPath.FromHost(Path.Combine(Bin, tool + ".exe")) is var path && WinPath.FileExists(path) ? path
        : throw new UserError($"The SDK has no tool called '{tool}'.");

    /// <summary>Runs a tool with its arguments in a response file, which avoids Windows' command-line length limit.</summary>
    public int RunWithResponse(string tool, string arguments, string folder, IDictionary<string, string> environment, Action<string> output)
    {
        string file = Path.Combine(_temp, $"{Interlocked.Increment(ref _responses)}.rsp");
        File.WriteAllText(file, UseThisSdk(arguments), Encoding.Unicode);
        return Run(ToolPath(tool), $"@\"{WinPath.FromHost(file)}\"", folder, environment, output, sdkTool: true);
    }

    /// <summary>Runs project-supplied commands (custom build steps and events) through cmd.exe, as Visual Studio does.</summary>
    public int RunScript(string commands, string folder, IDictionary<string, string> environment, Action<string> output)
    {
        // Project scripts may need this PC's own programs, such as git. The SDK's come first, and folders that hold
        // another copy of the console tools are left out.
        // Linux programs can't run inside Wine's cmd, so there only the SDK's and Wine's own are available.
        environment = new Dictionary<string, string>(environment, StringComparer.OrdinalIgnoreCase);
        var own = (System.Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(f => f.Trim('"')).Where(f => !new[] { "xbdm.dll", "xbcp.exe", "xbreboot.exe" }.Any(t => File.Exists(Path.Combine(f, t))));
        if (_wine == null) environment["PATH"] += ";" + string.Join(';', own);
        if (HasXexTool(Sdk)) commands = UseXexTool(commands, folder, WinPath.FromHost(XexTool(Sdk)));
        foreach (string name in new[] { "USERPROFILE", "HOMEDRIVE", "HOMEPATH", "APPDATA", "LOCALAPPDATA", "ProgramData", "ProgramFiles", "ProgramFiles(x86)" })
            if (System.Environment.GetEnvironmentVariable(name) is { Length: > 0 } value) environment.TryAdd(name, value);
        string file = Path.Combine(_temp, $"{Interlocked.Increment(ref _responses)}.cmd");
        string body = string.Join("\r\n", UseThisSdk(commands).ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()));
        if (_wine != null) body = Wine.MoveUnicode(body, environment);
        File.WriteAllText(file, $"@echo off\r\n{(_wine == null ? "chcp 65001 >nul\r\n" : "")}{body}\r\nexit /b %errorlevel%\r\n", new UTF8Encoding(false));
        return Run(environment["ComSpec"], $"/d /c \"{WinPath.FromHost(file)}\"", folder, environment, output);
    }

    /// <param name="program">A Windows path, or on Linux Wine's view of it.</param>
    /// <param name="sdkTool">Under Wine, the SDK's tools write their messages in Windows' Western character set.</param>
    public int Run(string program, string arguments, string folder, IDictionary<string, string> environment, Action<string> output, bool sdkTool = false)
    {
        string exitFile = "";
        ProcessStartInfo start;
        if (_wine != null) start = _wine.Command(program, arguments, folder, environment, _temp, out exitFile);
        else
        {
            start = new(program, arguments) { WorkingDirectory = folder, UseShellExecute = false };
            start.Environment.Clear();
            foreach (var (name, value) in environment) start.Environment[name] = value;
        }
        start.RedirectStandardOutput = start.RedirectStandardError = start.RedirectStandardInput = true;
        bool western = _wine != null && sdkTool;
        if (western) start.StandardOutputEncoding = start.StandardErrorEncoding = Encoding.Latin1;

        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        // The debug-info helper inherits these pipes and stays running, so waiting for end-of-file would hang.
        // Everything the tool wrote is already in the pipe once it exits; read until it goes quiet.
        var lines = new BlockingCollection<string>();
        int open = 2;
        foreach (var reader in new[] { process.StandardOutput, process.StandardError })
            new Thread(() =>
            {
                try { while (reader.ReadLine() is { } line) lines.Add(western ? Wine.FromWestern(line) : line); }
                catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { }
                Interlocked.Decrement(ref open);
            }) { IsBackground = true }.Start();
        while (true)
        {
            bool exited = process.HasExited;
            if (lines.TryTake(out var line, exited ? 150 : 50)) output(line);
            else if (exited) break;
            if (exited && Volatile.Read(ref open) == 0 && lines.Count == 0) break;
        }
        return _wine != null ? Wine.ExitCode(exitFile, process.ExitCode) : process.ExitCode;
    }

    public void Dispose()
    {
        // Ask the helper to finish writing and exit; the job object below, or stopping Wine, catches anything left.
        string helper = WinPath.FromHost(Path.Combine(Bin, "mspdbsrvX.exe"));
        if (WinPath.FileExists(helper))
            try { Run(helper, "-stop", _temp, Environment(), _ => { }); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { }
        _wine?.Dispose();
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try { Directory.Delete(_temp, true); break; }
            catch (IOException) { Thread.Sleep(100); }
            catch (UnauthorizedAccessException) { Thread.Sleep(100); }
        }
        try { Directory.Delete(Path.GetDirectoryName(_temp)!); } catch (IOException) { } // only succeeds when empty
    }

    // A job object that ends every child process when xekiln exits, even if xekiln is killed.
    static nint s_job;

    static unsafe void TieChildrenToThisProcess()
    {
        if (s_job != 0) return;
        SetErrorMode(1); // inherited: a tool that can't load a library exits with an error instead of showing a dialog
        s_job = CreateJobObjectW(0, 0);
        var limits = new ExtendedLimits { Flags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        if (s_job == 0 || !SetInformationJobObject(s_job, 9, &limits, sizeof(ExtendedLimits)) || !AssignProcessToJobObject(s_job, -1))
            throw new UserError($"Windows wouldn't isolate the build's processes (error {Marshal.GetLastPInvokeError()}).");
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint MinimumSet, MaximumSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint Priority, Scheduling;
        public ulong Io0, Io1, Io2, Io3, Io4, Io5;
        public nuint ProcessMemory, JobMemory, PeakProcess, PeakJob;
    }

    /// <summary>
    /// False if the SDK's tools can't write a path as it is in their messages. They swap letters their character set lacks for
    /// similar ones, which could name another file. Windows has several sets that they might use, so all must have the letters.
    /// </summary>
    internal static bool CanWrite(string text) => Ascii.IsValid(text)
        || (OperatingSystem.IsWindows() ? new[] { GetACP(), GetOEMCP(), GetConsoleOutputCP() }.Distinct().All(set => HasLetters(set, text)) : Wine.IsWestern(text));

    internal static unsafe bool HasLetters(uint set, string text)
    {
        if (set is 0 or 65001) return true; // no console, or UTF-8, which has every letter
        const uint noSimilarLetters = 0x400;
        int swapped = 0;
        fixed (char* start = text)
            return WideCharToMultiByte(set, noSimilarLetters, start, text.Length, null, 0, null, &swapped) > 0 && swapped == 0;
    }

    [DllImport("kernel32")] static extern uint GetACP();
    [DllImport("kernel32")] static extern uint GetOEMCP();
    [DllImport("kernel32")] static extern uint GetConsoleOutputCP();
    [DllImport("kernel32")] static extern unsafe int WideCharToMultiByte(uint set, uint flags, char* text, int length, byte* result, int size, byte* other, int* swapped);
    [DllImport("kernel32")] static extern uint SetErrorMode(uint mode);
    [DllImport("kernel32", SetLastError = true)] static extern nint CreateJobObjectW(nint attributes, nint name);
    [DllImport("kernel32", SetLastError = true)] static extern unsafe bool SetInformationJobObject(nint job, int kind, void* info, int size);
    [DllImport("kernel32", SetLastError = true)] static extern bool AssignProcessToJobObject(nint job, nint process);
}

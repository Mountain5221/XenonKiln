using System.Diagnostics;

namespace XenonKiln;

internal sealed record BuildOptions(string Configuration, Dictionary<string, string> Properties, List<string> Projects, List<string> LinkArguments, bool Verbose, int Jobs, bool Rebuild, bool Fast);

/// <summary>Builds projects in dependency order: compile, link (or make a library), then create the XEX.</summary>
internal sealed class Builder(Toolbox toolbox, BuildOptions buildOptions, TextWriter writer)
{
    readonly Toolbox tools = toolbox;
    readonly BuildOptions options = buildOptions;
    readonly TextWriter output = writer;
    readonly FileContents files = new();

    /// <summary>Item types that never affect the output.</summary>
    static readonly HashSet<string> Passive = new(StringComparer.OrdinalIgnoreCase) { "ProjectReference", "Manifest", "Xdcmake", "Bscmake", "Image", "Media" };

    readonly Dictionary<string, Project> _built = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _active = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, List<string>> _passedOn = new(StringComparer.OrdinalIgnoreCase); // libraries a static library needs
    readonly HashSet<string> _failed = new(StringComparer.OrdinalIgnoreCase);
    Solution? _solution;

    public IReadOnlyCollection<string> Failed => _failed;

    /// <summary>Identifies the SDK, so that another one means a full build.</summary>
    string Toolset => _toolset ??= tools.Sdk + "|" + string.Join('|', new[] { "cl.exe", "c1.dll", "c1xx.dll", "c2.dll", "link.exe", "lib.exe", "imagexex.exe" }.Select(t => files.Get(WinPath.FromHost(tools.Sdk) + @"\bin\win32\" + t)?.Hash));
    string? _toolset;

    /// <summary>Builds what the solution selects. Like Visual Studio, one failure doesn't stop unrelated projects.</summary>
    public int BuildSolution(Solution solution)
    {
        _solution = solution;
        if (solution.Configurations.Count > 0 && !solution.Configurations.Contains($"{options.Configuration}|Xbox 360", StringComparer.OrdinalIgnoreCase))
            throw new UserError($"The solution has no '{options.Configuration}|Xbox 360' configuration. It has: {string.Join(", ", solution.Configurations)}");
        foreach (string name in options.Projects)
            if (!solution.Projects.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                throw new UserError($"The solution has no project called '{name}'.");

        foreach (var entry in solution.Projects)
        {
            bool named = options.Projects.Contains(entry.Name, StringComparer.OrdinalIgnoreCase);
            if (options.Projects.Count > 0 && !named) continue;
            if (solution.ConfigurationFor(entry, options.Configuration, named) is not { } configuration) continue;
            try { Build(entry.Path, configuration); }
            catch (UserError e) { output.WriteLine($"  error: {e.Message}"); }
        }
        if (_built.Count == 0 && _failed.Count == 0) throw new UserError($"The solution doesn't select any projects for {options.Configuration}|Xbox 360.");
        return _built.Count;
    }

    /// <summary>Visual Studio links objects named after their source first, folder by folder, then those a project names itself.</summary>
    internal static List<string> LinkOrder(IEnumerable<(string Setting, string File)> objects)
    {
        static bool IsFolder(string setting) => setting.Length == 0 || setting[^1] is '\\' or '/';
        var all = objects.ToList();
        return [.. all.Where(o => IsFolder(o.Setting)).GroupBy(o => o.Setting, StringComparer.OrdinalIgnoreCase).SelectMany(g => g).Concat(all.Where(o => !IsFolder(o.Setting))).Select(o => o.File)];
    }

    /// <summary>
    /// False for options that make files depend on each other: precompiled headers created through extra options, minimal
    /// rebuild's shared database, and code analysis.
    /// </summary>
    internal static bool CanRunTogether(string arguments) => !System.Text.RegularExpressions.Regex.IsMatch(arguments, @"(^|[\s""])[/-](Yc|Gm(?!-)|analyze(?!-))");

    /// <summary>
    /// False when a project's own compiler switches may change which files are read or written, so xekiln can't tell what's
    /// up to date and compiles everything.
    /// </summary>
    internal static bool CanSkip(string extraSwitches) =>
        !System.Text.RegularExpressions.Regex.IsMatch(extraSwitches, @"(^|[\s""])(@|[/-](Y[cudX]|F[adeompRr]|EP?(?=[\s""]|$)|P(?=[\s""]|$)|Zs|Gm(?!-)|analyze(?!-)|link))");

    /// <summary>
    /// Deletes a precompiled header before it's made again. The compiler reuses one that still fits without listing the headers
    /// in it, so later edits to them would be missed, and it stops with an error at one that's cut short.
    /// </summary>
    internal static void DiscardPrecompiledHeader(string path) { if (WinPath.FileExists(path)) File.Delete(WinPath.ToHost(path)); }

    static IEnumerable<string> Arguments(string arguments) =>
        System.Text.RegularExpressions.Regex.Matches(arguments, @"(""[^""]*""|[^\s""])+").Select(word => word.Value.Replace("\"", ""));

    /// <summary>
    /// Existing files that a command names in any form, such as main.obj, /DEF:"my exports.def" or /ORDER:@order.txt.
    /// </summary>
    internal static List<string> FilesNamedIn(string arguments, IReadOnlyList<string> folders)
    {
        var found = new List<string>();
        foreach (string text in Arguments(arguments))
        {
            var starts = Enumerable.Range(0, text.Length).Where(i => i == 0 || ":=,@".Contains(text[i - 1]));
            foreach (string name in starts.Select(i => text[i..].Split(',')[0]).Append(text).Where(n => n.Length > 0 && n.IndexOfAny(['<', '>', '|', '?', '*']) < 0).Distinct())
                if (folders.Select(f => WinPath.Full(f, name)).FirstOrDefault(WinPath.FileExists) is { } file) found.Add(file);
        }
        return [.. found.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Supplies $(SolutionDir) and build order when a project is built by itself.</summary>
    public void Use(Solution solution) => _solution = solution;

    public Project Build(string path, string configuration)
    {
        if (_built.TryGetValue(path, out var done)) return done;
        if (_failed.Contains(path)) throw new UserError($"{WinPath.Stem(path)} failed, so projects that need it can't be built.");
        if (!_active.Add(path)) throw new UserError($"Projects reference each other in a loop: {path}");
        try { return _built[path] = BuildNew(path, configuration); }
        catch { _failed.Add(path); throw; }
        finally { _active.Remove(path); }
    }

    Project BuildNew(string path, string configuration)
    {
        var properties = new Dictionary<string, string>(options.Properties, StringComparer.OrdinalIgnoreCase) { ["Configuration"] = configuration, ["Platform"] = "Xbox 360" };
        if (_solution is { } solution)
        {
            properties.TryAdd("SolutionDir", WinPath.Folder(solution.Path));
            properties.TryAdd("SolutionPath", solution.Path);
            properties.TryAdd("SolutionName", WinPath.Stem(solution.Path));
            properties.TryAdd("SolutionFileName", WinPath.FileName(solution.Path));
            properties.TryAdd("SolutionExt", ".sln");
        }
        var project = Project.Load(path, WinPath.FromHost(tools.Sdk), properties);
        CheckConfiguration(project, configuration);
        CheckLinkOptions(project, options.LinkArguments);

        if (_solution?.Projects.FirstOrDefault(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) is { } self)
            foreach (var needed in _solution.Projects.Where(p => self.Needs.Contains(p.Id, StringComparer.OrdinalIgnoreCase)))
                if (_solution.ConfigurationFor(needed, options.Configuration) is { } theirs) Build(needed.Path, theirs);

        var libraries = new List<string>();
        foreach (var reference in project.Items.Where(i => i.Type == "ProjectReference"))
        {
            string target = WinPath.Full(project.Folder, reference.Include);
            var entry = _solution?.Projects.FirstOrDefault(p => p.Path.Equals(target, StringComparison.OrdinalIgnoreCase));
            var dependency = Build(target, entry == null ? configuration : _solution!.ConfigurationFor(entry, options.Configuration, true) ?? configuration);
            if (reference.Settings.Get("LinkLibraryDependencies").Equals("false", StringComparison.OrdinalIgnoreCase)) continue;
            string library = dependency.Kind.Equals("StaticLibrary", StringComparison.OrdinalIgnoreCase)
                ? dependency.Definition("Lib").Get("OutputFile") : dependency.Definition("Link").Get("ImportLibrary");
            library = WinPath.Full(dependency.Folder, library);
            if (WinPath.FileExists(library)) libraries.Add(library);
            // A static library can't contain the libraries it needs, so whatever links it gets them too.
            libraries.AddRange(_passedOn.GetValueOrDefault(target, []));
        }
        libraries = [.. libraries.Distinct(StringComparer.OrdinalIgnoreCase)];
        if (project.Kind.Equals("StaticLibrary", StringComparison.OrdinalIgnoreCase)) _passedOn[path] = libraries;

        var clock = Stopwatch.StartNew();
        output.WriteLine($"{project.Name} ({configuration})");
        var job = new Job(this, project);
        job.Run(libraries);
        foreach (string warning in project.Warnings) output.WriteLine($"  note: {warning}");
        output.WriteLine($"  -> {WinPath.ToHost(job.Result)}  ({(job.Worked ? "" : "nothing changed, ")}{clock.Elapsed.TotalSeconds:0.0}s)");
        return project;
    }

    /// <summary>With a separate ImageXex step, the linker can accept /XEXCONFIG without applying the file.</summary>
    internal static void CheckLinkOptions(Project project, IReadOnlyList<string> linkArguments)
    {
        if (project.Kind.ToLowerInvariant() is not ("application" or "dynamiclibrary")) return;
        string options = project.Definition("Link").Get("AdditionalOptions");
        foreach (string argument in Arguments(string.Join("\r\n", linkArguments.Prepend(options))))
            if (System.Text.RegularExpressions.Regex.IsMatch(argument, @"(?i)^[-/]XEXCONFIG(:|$)"))
                throw new UserError($"{project.Path}: /XEXCONFIG is a linker switch. xekiln runs imagexex separately, so set ImageXex.ConfigurationFile in the project instead.");
    }

    static void CheckConfiguration(Project project, string configuration)
    {
        var document = System.Xml.Linq.XDocument.Load(WinPath.ToHost(project.Path));
        var names = document.Descendants().Where(e => e.Name.LocalName == "ProjectConfiguration").Select(e => (string?)e.Attribute("Include") ?? "").ToList();
        if (!names.Contains($"{configuration}|Xbox 360", StringComparer.OrdinalIgnoreCase))
            throw new UserError($"{project.Path} has no '{configuration}|Xbox 360' configuration. It has: {string.Join(", ", names)}");
    }

    /// <summary>One project's build.</summary>
    sealed class Job(Builder owner, Project project)
    {
        readonly Dictionary<string, string> _environment = owner.tools.Environment(project["IncludePath"], project["LibraryPath"]);
        readonly string _hostFolder = WinPath.ToHost(project.Folder);
        readonly History _history = new(WinPath.Full(project.Folder, project["IntDir"].TrimEnd('\\') + "\\" + project.Name + ".x360"), owner.files, owner.options.Rebuild);
        public string Result { get; private set; } = "";
        /// <summary>False when every tool was skipped. A project's own commands don't count.</summary>
        public bool Worked { get; private set; }

        public void Run(List<string> libraries)
        {
            if (project.Kind.Equals("Makefile", StringComparison.OrdinalIgnoreCase)) { Make(); return; }
            if (project.Kind.ToLowerInvariant() is not ("application" or "dynamiclibrary" or "staticlibrary"))
                throw new UserError($"{project.Path}: {project.Kind} projects aren't supported.");
            var unsupported = project.Items.Where(i => i.Type is not ("ClCompile" or "CustomBuild" or "Library" or "Object") && !Passive.Contains(i.Type) && !i.Settings.Is("ExcludedFromBuild")).ToList();
            if (unsupported.Count > 0)
                throw new UserError($"{project.Path} builds '{unsupported[0].Include}' as <{unsupported[0].Type}>, which xekiln doesn't support.");

            CheckTargets();
            MakeFolder(project["OutDir"]);
            MakeFolder(project["IntDir"]);
            Step("PrepareForBuild", () => { });
            Step("PreBuildEvent", () => Event("PreBuildEvent"));
            Step("CustomBuild", () =>
            {
            foreach (var item in project.Items.Where(i => i.Type == "CustomBuild" && !i.Settings.Is("ExcludedFromBuild")))
                Script(item.Settings, WinPath.FileName(item.Include), item.Include);
            });

            var sources = project.Items.Where(i => i.Type == "ClCompile" && !i.Settings.Is("ExcludedFromBuild")).ToList();
            List<string> objects = [];
            Step("ClCompile", () => objects = Compile(sources));
            if (sources.Any(s => s.Settings.Get("PREfast").Equals("AnalyzeOnly", StringComparison.OrdinalIgnoreCase))) { Result = "code analysis finished"; return; }

            objects.AddRange(project.Items.Where(i => i.Type is "Object" or "Library").Select(i => i.Include));
            if (project.Kind.Equals("StaticLibrary", StringComparison.OrdinalIgnoreCase)) Step("Lib", () => MakeLibrary(objects));
            else
            {
                Step("PreLinkEvent", () => Event("PreLinkEvent"));
                Step("Link", () => Link(objects, libraries));
                Step("ImageXex", MakeXex);
            }
            Step("CustomBuildStep", () => Script(project.Definition("CustomBuildStep"), "custom build step"));
            Step("PostBuildEvent", () => Event("PostBuildEvent"));
            Step("Build", () => { });
        }

        static readonly string[] Steps = ["PrepareForBuild", "PreBuildEvent", "CustomBuild", "ClCompile", "Lib", "PreLinkEvent", "Link", "ImageXex", "CustomBuildStep", "PostBuildEvent", "Build"];
        static readonly string[] Unused = ["Deploy", "DeployToHardDrive", "DeployToDvd", "Clean", "Rebuild"]; // xekiln has no such steps
        readonly HashSet<string> _ran = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Refuses custom targets that would replace a standard step or attach to one xekiln doesn't know.</summary>
        void CheckTargets()
        {
            foreach (var target in project.Targets)
            {
                bool Named(string name) => project.Targets.Any(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (Steps.Contains(target.Name, StringComparer.OrdinalIgnoreCase)) throw new UserError($"{target.File} replaces the standard {target.Name} step, which xekiln doesn't support.");
                foreach (string hook in target.Before.Concat(target.After))
                    if (Unused.Contains(hook, StringComparer.OrdinalIgnoreCase)) project.Warn($"The custom step {target.Name} belongs to {hook}, which xekiln doesn't do, so it isn't run.");
                    else if (!Steps.Contains(hook, StringComparer.OrdinalIgnoreCase) && !Named(hook))
                        throw new UserError($"{target.File}: the custom step {target.Name} runs around {hook}, which xekiln doesn't know.");
            }
        }

        void Step(string name, Action action)
        {
            foreach (var target in project.Targets.Where(t => t.Before.Contains(name, StringComparer.OrdinalIgnoreCase))) RunTarget(target);
            action();
            foreach (var target in project.Targets.Where(t => t.After.Contains(name, StringComparer.OrdinalIgnoreCase))) RunTarget(target);
        }

        void RunTarget(CustomTarget target)
        {
            string folder = WinPath.Folder(target.File);
            if (!project.Holds(target.Element, folder) || !_ran.Add(target.Name)) return;
            foreach (string need in target.Needs)
                RunTarget(project.Targets.FirstOrDefault(t => t.Name.Equals(need, StringComparison.OrdinalIgnoreCase))
                    ?? throw new UserError($"{target.File}: the custom step {target.Name} depends on {need}, which xekiln doesn't support."));
            Step(target.Name, () =>
            {
                foreach (var task in target.Element.Elements().Where(t => project.Holds(t, folder)))
                {
                    string Get(string attribute) => project.Expand((string?)task.Attribute(attribute) ?? "").Trim();
                    void Allow(params string[] names)
                    {
                        if (task.HasElements || task.Attributes().FirstOrDefault(a => a.Name.LocalName != "Condition" && !names.Contains(a.Name.LocalName)) != null)
                            throw new UserError($"{target.File}: <{task.Name.LocalName}> in the custom step {target.Name} uses options xekiln doesn't support.");
                        if (task.Attributes().Any(a => a.Value.Contains("@("))) throw new UserError($"{target.File}: the custom step {target.Name} uses an item list, which xekiln doesn't support.");
                    }
                    switch (task.Name.LocalName)
                    {
                        case "Exec":
                            Allow("Command", "WorkingDirectory", "IgnoreExitCode", "ContinueOnError", "StandardOutputImportance", "StandardErrorImportance", "ConsoleToMSBuild");
                            owner.output.WriteLine("  " + target.Name);
                            string work = Get("WorkingDirectory") is { Length: > 0 } other ? WinPath.ToHost(WinPath.Full(project.Folder, other)) : _hostFolder;
                            int exit = RunCommands(Get("Command"), work);
                            if (Get("IgnoreExitCode").Equals("true", StringComparison.OrdinalIgnoreCase)) break;
                            if (exit != 0 && Get("ContinueOnError").ToLowerInvariant() is "true" or "warnandcontinue") project.Warn($"The custom step {target.Name} returned {exit}, which the project allows.");
                            else Check(target.Name, exit, owner.tools.Hint(Get("Command")));
                            break;
                        case "Message":
                            Allow("Text", "Importance");
                            Print(Get("Text"));
                            break;
                        case "MakeDir":
                            Allow("Directories");
                            foreach (string made in Switches.Split(Get("Directories"))) MakeFolder(made);
                            break;
                        default:
                            throw new UserError($"{target.File}: the custom step {target.Name} uses <{task.Name.LocalName}>, which xekiln doesn't support.");
                    }
                }
            });
        }

        void MakeFolder(string path) { if (path.Length > 0) Directory.CreateDirectory(WinPath.ToHost(WinPath.Full(project.Folder, path))); }
        string FullPath(string path) => WinPath.Full(project.Folder, path.Replace("\"", ""));
        void MakeFolderFor(string path) => MakeFolder(WinPath.Folder(FullPath(path)));
        void Warn(string message) { if (!project.Warnings.Contains(message)) project.Warnings.Add(message); }

        List<string> Compile(List<Item> sources)
        {
            var objects = new List<(string Setting, string File)>();
            var batches = new List<(string Arguments, bool First, List<string> Files)>();
            var units = new List<Unit>();
            var searched = Switches.Split(project["IncludePath"]).Select(FullPath).ToList();
            bool canSkip = true;
            var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var source in sources)
            {
                var settings = source.Settings;
                var switches = new List<string> { "/c", "/nologo" };
                var chosen = Switches.ForCompiler(settings, Warn);
                switches.AddRange(owner.options.Fast ? Switches.WithoutDebugHelper(chosen) : chosen);

                string header = settings.Get("PrecompiledHeader");
                bool create = header.Equals("Create", StringComparison.OrdinalIgnoreCase), use = header.Equals("Use", StringComparison.OrdinalIgnoreCase);
                if (create || use)
                {
                    string output = settings.Get("PrecompiledHeaderOutputFile");
                    switches.Add((create ? "/Yc" : "/Yu") + Switches.QuotePath(settings.Get("PrecompiledHeaderFile")));
                    if (output.Length > 0) { MakeFolderFor(output); switches.Add("/Fp" + Switches.QuotePath(output)); }
                    else canSkip = false; // the compiler picks the name
                }
                if (settings.Get("ProgramDataBaseFileName") is { Length: > 0 } database) { MakeFolderFor(database); switches.Add("/Fd" + Switches.QuotePath(database)); }
                if (settings.Get("AssemblerOutput") is { Length: > 0 } listing && !listing.Equals("NoListing", StringComparison.OrdinalIgnoreCase))
                    switches.Add("/Fa" + Switches.QuotePath(settings.Get("AssemblerListingLocation")));
                switches.Add(settings.Get("CompileAs").ToLowerInvariant() switch
                {
                    "compileasc" => "/TC",
                    "default" when WinPath.Extension(source.Include).Equals(".c", StringComparison.OrdinalIgnoreCase) => "/TC",
                    _ => "/TP", // when a project says nothing at all, the SDK compiles even .c files as C++
                });

                string target = settings.Get("ObjectFileName");
                if (target.Length == 0 || target.EndsWith('\\') || target.EndsWith('/')) seenAdd(target + WinPath.Stem(source.Include) + ".obj");
                else seenAdd(target);
                void seenAdd(string file)
                {
                    string full = WinPath.Full(project.Folder, file);
                    if (!seen.TryAdd(full, source.Include))
                        throw new UserError($"{project.Path}: '{seen[full]}' and '{source.Include}' would both compile to {WinPath.FileName(full)}. Give one its own Object File Name.");
                    objects.Add((target, file));
                }
                MakeFolderFor(objects[^1].File);
                switches.Add("/Fo" + Switches.QuotePath(target.Length == 0 ? @".\" : target));
                if (settings.Get("AdditionalOptions") is { Length: > 0 } extra) switches.Add(extra);

                string arguments = string.Join(' ', switches);
                var batch = batches.FirstOrDefault(b => b.Arguments == arguments);
                if (batch.Files == null) batches.Add(batch = (arguments, create, []));
                batch.Files.Add(source.Include);

                canSkip &= CanSkip(settings.Get("AdditionalOptions")) && !System.Text.RegularExpressions.Regex.IsMatch(arguments, @"(^|\s)/analyze");
                string debug = !System.Text.RegularExpressions.Regex.IsMatch(arguments, @"(^|[\s""])[/-]Z[iI]") ? "" : settings.Get("ProgramDataBaseFileName") is not { Length: > 0 } named ? "vc100.pdb"
                    : named[^1] is '\\' or '/' ? named + "vc100.pdb" : named;
                units.Add(new(arguments, source.Include, FullPath(objects[^1].File), create, create || use ? FullPath(settings.Get("PrecompiledHeaderOutputFile")) : "", debug.Length > 0 ? FullPath(debug) : "", settings.Is("ShowIncludes")));
                searched.AddRange(Switches.Split(settings.Get("AdditionalIncludeDirectories")).Select(FullPath));
            }
            if (canSkip) { CompileChanged(units, [.. searched.Distinct(StringComparer.OrdinalIgnoreCase)]); return LinkOrder(objects); }

            void Launch(string arguments, IEnumerable<string> files, Action<string> write) =>
                Tool("cl", arguments + "\r\n" + string.Join("\r\n", files.Select(Switches.QuotePath)), write);
            foreach (var unit in units.Where(u => u.CreatesHeader)) DiscardPrecompiledHeader(unit.PrecompiledHeader);
            // Files that create a precompiled header come first, because others need it.
            foreach (var (arguments, _, files) in batches.Where(b => b.First)) Launch(arguments, files, owner.output.WriteLine);
            var rest = batches.Where(b => !b.First).ToList();
            if (owner.options.Jobs == 1 || !rest.All(b => CanRunTogether(b.Arguments)))
                foreach (var (arguments, _, files) in rest) Launch(arguments, files, owner.output.WriteLine);
            else Together([.. rest.SelectMany(b => b.Files.Select(f => (b.Arguments, f)))], (item, write) => Launch(item.Arguments, [item.f], write));
            return LinkOrder(objects);
        }

        /// <summary>
        /// False if tools can't be relied on to name the headers or libraries they find, because of letters in this project's
        /// folder or in the paths they're given.
        /// </summary>
        bool NamesFiles(string paths) => Toolbox.CanWrite(project.Folder + paths);

        /// <summary>One source file, with full paths to what it makes and uses.</summary>
        sealed record Unit(string Arguments, string Source, string Object, bool CreatesHeader, string PrecompiledHeader, string DebugFile, bool ShowIncludes);

        /// <summary>Compiles the files whose source, headers, settings or results aren't what they were last time.</summary>
        void CompileChanged(List<Unit> units, List<string> searched)
        {
            Func<IEnumerable<string>, SortedSet<string>> FindRivals() =>
                _history.RivalFinder([.. units.Select(u => _history[u.Object]).OfType<History.Entry>().SelectMany(e => e.Inputs.Keys).Distinct(StringComparer.OrdinalIgnoreCase)], searched);
            string Command(Unit unit) => History.Digest("cl", owner.Toolset, unit.Arguments, unit.Source, _environment["INCLUDE"], project.Folder);
            var rivals = FindRivals();
            bool Current(Unit unit) => NamesFiles(FullPath(unit.Source) + unit.Arguments + _environment["INCLUDE"]) && _history.IsCurrent(unit.Object, Command(unit)) && _history[unit.Object] is { } entry && entry.Rivals.SetEquals(rivals(entry.Inputs.Keys));

            void Launch(Unit unit, Action<string> write)
            {
                string source = FullPath(unit.Source);
                var inputs = new List<string> { source };
                if (unit.PrecompiledHeader.Length > 0 && !unit.CreatesHeader) inputs.Add(unit.PrecompiledHeader);
                foreach (string file in inputs) owner.files.Get(file);
                bool known = NamesFiles(source + unit.Arguments + _environment["INCLUDE"]);
                if (unit.CreatesHeader) DiscardPrecompiledHeader(unit.PrecompiledHeader);
                var started = Start();
                try
                {
                    Tool("cl", unit.Arguments + (unit.ShowIncludes ? "" : " /showIncludes") + "\r\n" + Switches.QuotePath(unit.Source), line =>
                    {
                        const string note = "Note: including file:";
                        if (line.Contains("(no relevant changes detected)")) known = false; // minimal rebuild skipped it, so no headers are listed
                        if (line.TrimStart().StartsWith(note, StringComparison.Ordinal))
                        {
                            inputs.Add(FullPath(line[(line.IndexOf(note, StringComparison.Ordinal) + note.Length)..].Trim()));
                            if (!unit.ShowIncludes) return;
                        }
                        write(line);
                    });
                }
                finally { owner.files.Forget(unit.Object); if (unit.CreatesHeader) owner.files.Forget(unit.PrecompiledHeader); owner.files.Forget(unit.DebugFile); }
                string[] outputs = [unit.Object, .. unit.CreatesHeader ? [unit.PrecompiledHeader] : Array.Empty<string>(), .. unit.DebugFile.Length > 0 ? [unit.DebugFile] : Array.Empty<string>()];
                if (known) _history.Add(unit.Object, Command(unit), started, inputs.Distinct(StringComparer.OrdinalIgnoreCase), outputs);
            }

            int compiled = 0;
            void Run(IEnumerable<Unit> some)
            {
                var changed = some.Where(u => !Current(u)).ToList();
                if (changed.Count == 0) return;
                compiled += changed.Count;
                // If this build is stopped, what it was doing must not look finished.
                foreach (var unit in changed) _history.Remove(unit.Object);
                _history.Save();
                if (owner.options.Jobs == 1 || changed.Any(u => u.CreatesHeader) || !changed.All(u => CanRunTogether(u.Arguments)))
                    foreach (var unit in changed) Launch(unit, owner.output.WriteLine);
                else Together(changed, Launch);
            }
            try
            {
                // Files that create a precompiled header come first, because others need it.
                Run([.. units.Where(u => u.CreatesHeader)]);
                Run([.. units.Where(u => !u.CreatesHeader)]);
            }
            finally
            {
                if (compiled > 0)
                {
                    rivals = FindRivals();
                    foreach (var entry in units.Select(u => _history[u.Object]).OfType<History.Entry>()) entry.Rivals = rivals(entry.Inputs.Keys);
                    _history.Save();
                }
            }
            if (compiled > 0 && compiled < units.Count) owner.output.WriteLine($"  {units.Count - compiled} of {units.Count} files unchanged");
        }

        /// <summary>
        /// Runs the linker, librarian or XEX tool, unless nothing it uses or made has changed. <paramref name="run"/> returns
        /// any other files the tool says it read.
        /// </summary>
        void Finish(string tool, string arguments, string output, List<string> searched, bool canSkip, Func<IEnumerable<string>> run)
        {
            output = FullPath(output);
            // Tools also leave these beside the output, asked for or not.
            var made = System.Text.RegularExpressions.Regex.Matches(arguments, @"(?im)(?<=^|\s)/(OUT|PDB|PDBSTRIPPED|MAP|IMPLIB):(""(?<file>[^""]*)""|(?<file>\S+))").Select(m => FullPath(m.Groups["file"].Value))
                .Concat(new[] { ".pdb", ".lib", ".exp", ".map", ".pe", ".xdb" }.Select(e => output[..^WinPath.Extension(output).Length] + e)).Append(output).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            List<string> Named() => [.. FilesNamedIn(arguments, [project.Folder, .. searched]).Except(made, StringComparer.OrdinalIgnoreCase)];
            string command = History.Digest(tool, owner.Toolset, arguments, _environment["LIB"], project.Folder);
            var named = Named();
            SortedSet<string> Rivals(IEnumerable<string> files) => _history.RivalFinder(files, searched)(files.Where(f => WinPath.Extension(f).Equals(".lib", StringComparison.OrdinalIgnoreCase)));
            if (canSkip && _history.IsCurrent(output, command) && _history[output] is { } entry && named.All(entry.Inputs.ContainsKey) && entry.Rivals.SetEquals(Rivals([.. entry.Inputs.Keys]))) return;

            Worked = true;
            foreach (string file in named) owner.files.Get(file);
            _history.Remove(output);
            _history.Save();
            var started = Start();
            List<string> inputs;
            try { inputs = [.. run().Concat(named).Distinct(StringComparer.OrdinalIgnoreCase)]; }
            finally { foreach (string file in made) owner.files.Forget(file); }
            if (!canSkip) return;
            var fresh = made.Where(f => f.Equals(output, StringComparison.OrdinalIgnoreCase) || owner.files.Get(f) is { } seen && seen.Modified >= started.AddSeconds(-1));
            _history.Add(output, command, started, inputs, [.. fresh], Rivals(inputs));
            _history.Save();
        }

        /// <summary>
        /// Compiles several files at once, one per compiler. Each file's messages are printed together. After a failure,
        /// files already being compiled finish but no more are started.
        /// </summary>
        void Together<T>(List<T> files, Action<T, Action<string>> launch)
        {
            UserError? failure = null;
            object printing = new();
            try
            {
                Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(files, loadBalance: true), new ParallelOptions { MaxDegreeOfParallelism = owner.options.Jobs }, (item, loop) =>
                {
                    var lines = new List<string>();
                    try { launch(item, lines.Add); }
                    catch (UserError e) { loop.Stop(); Interlocked.CompareExchange(ref failure, e, null); }
                    finally { lock (printing) foreach (string line in lines) owner.output.WriteLine(line); }
                });
            }
            catch (AggregateException e) { throw e.InnerExceptions[0]; }
            if (failure != null) throw failure;
        }

        void Link(List<string> objects, List<string> libraries)
        {
            var settings = project.Definition("Link");
            MakeFolderFor(settings.Get("OutputFile"));
            var arguments = Switches.ForLinker(settings, Warn);
            arguments.InsertRange(0, ["/NOLOGO", "/ERRORREPORT:NONE", project["LinkIncremental"].Equals("true", StringComparison.OrdinalIgnoreCase) ? "/INCREMENTAL" : "/INCREMENTAL:NO"]);
            arguments.AddRange(Switches.Split(settings.Get("AdditionalDependencies")).Select(Switches.QuotePath));
            arguments.AddRange(libraries.Select(Switches.QuotePath));
            arguments.AddRange(objects.Select(Switches.QuotePath));
            arguments.Add(settings.Get("AdditionalOptions"));
            arguments.AddRange(owner.options.LinkArguments);
            Result = WinPath.Full(project.Folder, settings.Get("OutputFile"));
            string all = string.Join("\r\n", arguments);
            bool lists = System.Text.RegularExpressions.Regex.IsMatch(all, @"(?i)(^|[\s""])[/-]VERBOSE(:LIB)?(?=[\s""]|$)");
            Finish("link", all, Result, SearchedForLibraries(settings), NamesFiles(all + _environment["LIB"]), () =>
            {
                // Starting from the last link's leftovers would give a different layout from a full build.
                string leftover = Result[..^WinPath.Extension(Result).Length] + ".ilk";
                if (WinPath.FileExists(leftover)) File.Delete(WinPath.ToHost(leftover));
                var read = new List<string>();
                Tool("link", lists ? all : all + "\r\n/VERBOSE:LIB", line =>
                {
                    var searching = System.Text.RegularExpressions.Regex.Match(line, @"^\s*Searching (?<file>.+\.lib):$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (searching.Success) read.Add(FullPath(searching.Groups["file"].Value));
                    if (lists || !searching.Success && line.Trim() is not ("Searching libraries" or "Finished searching libraries")) owner.output.WriteLine(line);
                });
                return read;
            });
        }

        List<string> SearchedForLibraries(Metadata settings) =>
            [.. Switches.Split(settings.Get("AdditionalLibraryDirectories")).Concat(Switches.Split(_environment["LIB"])).Select(FullPath).Distinct(StringComparer.OrdinalIgnoreCase)];

        void MakeLibrary(List<string> objects)
        {
            var settings = project.Definition("Lib");
            MakeFolderFor(settings.Get("OutputFile"));
            var arguments = Switches.ForLibrarian(settings, Warn);
            arguments.Insert(0, "/NOLOGO");
            arguments.AddRange(Switches.Split(settings.Get("AdditionalDependencies")).Select(Switches.QuotePath));
            arguments.AddRange(objects.Select(Switches.QuotePath));
            arguments.Add(settings.Get("AdditionalOptions"));
            Result = WinPath.Full(project.Folder, settings.Get("OutputFile"));
            string all = string.Join("\r\n", arguments);
            Finish("lib", all, Result, SearchedForLibraries(settings), true, () => { Tool("lib", all); return []; });
        }

        void MakeXex()
        {
            var settings = project.Definition("ImageXex");
            string input = settings.Get("InputFile") is { Length: > 0 } explicitInput ? explicitInput : project.Definition("Link").Get("OutputFile");
            MakeFolderFor(settings.Get("ImageXexOutput"));
            var arguments = Switches.ForImager(settings, Warn);
            arguments.Insert(0, "/nologo");
            if (settings.Get("AdditionalOptions") is { Length: > 0 } extra) arguments.Add(extra);
            arguments.Add(Switches.QuotePath(input));
            Result = WinPath.Full(project.Folder, settings.Get("ImageXexOutput"));
            string all = string.Join(' ', arguments);
            // A configuration file can name more files, so then this always runs. It's quick.
            Finish("imagexex", all, Result, [], !System.Text.RegularExpressions.Regex.IsMatch(all, @"(?i)[/-]config|@"), () =>
            {
                Check("imagexex", owner.tools.Run(owner.tools.ToolPath("imagexex"), Echo("imagexex", all), _hostFolder, _environment, Print));
                string beside = FullPath(input)[..^WinPath.Extension(FullPath(input)).Length] + ".pe";
                return WinPath.FileExists(beside) ? [beside] : [];
            });
        }

        DateTime _commandEnded;

        /// <summary>The time a step starts, late enough that files a project command just made are clearly older.</summary>
        DateTime Start()
        {
            var wait = _commandEnded.AddMilliseconds(60) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero && wait.TotalSeconds < 1) Thread.Sleep(wait);
            return DateTime.UtcNow;
        }

        /// <summary>Project commands always run, because xekiln can't know everything they depend on or change.</summary>
        int RunCommands(string commands, string folder)
        {
            try { return owner.tools.RunScript(Echo("cmd", commands), folder, _environment, Print); }
            finally
            {
                owner.files.ForgetAll();
                _commandEnded = DateTime.UtcNow;
            }
        }

        /// <summary>A Makefile project only runs its own command.</summary>
        void Make()
        {
            string command = project["NMakeBuildCommandLine"];
            Worked = true;
            if (command.Length == 0) project.Warn("This Makefile project has no build command, so there's nothing to do.");
            else Check("build command", RunCommands(command, _hostFolder), owner.tools.Hint(command));
            Result = project["NMakeOutput"] is { Length: > 0 } output ? WinPath.Full(project.Folder, output) : "done";
        }

        void Event(string name) => Script(project.Definition(name), name);

        void Script(Metadata settings, string label, string source = "")
        {
            string command = settings.Get("Command");
            if (command.Length == 0) return;
            var inputs = Switches.Split(settings.Get("AdditionalInputs")).Append(source).Select(FullPath).ToList();
            foreach (string made in Switches.Split(settings.Get("Outputs")))
            {
                MakeFolderFor(made);
                // Some steps append to their output, so a rebuild must start without the old one, as in Visual Studio.
                // Only declared outputs inside the output folders are removed, never an input.
                string full = FullPath(made);
                if (new[] { "OutDir", "IntDir" }.Any(d => full.StartsWith(FullPath(project[d]).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    && !inputs.Contains(full, StringComparer.OrdinalIgnoreCase) && WinPath.FileExists(full)) File.Delete(WinPath.ToHost(full));
            }
            string message = settings.Get("Message");
            owner.output.WriteLine("  " + (message.Length > 0 ? message : label));
            Check(label, RunCommands(command, _hostFolder), owner.tools.Hint(command));
        }

        void Tool(string tool, string arguments, Action<string>? write = null)
        {
            write ??= owner.output.WriteLine;
            Worked = true;
            Check(tool, owner.tools.RunWithResponse(tool, Echo(tool, arguments, write), _hostFolder, _environment, line => { if (line.Length > 0) write("  " + line); }));
        }

        string Echo(string tool, string arguments, Action<string>? write = null)
        {
            if (owner.options.Verbose) (write ?? owner.output.WriteLine)($"  > {tool} {arguments.ReplaceLineEndings(" ")}");
            return arguments;
        }

        void Print(string line) { if (line.Length > 0) owner.output.WriteLine("  " + line); }

        void Check(string step, int exit, string hint = "")
        {
            if (exit == unchecked((int)0xC0000135))
                throw new UserError($"{project.Name} failed: {step} uses a tool that needs a missing library. Tools that can contact a console don't work inside builds.");
            if (exit != 0) throw new UserError($"{project.Name} failed: {step} returned {exit}.{hint}");
        }
    }
}

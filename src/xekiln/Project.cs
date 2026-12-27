using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace XenonKiln;

internal sealed class Metadata() : Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
{
    public Metadata(Metadata source) : this() { foreach (var (k, v) in source) this[k] = v; }
    public string Get(string name) => TryGetValue(name, out var value) ? value.Trim() : "";
    public bool Is(string name) => Get(name).Equals("true", StringComparison.OrdinalIgnoreCase);
}

internal sealed record Item(string Type, string Include, Metadata Settings);

/// <summary>A project's own build step. It runs before or after one of the standard steps.</summary>
internal sealed record CustomTarget(string Name, XElement Element, string File)
{
    string[] List(string attribute) => Switches.Split((string?)Element.Attribute(attribute) ?? "");
    public string[] Before => List("BeforeTargets");
    public string[] After => List("AfterTargets");
    public string[] Needs => List("DependsOnTargets");
}

/// <summary>
/// Reads a Visual Studio 2010 "Xbox 360" .vcxproj for one configuration. This is not MSBuild: it covers what such
/// projects use, supplies its own defaults in place of Visual Studio's, and refuses what it doesn't understand.
/// </summary>
internal sealed class Project
{
    const string SupportedToolset = "2010-01";
    public required string Path { get; init; }
    public string Folder => WinPath.Folder(Path);
    public string Name => this["ProjectName"];
    public string Kind => this["ConfigurationType"];
    public List<Item> Items { get; } = [];
    public List<CustomTarget> Targets { get; } = [];
    public List<string> Warnings { get; } = [];

    readonly Dictionary<string, string> _properties = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _fixed = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Metadata> _definitions = new(StringComparer.OrdinalIgnoreCase);
    readonly List<Action> _definitionPass = [], _itemPass = [];
    int _depth;

    public string this[string name] => _properties.GetValueOrDefault(name, "").Trim();
    public Metadata Definition(string type) => _definitions.TryGetValue(type, out var d) ? d : _definitions[type] = new();

    /// <param name="overrides">Values that win over the project's own, such as Configuration.</param>
    public static Project Load(string path, string sdk, IReadOnlyDictionary<string, string> overrides)
    {
        var project = new Project { Path = path };
        void Set(string name, string value) => project._properties[name] = value;
        Set("Platform", "Xbox 360");
        Set("ProjectDir", project.Folder);
        Set("MSBuildProjectDirectory", project.Folder.TrimEnd('\\'));
        Set("ProjectPath", path);
        Set("ProjectFileName", WinPath.FileName(path));
        Set("ProjectExt", WinPath.Extension(path));
        Set("ProjectName", WinPath.Stem(path));
        Set("MSBuildProjectName", WinPath.Stem(path));
        Set("XEDK", sdk);
        Set("XDKInstallDir", sdk + "\\");
        Set("Xbox360InstallDir", sdk + "\\");
        Set("IncludePath", $@"{sdk}\include\xbox");
        Set("LibraryPath", $@"{sdk}\lib\xbox");
        foreach (string part in new[] { "Include", "Library", "Path" }) Set("Xbox360TechPreview" + part, ""); // empty in the SDK too
        foreach (var (name, value) in overrides) { Set(name, value); project._fixed.Add(name); }

        // MSBuild order: all properties first, then item definitions, then items.
        project.ReadFile(path);
        string toolset = project["PlatformToolset"];
        if (toolset.Length > 0 && !toolset.Equals(SupportedToolset, StringComparison.OrdinalIgnoreCase))
            throw new UserError($"{path}: PlatformToolset '{toolset}' isn't supported. xekiln builds with the Xbox 360 toolset '{SupportedToolset}'.");
        project.FinishProperties();
        foreach (var step in project._definitionPass) step();
        foreach (var step in project._itemPass) step();
        return project;
    }

    void ReadFile(string path)
    {
        if (++_depth > 32) throw new UserError($"Property sheets import each other in a loop: {path}");
        XElement root;
        try { root = XDocument.Load(WinPath.ToHost(path), LoadOptions.PreserveWhitespace).Root!; }
        catch (XmlException e) { throw new UserError($"{path} isn't valid XML: {e.Message}"); }
        catch (IOException) { throw new UserError($"Can't read {path}"); }
        ReadChildren(root, path);
        _depth--;
    }

    void ReadChildren(XElement parent, string file)
    {
        string folder = WinPath.Folder(file);
        foreach (var element in parent.Elements())
        {
            string kind = element.Name.LocalName;
            switch (kind)
            {
                case "PropertyGroup":
                    if (!Holds(element, folder)) break;
                    foreach (var property in element.Elements())
                        if (Holds(property, folder)) SetProperty(property.Name.LocalName, Expand(property.Value));
                    break;
                case "ImportGroup":
                    if (Holds(element, folder)) ReadChildren(element, file);
                    break;
                case "Import":
                    if (Holds(element, folder)) Import((string?)element.Attribute("Project") ?? "", folder);
                    break;
                case "ItemDefinitionGroup":
                    _definitionPass.Add(() => ReadDefinitions(element, folder));
                    break;
                case "ItemGroup":
                    _itemPass.Add(() => ReadItems(element, folder));
                    break;
                case "Choose":
                    var chosen = element.Elements().FirstOrDefault(e => e.Name.LocalName == "Otherwise" || (e.Name.LocalName == "When" && Holds(e, folder)));
                    if (chosen != null) ReadChildren(chosen, file);
                    break;
                case "Target":
                    string name = (string?)element.Attribute("Name") ?? "";
                    Targets.RemoveAll(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); // the last one wins, as in MSBuild
                    Targets.Add(new(name, element, file));
                    break;
                case "ProjectExtensions":
                    break;
                default:
                    throw new UserError($"{file} uses <{kind}>, which xekiln doesn't support.");
            }
        }
    }

    void SetProperty(string name, string value)
    {
        if (!_fixed.Contains(name)) _properties[name] = value;
    }

    void Import(string raw, string folder)
    {
        if (raw.StartsWith("$(VCTargetsPath)", StringComparison.OrdinalIgnoreCase))
        {
            // Visual Studio's own files. xekiln has built-in equivalents instead of needing them.
            string name = raw["$(VCTargetsPath)".Length..].TrimStart('\\', '/').ToLowerInvariant();
            if (name == "microsoft.cpp.default.props") FirstDefaults();
            else if (name == "microsoft.cpp.props") { MainDefaults(); }
            else if (name.StartsWith("microsoft.cpp.upgradefrom")) Warn($"{WinPath.FileName(raw)} (settings for projects upgraded from an older Visual Studio) isn't applied.");
            else if (name != "microsoft.cpp.targets") throw new UserError($"{Path} imports {raw}, which xekiln doesn't support.");
            return;
        }
        string path = WinPath.Full(folder, Expand(raw));
        if (!WinPath.FileExists(path)) throw new UserError($"{Path} imports a file that doesn't exist: {path}");
        ReadFile(path);
    }

    void Default(string name, string value) { if (this[name].Length == 0) _properties[name] = value; }

    void FirstDefaults()
    {
        Default("ConfigurationName", this["Configuration"]);
        Default("IntDir", this["Configuration"] + "\\");
        Default("OutDir", Folder + this["Configuration"] + "\\");
        Default("CharacterSet", "MultiByte");
        Default("PlatformToolset", SupportedToolset);
        Default("PlatformToolsetVersion", "100");
        Default("PlatformShortName", "xbox");
    }

    void MainDefaults()
    {
        Default("ConfigurationType", "Application");
        Default("TargetName", Name); // projects may use these to build their own output path
        Default("TargetExt", Kind.Equals("StaticLibrary", StringComparison.OrdinalIgnoreCase) ? ".lib" : ".exe");
        string optimized = this["WholeProgramOptimization"];
        if (optimized.Length > 0 && !optimized.Equals("true", StringComparison.OrdinalIgnoreCase) && !optimized.Equals("false", StringComparison.OrdinalIgnoreCase))
            throw new UserError($"{Path}: profile-guided optimization ({optimized}) isn't supported yet.");

        _definitionPass.Add(() =>
        {
            void Define(string type, params (string Name, string Value)[] settings)
            {
                foreach (var (name, value) in settings) Definition(type)[name] = Expand(value);
            }
            string characters = this["CharacterSet"].ToLowerInvariant() switch { "unicode" => "_UNICODE;UNICODE;", "multibyte" => "_MBCS;", _ => "" };
            bool ltcg = this["WholeProgramOptimization"].Equals("true", StringComparison.OrdinalIgnoreCase);
            Define("ClCompile",
                ("WarningLevel", "Level1"), ("TreatWarningAsError", "false"), ("Optimization", "MaxSpeed"),
                ("PreprocessorDefinitions", (Kind.Equals("StaticLibrary", StringComparison.OrdinalIgnoreCase) ? "" : "_XBOX;") + characters),
                ("RuntimeLibrary", this["Configuration"].Equals("Debug", StringComparison.OrdinalIgnoreCase) ? "MultiThreadedDebug" : "MultiThreaded"),
                ("StringPooling", "false"), ("MinimalRebuild", "false"), ("ExceptionHandling", "Sync"), ("BufferSecurityCheck", "false"),
                ("FunctionLevelLinking", "false"), ("FloatingPointModel", "Fast"), ("FloatingPointExceptions", "false"),
                ("TreatWChar_tAsBuiltInType", "true"), ("ForceConformanceInForLoopScope", "true"), ("RuntimeTypeInfo", "false"),
                ("OpenMPSupport", "false"), ("CompileAs", "CompileAsCpp"), ("PrecompiledHeader", "NotUsing"),
                ("PrecompiledHeaderFile", "StdAfx.h"), ("PrecompiledHeaderOutputFile", "$(IntDir)$(TargetName).pch"),
                ("ObjectFileName", "$(IntDir)"), ("AssemblerListingLocation", "$(IntDir)"),
                ("ProgramDataBaseFileName", "$(IntDir)vc$(PlatformToolsetVersion).pdb"),
                ("WholeProgramOptimization", ltcg ? "true" : "false"),
                ("AdditionalOptions", "/FI\"$(XEDK)\\include\\xbox\\xbox_intellisense_platform.h\""));
            Define("Link",
                ("OutputFile", "$(OutputFile)"), ("ProgramDatabaseFile", "$(OutDir)$(TargetName).pdb"),
                ("ImportLibrary", "$(OutDir)$(TargetName).lib"), ("StackCommitSize", "262144"), ("AdditionalOptions", "/XEX:NO"),
                ("LinkTimeCodeGeneration", ltcg ? "UseLinkTimeCodeGeneration" : "Default"));
            Define("Lib", ("OutputFile", "$(OutputFile)"), ("LinkTimeCodeGeneration", ltcg ? "true" : "false"));
            Define("ImageXex", ("ImageXexOutput", "$(ImageXexOutput)"));
        });
    }

    void FinishProperties()
    {
        foreach (string name in new[] { "OutDir", "IntDir" })
            if (this[name].Length > 0 && !this[name].EndsWith('\\') && !this[name].EndsWith('/')) _properties[name] = this[name] + "\\";
        Default("TargetName", Name);
        Default("TargetExt", Kind.Equals("StaticLibrary", StringComparison.OrdinalIgnoreCase) ? ".lib" : ".exe");
        Default("OutputFile", this["OutDir"] + this["TargetName"] + this["TargetExt"]);
        Default("ImageXexOutput", this["OutDir"] + Name + ".xex");
        // As in the SDK's rules, the output path has the last word on the target's name.
        string output = this[this["NMakeOutput"].Length > 0 ? "NMakeOutput" : "OutputFile"];
        SetProperty("TargetName", WinPath.Stem(output));
        SetProperty("TargetExt", WinPath.Extension(output));
        SetProperty("TargetFileName", WinPath.FileName(output));
        SetProperty("TargetPath", WinPath.Full(Folder, output));
        Default("TargetDir", this["OutDir"]);
        string image = WinPath.Full(Folder, this["ImageXexOutput"]);
        Default("ImagePath", image);
        Default("ImageDir", WinPath.Folder(image).TrimEnd('\\'));
        Default("ImageFileName", WinPath.FileName(image));
        Default("ImageName", WinPath.Stem(image));
        Default("ImageExt", WinPath.Extension(image));
        Default("RemoteRoot", @"devkit:\" + (this["SolutionName"].Length > 0 ? this["SolutionName"] : Name));
        Default("RemotePath", this["RemoteRoot"] + "\\" + this[Kind.ToLowerInvariant() is "application" or "dynamiclibrary" ? "ImageFileName" : "TargetFileName"]);
        Default("LinkIncremental", "false");
    }

    void ReadDefinitions(XElement group, string folder)
    {
        if (!Holds(group, folder)) return;
        foreach (var type in group.Elements())
            if (Holds(type, folder)) ReadSettings(type, Definition(type.Name.LocalName), folder, null);
    }

    void ReadItems(XElement group, string folder)
    {
        if (!Holds(group, folder)) return;
        foreach (var element in group.Elements())
        {
            string type = element.Name.LocalName;
            if (type is "ProjectConfiguration" or "None" or "ClInclude" or "CLInclude" or "Text" || !Holds(element, folder)) continue;
            if (element.Attribute("Include") is not { } include) throw new UserError($"{Path}: <{type}> without Include isn't supported.");
            foreach (string entry in Expand(include.Value).Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (entry.IndexOfAny(['*', '?']) >= 0) throw new UserError($"{Path}: wildcards aren't supported yet ({entry}).");
                var settings = new Metadata(Definition(type));
                // Project-wide settings may mention each file, such as %(RelativeDir). Fill those in now.
                foreach (var (name, value) in settings.Where(s => s.Value.Contains("%(")).ToList())
                    settings[name] = Expand(value, n => WellKnown(entry, n) ?? "");
                ReadSettings(element, settings, folder, entry);
                Items.Add(new(type, entry, settings));
            }
        }
    }

    void ReadSettings(XElement element, Metadata settings, string folder, string? include)
    {
        foreach (var setting in element.Elements())
        {
            string Lookup(string name) => WellKnown(include ?? "x", name) is { } known ? (include == null ? $"%({name})" : known) : settings.GetValueOrDefault(name, "");
            if (Condition.IsTrue((string?)setting.Attribute("Condition"), folder, t => Expand(t, Lookup)))
                settings[setting.Name.LocalName] = Expand(setting.Value, Lookup);
        }
    }

    string? WellKnown(string include, string name)
    {
        string full = WinPath.Full(Folder, include);
        return name.ToLowerInvariant() switch
        {
            "fullpath" => full,
            "filename" => WinPath.Stem(include),
            "extension" => WinPath.Extension(include),
            "relativedir" => WinPath.Folder(include),
            "identity" => include,
            "rootdir" => full[..3],
            "directory" => WinPath.Folder(full)[3..],
            _ => null,
        };
    }

    public bool Holds(XElement element, string folder) => Condition.IsTrue((string?)element.Attribute("Condition"), folder, t => Expand(t, null, quiet: true));

    /// <summary>Replaces $(Property) and, inside items, %(Setting).</summary>
    public string Expand(string text, Func<string, string>? setting = null, bool quiet = false)
    {
        if (!text.Contains("$(") && !text.Contains('%')) return text;
        var result = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '$' or '%' && i + 1 < text.Length && text[i + 1] == '(')
            {
                int end = text.IndexOf(')', i);
                string name = end < 0 ? "" : text[(i + 2)..end].Trim();
                if (name.Length == 0 || !name.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or '.' or '-'))
                    throw new UserError($"{Path}: xekiln doesn't support this expression: {text.Trim()}");
                if (c == '%') result.Append(setting?.Invoke(name[(name.LastIndexOf('.') + 1)..]) ?? "");
                else result.Append(Property(name, quiet));
                i = end;
            }
            else if (c == '%' && i + 2 < text.Length && char.IsAsciiHexDigit(text[i + 1]) && char.IsAsciiHexDigit(text[i + 2]))
            {
                result.Append((char)Convert.ToInt32(text.Substring(i + 1, 2), 16));
                i += 2;
            }
            else result.Append(c);
        }
        return result.ToString();
    }

    string Property(string name, bool quiet)
    {
        if (_properties.TryGetValue(name, out var value)) return value;
        if (name.StartsWith("Solution", StringComparison.OrdinalIgnoreCase))
            throw new UserError($"{Path} uses $({name}), so it has to be built through its solution. Pass the .sln file to xekiln build.");
        // VS would fall back to this PC's environment variables; staying isolated means saying so instead.
        if (!quiet && !name.Equals("UserRootDir", StringComparison.OrdinalIgnoreCase))
            Warn($"$({name}) isn't defined, so it's treated as empty. Set it with -p:{name}=value.");
        return "";
    }

    public void Warn(string message) { if (!Warnings.Contains(message)) Warnings.Add(message); }
}

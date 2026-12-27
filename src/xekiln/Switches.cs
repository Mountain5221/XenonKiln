namespace XenonKiln;

/// <summary>Turns project settings into command-line switches for the SDK's tools.</summary>
internal static class Switches
{
    /// <summary>One setting. Exactly one of the shapes below applies.</summary>
    sealed record Rule(string Setting)
    {
        public string? On, Off;                    // true/false settings
        public Dictionary<string, string>? Map;    // named choices; "" means no switch
        public string? List;                       // repeated for each ;-separated value
        public string? Value;                      // prefix followed by the value
    }

    static Rule Flag(string setting, string on, string? off = null) => new(setting) { On = on, Off = off };
    static Rule List(string setting, string prefix) => new(setting) { List = prefix };
    static Rule Value(string setting, string prefix) => new(setting) { Value = prefix };
    static Rule Choice(string setting, params (string Name, string Switch)[] map) =>
        new(setting) { Map = map.ToDictionary(m => m.Name, m => m.Switch, StringComparer.OrdinalIgnoreCase) };

    static readonly Rule[] Compiler =
    [
        List("AdditionalIncludeDirectories", "/I"),
        Choice("DebugInformationFormat", ("OldStyle", "/Z7"), ("ProgramDatabase", "/Zi"), ("Disabled", "")),
        Choice("WarningLevel", ("TurnOffAllWarnings", "/W0"), ("Level1", "/W1"), ("Level2", "/W2"), ("Level3", "/W3"), ("Level4", "/W4"), ("EnableAllWarnings", "/Wall")),
        Flag("TreatWarningAsError", "/WX", "/WX-"),
        Flag("MultiProcessorCompilation", "/MP"),
        Choice("Optimization", ("Disabled", "/Od"), ("MinSpace", "/O1"), ("MaxSpeed", "/O2"), ("Full", "/Ox")),
        Choice("InlineFunctionExpansion", ("Default", ""), ("Disabled", "/Ob0"), ("OnlyExplicitInline", "/Ob1"), ("AnySuitable", "/Ob2")),
        Flag("IntrinsicFunctions", "/Oi"),
        Choice("FavorSizeOrSpeed", ("Size", "/Os"), ("Speed", "/Ot"), ("Neither", "")),
        Flag("TrapIntegerDividesOptimization", "/Oc"),
        Flag("PreschedulingOptimization", "/Ou"),
        Flag("InlineAssemblyOptimization", "/Oz"),
        Flag("EnableFiberSafeOptimizations", "/GT"),
        Flag("WholeProgramOptimization", "/GL"),
        List("PreprocessorDefinitions", "/D "),
        List("UndefinePreprocessorDefinitions", "/U "),
        Flag("UndefineAllPreprocessorDefinitions", "/u"),
        Flag("IgnoreStandardIncludePath", "/X"),
        Flag("StringPooling", "/GF", "/GF-"),
        Flag("MinimalRebuild", "/Gm-", "/Gm-"), // xekiln decides what to rebuild; the compiler's way misses some changes
        Choice("ExceptionHandling", ("Async", "/EHa"), ("Sync", "/EHsc"), ("SyncCThrow", "/EHs"), ("false", "")),
        Flag("SmallerTypeCheck", "/RTCc"),
        Choice("BasicRuntimeChecks", ("StackFrameRuntimeCheck", "/RTCs"), ("UninitializedLocalUsageCheck", "/RTCu"), ("EnableFastChecks", "/RTC1"), ("Default", "")),
        Choice("RuntimeLibrary", ("MultiThreaded", "/MT"), ("MultiThreadedDebug", "/MTd"), ("MultiThreadedDLL", "/MD"), ("MultiThreadedDebugDLL", "/MDd")),
        Choice("StructMemberAlignment", ("1Byte", "/Zp1"), ("2Bytes", "/Zp2"), ("4Bytes", "/Zp4"), ("8Bytes", "/Zp8"), ("16Bytes", "/Zp16"), ("Default", "")),
        Flag("BufferSecurityCheck", "/GS", "/GS-"),
        Flag("FunctionLevelLinking", "/Gy", "/Gy-"),
        Choice("FloatingPointModel", ("Precise", "/fp:fast"), ("Strict", "/fp:strict"), ("Fast", "/fp:fast")), // the SDK turns Precise into Fast
        Flag("FloatingPointExceptions", "/fp:except", "/fp:except-"),
        Flag("DisableLanguageExtensions", "/Za"),
        Flag("TreatWChar_tAsBuiltInType", "/Zc:wchar_t", "/Zc:wchar_t-"),
        Flag("ForceConformanceInForLoopScope", "/Zc:forScope", "/Zc:forScope-"),
        Choice("DeduceVariableType", ("Default", ""), ("false", "/Zc:auto-"), ("true", "/Zc:auto")),
        Flag("RuntimeTypeInfo", "/GR", "/GR-"),
        Flag("OpenMPSupport", "/openmp", "/openmp-"),
        Flag("ExpandAttributedSource", "/Fx"),
        Choice("AssemblerOutput", ("NoListing", ""), ("AssemblyCode", "/FA"), ("AssemblyAndMachineCode", "/FAc"), ("AssemblyAndSourceCode", "/FAs"), ("All", "/FAcs")),
        List("DisableSpecificWarnings", "/wd"),
        List("TreatSpecificWarningsAsErrors", "/we"),
        List("ForcedIncludeFiles", "/FI"),
        Flag("ShowIncludes", "/showIncludes"),
        Flag("UseFullPaths", "/FC"),
        Flag("OmitDefaultLibName", "/Zl"),
        Flag("RegisterReservation", "/QVMXReserve"),
        Flag("AnalyzeStalls", "/QXSTALLS"),
        Choice("CallAttributedProfiling", ("Disabled", ""), ("Callcap", "/callcap"), ("Fastcap", "/fastcap")),
        Flag("EnablePREfast", "/analyze"),
        Choice("PREfast", ("Disabled", ""), ("Analyze", "/analyze"), ("AnalyzeOnly", "/analyze:only")),
    ];

    static readonly Rule[] Linker =
    [
        Value("OutputFile", "/OUT:"),
        Value("Version", "/VERSION:"),
        List("AdditionalLibraryDirectories", "/LIBPATH:"),
        Choice("ShowProgress", ("NotSet", ""), ("LinkVerbose", "/VERBOSE"), ("LinkVerboseLib", "/VERBOSE:Lib"), ("LinkVerboseICF", "/VERBOSE:ICF"), ("LinkVerboseREF", "/VERBOSE:REF")),
        Flag("TreatLinkerWarningAsErrors", "/WX", "/WX:NO"),
        Choice("ForceFileOutput", ("Enabled", "/FORCE"), ("MultiplyDefinedSymbolOnly", "/FORCE:MULTIPLE"), ("UndefinedSymbolOnly", "/FORCE:UNRESOLVED")),
        List("SpecifySectionAttributes", "/SECTION:"),
        Flag("IgnoreAllDefaultLibraries", "/NODEFAULTLIB"),
        List("IgnoreSpecificDefaultLibraries", "/NODEFAULTLIB:"),
        Value("ModuleDefinitionFile", "/DEF:"),
        Value("AutomaticModuleDefinitionFile", "/AutoDEF:"),
        List("ForceSymbolReferences", "/INCLUDE:"),
        List("DelayLoadDLLs", "/DELAYLOAD:"),
        Flag("GenerateDebugInformation", "/DEBUG"),
        Value("ProgramDatabaseFile", "/PDB:"),
        Value("StripPrivateSymbols", "/PDBSTRIPPED:"),
        Flag("MapExports", "/MAPINFO:EXPORTS"),
        Flag("OptimizeReferences", "/OPT:REF", "/OPT:NOREF"),
        Flag("EnableCOMDATFolding", "/OPT:ICF", "/OPT:NOICF"),
        Value("FunctionOrder", "/ORDER:@"),
        Choice("LinkTimeCodeGeneration", ("Default", ""), ("UseLinkTimeCodeGeneration", "/LTCG")),
        Value("EntryPointSymbol", "/ENTRY:"),
        Flag("NoEntryPoint", "/NOENTRY"),
        Flag("SetChecksum", "/RELEASE"),
        Value("BaseAddress", "/BASE:"),
        Flag("FixedBaseAddress", "/FIXED", "/FIXED:NO"),
        Value("ImportLibrary", "/IMPLIB:"),
        List("MergeSections", "/MERGE:"),
        Flag("LinkDLL", "/DLL"),
    ];

    static readonly Rule[] Librarian =
    [
        Value("OutputFile", "/OUT:"),
        List("AdditionalLibraryDirectories", "/LIBPATH:"),
        Value("ModuleDefinitionFile", "/DEF:"),
        Flag("IgnoreAllDefaultLibraries", "/NODEFAULTLIB"),
        List("IgnoreSpecificDefaultLibraries", "/NODEFAULTLIB:"),
        List("ExportNamedFunctions", "/EXPORT:"),
        Value("ForceSymbolReferences", "/INCLUDE:"),
        List("RemoveObjects", "/REMOVE:"),
        Flag("TreatLibWarningAsErrors", "/WX", "/WX:NO"),
        Flag("Verbose", "/VERBOSE"),
        Flag("LinkTimeCodeGeneration", "/LTCG"),
    ];

    static readonly Rule[] Imager =
    [
        Value("ConfigurationFile", "/config:"),
        Value("ImageXexOutput", "/out:"),
        Value("TitleID", "/titleid:"),
        Value("LanKey", "/lankey:"),
        Value("BaseAddress", "/baseaddr:"),
        Value("HeapSize", "/xapiheap:"),
        Value("WorkspaceSize", "/workspace:"),
        List("AdditionalSections", "/section:"),
        Flag("ExportByName", "/exportnames"),
        Flag("OpticalDiscDriveMapping", "/privilege:2"),
        Flag("Pal50Incompatible", "/privilege:10"),
        Flag("MultiDiscTitle", "/privilege:15 /privilege:16"),
        Flag("PreferBigButtonInput", "/privilege:25"),
        Flag("CrossPlatformSystemLink", "/privilege:14"),
        Flag("AllowAvatarGetMetadata", "/privilege:29"),
        Flag("AllowControllerSwapping", "/privilege:30"),
        Flag("RequireFullExperience", "/privilege:34"),
        Flag("GameVoiceRequiredUI", "/privilege:35"),
        Flag("KinectElevationControl", "/privilege:37"),
        Choice("KinectSupportLevel", ("None", ""), ("RequiresTracking", "/privilege:38"), ("SupportsTracking", "/privilege:39")),
    ];

    /// <summary>Settings the builder handles itself, or that have no effect on an Xbox 360 build.</summary>
    static readonly HashSet<string> Handled = new(StringComparer.OrdinalIgnoreCase)
    {
        "AdditionalOptions", "AdditionalDependencies", "SuppressStartupBanner", "ExcludedFromBuild",
        // compiler
        "PrecompiledHeader", "PrecompiledHeaderFile", "PrecompiledHeaderOutputFile", "ObjectFileName", "ProgramDataBaseFileName",
        "AssemblerListingLocation", "CompileAs", "ErrorReporting", "CompileAsManaged", "CallingConvention", "OmitFramePointers",
        "EnableEnhancedInstructionSet", "BrowseInformation", "BrowseInformationFile", "PREfastDisabledDirectories",
        // linker; the last lines are PC-only settings the SDK's own rules discard
        "GenerateMapFile", "MapFileName", "StackReserveSize", "StackCommitSize", "HeapReserveSize", "HeapCommitSize",
        "LinkErrorReporting", "ManifestFile", "GenerateManifest", "EnableUAC", "SubSystem", "TargetMachine", "Machine",
        "RandomizedBaseAddress", "DataExecutionPrevention", "ProfileGuidedDatabase", "LargeAddressAware", "ImageHasSafeExceptionHandlers",
        "UseUnicodeResponseFiles", "InputFile",
    };

    /// <summary>
    /// For --fast: debug information goes into each object (/Z7) instead of a .pdb shared through a helper (/Zi). The code is
    /// the same. Switches in a project's own extra options are left alone.
    /// </summary>
    public static IEnumerable<string> WithoutDebugHelper(IEnumerable<string> switches) => switches.Select(s => s == "/Zi" ? "/Z7" : s);

    public static List<string> ForCompiler(Metadata s, Action<string> warn) => Build(Compiler, s, "compiler", warn);
    public static List<string> ForLinker(Metadata s, Action<string> warn)
    {
        var result = Build(Linker, s, "linker", warn);
        // The SDK reserves exactly what it commits.
        if (s.Get("StackCommitSize") is { Length: > 0 } stack) result.Add($"/STACK:{stack},{stack}");
        if (s.Get("HeapReserveSize") is { Length: > 0 } heap) result.Add($"/HEAP:{heap}" + (s.Get("HeapCommitSize") is { Length: > 0 } commit ? "," + commit : ""));
        if (s.Is("GenerateMapFile")) result.Add(s.Get("MapFileName") is { Length: > 0 } map ? "/MAP:" + QuotePath(map) : "/MAP");
        return result;
    }
    public static List<string> ForLibrarian(Metadata s, Action<string> warn) => Build(Librarian, s, "library", warn);
    public static List<string> ForImager(Metadata s, Action<string> warn) => Build(Imager, s, "XEX", warn);

    static List<string> Build(Rule[] rules, Metadata settings, string tool, Action<string> warn)
    {
        var result = new List<string>();
        foreach (var rule in rules)
        {
            string value = settings.Get(rule.Setting);
            if (value.Length == 0) continue;
            if (rule.On != null)
            {
                if (value.Equals("true", StringComparison.OrdinalIgnoreCase)) result.Add(rule.On);
                else if (!value.Equals("false", StringComparison.OrdinalIgnoreCase)) throw new UserError($"{rule.Setting} should be true or false, not '{value}'.");
                else if (rule.Off != null) result.Add(rule.Off);
            }
            else if (rule.Map != null)
            {
                if (!rule.Map.TryGetValue(value, out var mapped)) throw new UserError($"{rule.Setting} has a value xekiln doesn't support: '{value}'.");
                if (mapped.Length > 0) result.Add(mapped);
            }
            else if (rule.List != null) result.AddRange(Split(value).Select(v => rule.List + (rule.Setting.EndsWith("PreprocessorDefinitions") ? Quote(v) : QuotePath(v))));
            else result.Add(rule.Value + QuotePath(value));
        }
        var known = rules.Select(r => r.Setting).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string name in settings.Keys)
            if (!known.Contains(name) && !Handled.Contains(name) && settings.Get(name).Length > 0)
                warn($"The {tool} setting {name} isn't supported and was ignored.");
        return result;
    }

    public static string[] Split(string value) => value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Quotes a path. Projects sometimes add quotes of their own, which are never part of a Windows path.</summary>
    public static string QuotePath(string value) => Quote(value.Replace("\"", ""));

    /// <summary>Quotes an argument by the C runtime's rules, which all of these tools share.</summary>
    public static string Quote(string value)
    {
        if (value.Length > 0 && value.All(c => !char.IsWhiteSpace(c) && c != '"')) return value;
        var result = new System.Text.StringBuilder("\"");
        int slashes = 0;
        foreach (char c in value)
        {
            if (c == '\\') { slashes++; continue; }
            // A quote the project already escaped keeps its single backslash.
            if (c == '"') { result.Append('\\', Math.Max(slashes, 1)); slashes = 0; }
            else { result.Append('\\', slashes); slashes = 0; }
            result.Append(c);
        }
        return result.Append('\\', slashes * 2).Append('"').ToString();
    }
}

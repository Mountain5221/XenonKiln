using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using XenonKiln;

public class ConditionTests
{
    static bool Eval(string text) => Condition.IsTrue(text, @"C:\p\", t => t.Replace("$(A)", "one").Replace("$(Empty)", ""));

    [Theory]
    [InlineData("'$(A)'=='ONE'", true)]
    [InlineData("'$(A)|x' != 'one|x'", false)]
    [InlineData("'$(Empty)' == '' and !('$(A)' == 'two')", true)]
    [InlineData("'$(A)'=='two' or true", true)]
    [InlineData("exists('$(Empty)')", false)]
    [InlineData("HasTrailingSlash('a\\')", true)]
    [InlineData("", true)]
    public void Evaluates(string text, bool expected) => Assert.Equal(expected, Eval(text));

    [Theory]
    [InlineData("'a' == ")]
    [InlineData("'a' 'b'")]
    [InlineData("$([System.IO.Path]::Combine('a','b'))")]
    public void RefusesWhatItCannotRead(string text) => Assert.Throws<UserError>(() => Eval(text));
}

public class PathTests
{
    [Theory]
    [InlineData(@"C:\a\b\", @"..\c.cpp", @"C:\a\c.cpp")]
    [InlineData(@"C:\a\b", @"d/e\", @"C:\a\b\d\e\")]
    [InlineData(@"C:\a", @"D:\x\.\y", @"D:\x\y")]
    public void Resolves(string folder, string path, string expected) => Assert.Equal(expected, WinPath.Full(folder, path));

    [Fact]
    public void TranslatesForWine()
    {
        Assert.Equal(@"Z:\home\me\a.cpp", WinPath.FromHost("/home/me/a.cpp", windows: false));
        Assert.Equal("/home/me/a.cpp", WinPath.ToHost(@"Z:\home\me\a.cpp", windows: false));
        Assert.Equal(@"C:\a", WinPath.ToHost(@"C:\a", windows: true));
    }

    [Fact]
    public void FindsFilesAsWindowsDoes()
    {
        if (OperatingSystem.IsWindows()) return; // Windows does this itself
        string folder = Directory.CreateTempSubdirectory("xekiln-case").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "Source"));
            File.WriteAllText(Path.Combine(folder, "Source", "Main.cpp"), "");
            string wine = WinPath.FromHost(folder);
            Assert.True(WinPath.FileExists(wine + @"\SOURCE\main.CPP"));
            Assert.True(WinPath.FileExists(wine + @"\source\Main.cpp.")); // Windows ignores the last dot, and an SDK sample has one
            Assert.Equal(folder + "/Source/New.cpp", WinPath.ToHost(wine + @"\source\New.cpp"));
            Assert.Equal(folder + "/Source/", WinPath.ToHost(wine + @"\source\"));
            Assert.False(WinPath.FileExists(@"C:\Source\Main.cpp"));
            Assert.StartsWith("/", WinPath.ToHost(@"C:\x"));
        }
        finally { Directory.Delete(folder, true); }
    }
}

public class WineTests
{
    [Theory]
    [InlineData(@"""Z:\a & b\t.exe"" /out:a&b.xex", @"""Z:\a & b\t.exe"" /out:a^&b.xex")]
    [InlineData(@"t (x) ""(y)"" 100%", @"t ^(x^) ""(y)"" 100%")]
    public void KeepsSpecialCharactersOutOfCmdsHands(string command, string expected) => Assert.Equal(expected, Wine.Escape(command));

    [Fact]
    public void MovesOtherAlphabetsIntoVariables()
    {
        var environment = new Dictionary<string, string> { ["A"] = "1" };
        Assert.Equal("copy a.txt \"%XEKILN_TEXT1% b\\%XEKILN_TEXT2%\"", Wine.MoveUnicode("copy a.txt \"é b\\日本\"", environment));
        Assert.Equal("é", environment["XEKILN_TEXT1"]);
        Assert.Equal("日本", environment["XEKILN_TEXT2"]);
    }

    [Theory]
    [InlineData(new byte[] { 0x7A, 0xE9, 0x20, 0x96, 0x80 }, "z\u00E9 \u2013\u20AC")]
    [InlineData(new byte[] { 0x8A, 0x9C, 0x9F, 0xFF }, "\u0160\u0153\u0178\u00FF")]
    [InlineData(new byte[] { 0x61, 0x5C, 0x62 }, @"a\b")]
    public void ReadsTheToolsCharacterSet(byte[] written, string expected) => Assert.Equal(expected, Wine.OutputEncoding(sdkTool: true, 437).GetString(written));

    [Theory]
    [InlineData(new byte[] { 0x82, 13, 10 }, 437)]
    [InlineData(new byte[] { 0xe9, 13, 10 }, 1252)]
    public void ReadsWineCommandOutput(byte[] sample, int expected)
    {
        int page = Wine.CommandCodePage(sample);
        Assert.Equal(expected, page);
        Assert.Equal("é\r\n", Wine.OutputEncoding(sdkTool: false, page).GetString(sample));
    }

    [Theory]
    [InlineData("Z:\\caf\u00E9 \u2013 \u20AC\\a.h", true)]
    [InlineData("Z:\\x\u0141\\a.h", false)]
    [InlineData("Z:\\\u044F\\a.h", false)]
    public void KnowsWhichPathsTheToolsCanWrite(string path, bool expected) => Assert.Equal(expected, Wine.IsWestern(path));

    [Theory]
    [InlineData(1252, "caf\u00E9 \u0160", true)]
    [InlineData(1252, "\u0141", false)] // would become L
    [InlineData(437, "caf\u00E9", true)]
    [InlineData(437, "\u0160", false)] // would become S
    [InlineData(1251, "\u044F", true)]
    [InlineData(65001, "\u0141\u044F", true)]
    public void KnowsWhichLettersWindowsSwaps(uint set, string text, bool expected)
    {
        if (OperatingSystem.IsWindows()) Assert.Equal(expected, Toolbox.HasLetters(set, text));
    }

    [Fact]
    public void ReadsWholeExitCodes()
    {
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "-1073741515\r\n");
            Assert.Equal(unchecked((int)0xC0000135), Wine.ExitCode(file, 53));
        }
        finally { File.Delete(file); }
        Assert.Equal(1, Wine.ExitCode(file, 0)); // no result is never success
    }
}

/// <summary>XEKILN_HOME can be a folder that holds other things, so only what xekiln made may be deleted.</summary>
public sealed class OwnershipTests : IDisposable
{
    readonly string _home = Directory.CreateTempSubdirectory("xekiln-home").FullName;
    public void Dispose() => Directory.Delete(_home, true);

    string Put(params string[] path)
    {
        string file = Path.Combine([_home, .. path]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "x");
        return file;
    }

    [Fact]
    public void ClearsOnlyItsOwnOldSessions()
    {
        string theirs = Put("theirs", "keep.txt"), old = Put("old", Toolbox.SessionMarker), recent = Put("recent", Toolbox.SessionMarker);
        foreach (string file in new[] { theirs, old }) Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(file)!, DateTime.UtcNow.AddDays(-3));
        Toolbox.ClearAbandoned(_home);
        Assert.True(File.Exists(theirs));
        Assert.True(File.Exists(recent));
        Assert.False(Directory.Exists(Path.GetDirectoryName(old)));
    }

    [Fact]
    public void ClearsOnlySetupsThatWereStopped()
    {
        string theirs = Put("sdk.partial-theirs", "keep.txt"), stopped = Put("sdk.partial-12345678", "bin", "cl.exe");
        Put("sdk.partial-12345678.lock");
        Put("sdk.partial-87654321.lock"); // stopped before its folder was made
        using (var running = new Unfinished(_home))
        {
            string busy = Put(Path.GetFileName(running.Folder), "part.h");
            Assert.Equal(2, Unfinished.Clear(_home));
            Assert.True(File.Exists(busy));
            Assert.True(File.Exists(theirs));
            Assert.False(Directory.Exists(Path.Combine(_home, "sdk.partial-12345678")));
        }
        Assert.Equal([Path.GetDirectoryName(theirs)!], Directory.GetFileSystemEntries(_home));
        Assert.Equal(0, Unfinished.Clear(_home));
        Assert.Equal(0, Unfinished.Clear(Path.Combine(_home, "none")));
    }

    [Fact]
    public void RequiresThe32BitRuntimeEvenWhenWinebootSucceeded()
    {
        string prefix = Path.Combine(_home, "wine", "prefix");
        foreach (string file in new[] { "cmd.exe", "kernel32.dll" })
            Put("wine", "prefix", "drive_c", "windows", "system32", file);
        Assert.Contains("32-bit", Assert.Throws<UserError>(() => Wine.CheckRuntime(prefix)).Message);
        foreach (string file in new[] { "cmd.exe", "kernel32.dll" })
            Put("wine", "prefix", "drive_c", "windows", "syswow64", file);
        Wine.CheckRuntime(prefix);
    }

    [Fact]
    public void LeavesAnotherWineFolderAlone()
    {
        Wine.CheckFolder(_home); // nothing there
        Directory.CreateDirectory(Path.Combine(_home, "wine"));
        Wine.CheckFolder(_home); // empty
        string theirs = Put("wine", "keep.txt");
        Assert.Throws<UserError>(() => Wine.CheckFolder(_home));
        if (OperatingSystem.IsWindows()) return; // Wine.Remove only runs on Linux, and deletes a lock file it holds open
        bool ran = false;
        Assert.True(Wine.Remove(_home, () => ran = true));
        Assert.True(ran);
        Assert.True(File.Exists(theirs));
    }

    [Theory]
    [InlineData("x360-wine.txt")] // all that earlier versions wrote
    [InlineData("xekiln-owned.txt")]
    public void RemovesItsOwnWineFolder(string marker)
    {
        if (OperatingSystem.IsWindows()) return; // Wine.Remove only runs on Linux, and deletes a lock file it holds open
        Put("wine", marker);
        Put("wine", "prefix", "system.reg");
        Wine.CheckFolder(_home);
        Assert.True(Wine.Remove(_home, () => { }));
        Assert.Empty(Directory.GetFileSystemEntries(_home));
    }
}

public class SwitchTests
{
    static Metadata Settings(params (string, string)[] values)
    {
        var m = new Metadata();
        foreach (var (k, v) in values) m[k] = v;
        return m;
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData(@"C:\a b\", "\"C:\\a b\\\\\"")]
    [InlineData("N=\"x\"", "\"N=\\\"x\\\"\"")]
    [InlineData("N=\\\"x\\\"", "\"N=\\\"x\\\"\"")]
    public void Quotes(string value, string expected) => Assert.Equal(expected, Switches.Quote(value));

    [Fact]
    public void TreatsQuotesInsidePathsAsQuoting() => Assert.Equal([@"/section:FFFF0001=Release\spa.bin", "/section:\"A=b c.bin\""],
        Switches.ForImager(Settings(("AdditionalSections", "FFFF0001=\"Release\\spa.bin\";A=\"b c.bin\"")), _ => { }));

    [Theory]
    [InlineData("ProgramDatabase", "/Z7")]
    [InlineData("OldStyle", "/Z7")]
    [InlineData("Disabled", null)]
    public void FastKeepsDebugInformationInObjects(string format, string? expected) => Assert.Equal(expected == null ? ["/Ox"] : [expected, "/Ox"],
        Switches.WithoutDebugHelper(Switches.ForCompiler(Settings(("DebugInformationFormat", format), ("Optimization", "Full")), _ => { })));

    [Fact]
    public void WarnsAboutUnknownSettingsAndRejectsUnknownValues()
    {
        var warnings = new List<string>();
        Assert.Equal(["/Ox"], Switches.ForCompiler(Settings(("Optimization", "Full"), ("Mystery", "1")), warnings.Add));
        Assert.Contains("Mystery", Assert.Single(warnings));
        Assert.Throws<UserError>(() => Switches.ForCompiler(Settings(("Optimization", "Extreme")), warnings.Add));
    }
}

public class ReleaseTests
{
    [Fact]
    public void DebugInformationHidesTheBuildFolder()
    {
#if !DEBUG
        using var file = File.OpenRead(typeof(WinPath).Assembly.Location);
        using var image = new System.Reflection.PortableExecutable.PEReader(file);
        var embedded = image.ReadDebugDirectory().Single(e => e.Type == System.Reflection.PortableExecutable.DebugDirectoryEntryType.EmbeddedPortablePdb);
        using var symbols = image.ReadEmbeddedPortablePdbDebugDirectoryData(embedded);
        var reader = symbols.GetMetadataReader();
        var names = reader.Documents.Select(d => reader.GetString(reader.GetDocument(d).Name)).ToList();
        Assert.Contains("/_/src/xekiln/Program.cs", names);
        Assert.All(names, n => Assert.StartsWith("/_/", n));
#endif
    }

    [Theory]
    [InlineData("2.0.21256.3", true)]
    [InlineData("2.0.20353.0", false)]
    [InlineData("unknown", false)]
    public void NotesUntestedSdkVersions(string version, bool tested) => Assert.Equal(tested, SdkInstaller.VersionNote(version) == null);
}

public class ManifestTests
{
    [Fact]
    public void KeepsOnlyWhatBuildsNeed()
    {
        const string manifest = """
            0000,dev,file,XDK,XDK\include\xbox\a.h,,2,X
            0409,dev,file,XDK,XDK\bin\win32\tool.exe,,2,X
            0411,dev,file,XDK,XDK\bin\win32\japanese.exe,,2,X
            0000,dev,copy,XDK,XDK\Source\crt\b.h,XDK\include\xbox\b.h,,2,X
            0000,dev,file,PROGRAMFILES,PROGRAMFILES\MSBuild\x.targets,,2,X
            0000,dev,file,XDK,XDK\include\..\..\evil.dll,,2,X
            0000,dev,file,XDK,XDK\include\xbox\bad	name.h,,2,X
            0000,dev,addreg,HKLM,SOFTWARE\Microsoft\Xbox,,2,X
            0000,dev,file,XDK,XDK\doc\help.chm,,2,X
            0000,dev,file,XDK,XDK\lib\win32\vs2010\pc.lib,,2,X
            0000,dev,file,XDK,XDK\bin\win32\XBCP.exe,,2,X
            """;
        var plan = SdkInstaller.MakePlan(manifest);
        Assert.Equal(["XDK\\bin\\win32\\tool.exe", "XDK\\include\\xbox\\a.h", "XDK\\Source\\crt\\b.h"], plan.Targets.Keys.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(@"include\xbox\b.h", Assert.Single(plan.Targets[@"XDK\Source\crt\b.h"]));
        Assert.Equal(1, plan.Ignored);
    }
}

public sealed class XexToolTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("xekiln-xextool").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    sealed class Download(byte[] data) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(data) });
    }

    static byte[] Zip(params string[] names)
    {
        using var data = new MemoryStream();
        using (var zip = new ZipArchive(data, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string name in names)
            {
                using var file = zip.CreateEntry(name).Open();
                file.Write("MZ new"u8);
            }
        }
        return data.ToArray();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InstallsOnlyTheVerifiedExecutable(bool archive)
    {
        string target = Toolbox.XexTool(_folder);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, "MZ old");
        byte[] data = archive ? Zip("tools/XexTool.exe", "../other.txt") : "MZ new"u8.ToArray();
        using var client = new HttpClient(new Download(data));
        XexToolDownload.Install(client, _folder, "https://example.org/tool", Convert.ToHexStringLower(SHA256.HashData(data)));
        Assert.Equal("MZ new", File.ReadAllText(target));
        Assert.Equal([target], Directory.GetFiles(_folder, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void FailedDownloadsLeaveTheOldCopyAndNoTemporaryFiles()
    {
        string target = Toolbox.XexTool(_folder);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, "MZ old");
        const string url = "https://example.org/tool";
        foreach (byte[] data in new[] { Zip("other.exe"), Zip("xextool.exe", "tools/XexTool.exe"), "MZ wrong"u8.ToArray() })
        {
            using var client = new HttpClient(new Download(data));
            string hash = data[0] == 'M' ? new string('0', 64) : Convert.ToHexString(SHA256.HashData(data));
            Assert.Throws<UserError>(() => XexToolDownload.Install(client, _folder, url, hash));
            Assert.Equal("MZ old", File.ReadAllText(target));
            Assert.Equal([target], Directory.GetFiles(_folder, "*", SearchOption.AllDirectories));
        }
    }

    [Fact]
    public void RequiresHttpsAndACompleteDigest()
    {
        using var client = new HttpClient(new Download([]));
        Assert.Throws<UserError>(() => XexToolDownload.Install(client, _folder, "http://example.org/tool", new string('0', 64)));
        Assert.Throws<UserError>(() => XexToolDownload.Install(client, _folder, "https://example.org/tool", "bad"));
    }

    [Fact]
    public void AddsTheUsersOwnCopy()
    {
        string sdk = Path.Combine(_folder, "sdk"), mine = Path.Combine(_folder, "my xextool.exe"), text = Path.Combine(_folder, "readme.txt");
        Directory.CreateDirectory(Path.Combine(sdk, "bin", "win32"));
        File.WriteAllText(mine, "MZ mine");
        File.WriteAllText(text, "not a program");
        Assert.Throws<UserError>(() => Toolbox.AddXexTool(sdk, text));
        Assert.Throws<UserError>(() => Toolbox.AddXexTool(sdk, Path.Combine(_folder, "missing.exe")));
        Assert.False(Toolbox.HasXexTool(sdk));
        Toolbox.AddXexTool(sdk, mine);
        Toolbox.AddXexTool(sdk, mine); // replacing it is fine
        Assert.True(Toolbox.HasXexTool(sdk));
        Assert.True(File.Exists(mine));
    }

    [Theory]
    [InlineData(@"""C:\no where\xextool.exe"" -m r ""a b.xex""", @"""X"" -m r ""a b.xex""")]
    [InlineData(@"tools\XexTool -e d a.xex", @"""X"" -e d a.xex")]
    [InlineData(@"echo hi & .\xextool.exe a.xex", @"echo hi & ""X"" a.xex")]
    [InlineData(@"own\xextool.exe a.xex", @"own\xextool.exe a.xex")]
    [InlineData(@"xextool a.xex", @"xextool a.xex")]
    [InlineData("cd out\nin\\xextool.exe a.xex", "cd out\nin\\xextool.exe a.xex")]
    [InlineData(@"""%HERE%\xextool.exe"" a.xex", @"""%HERE%\xextool.exe"" a.xex")]
    public void PointsProjectsAtItOnlyWhenTheirsIsMissing(string command, string expected)
    {
        Directory.CreateDirectory(Path.Combine(_folder, "own"));
        File.WriteAllText(Path.Combine(_folder, "own", "xextool.exe"), "MZ");
        Assert.Equal(expected, Toolbox.UseXexTool(command, _folder, "X"));
    }
}

public class ConsoleStubTests
{
    // A minimal PE32 image with one section and one named export. No SDK or system DLL is needed.
    static byte[] Library()
    {
        var image = new byte[1024];
        void Put(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(offset), value);
        Put(0, 0x5A4D);
        Put(60, 64);
        Put(64, 0x4550);
        Put(68, 0x0001014C); // x86, one section
        Put(84, 224);
        Put(88, 0x10B);
        Put(88 + 96, 0x1000);
        const int section = 88 + 224;
        Put(section + 8, 512);
        Put(section + 12, 0x1000);
        Put(section + 16, 512);
        Put(section + 20, 512);
        const int exports = 512;
        Put(exports + 16, 1);
        Put(exports + 20, 1);
        Put(exports + 24, 1);
        Put(exports + 28, 0x1028);
        Put(exports + 32, 0x102C);
        Put(exports + 36, 0x1030);
        Put(exports + 40, 0x1100);
        Put(exports + 44, 0x1034);
        "_Example@8\0"u8.CopyTo(image.AsSpan(exports + 52));
        return image;
    }

    [Fact]
    public void KeepsNamesAndReadsBack()
    {
        var stub = ConsoleStub.Generate(Library());
        Assert.Contains("_Example@8", System.Text.Encoding.ASCII.GetString(stub));
        Assert.Equal(stub, ConsoleStub.Generate(stub)); // its own output reads back the same
        Assert.Throws<InvalidDataException>(() => ConsoleStub.Generate(new byte[100]));
    }
}

public sealed class ProjectTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("xekiln-test").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    Project Load(string body, string configuration = "Release", string? toolset = null)
    {
        string path = Path.Combine(_folder, "Game.vcxproj");
        File.WriteAllText(path, $"""
            <Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <Import Project="$(VCTargetsPath)\Microsoft.Cpp.Default.props" />
              <PropertyGroup Label="Configuration"><ConfigurationType>Application</ConfigurationType></PropertyGroup>
              <Import Project="$(VCTargetsPath)\Microsoft.Cpp.props" />
              {body}
              <Import Project="$(VCTargetsPath)\Microsoft.Cpp.targets" />
            </Project>
            """);
        var properties = new Dictionary<string, string> { ["Configuration"] = configuration };
        if (toolset != null) properties["PlatformToolset"] = toolset;
        return Project.Load(WinPath.FromHost(path), @"S:\sdk", properties);
    }

    [Fact]
    public void ChecksTheEffectiveToolsetAfterImportsAndOverrides()
    {
        File.WriteAllText(Path.Combine(_folder, "Tools.props"), """
            <Project><PropertyGroup><PlatformToolset>Xenon</PlatformToolset></PropertyGroup></Project>
            """);
        const string import = """<Import Project="Tools.props" />""";
        string error = Assert.Throws<UserError>(() => Load(import)).Message;
        Assert.Contains("Game.vcxproj", error);
        Assert.Contains("Xenon", error);
        Assert.Contains("2010-01", error);
        Assert.Equal("2010-01", Load(import, toolset: "2010-01")["PlatformToolset"]);
        Assert.Equal("2010-01", Load("")["PlatformToolset"]);
        Assert.Contains("clang", Assert.Throws<UserError>(() => Load("", toolset: "clang")).Message);
    }

    [Fact]
    public void RejectsXexConfigInExpandedLinkOptions()
    {
        var project = Load("""
            <PropertyGroup><ConfigFile>my game.xml</ConfigFile></PropertyGroup>
            <ItemDefinitionGroup>
              <Link><AdditionalOptions>%(AdditionalOptions) /XEXCONFIG:"$(ConfigFile)"</AdditionalOptions></Link>
            </ItemDefinitionGroup>
            """);
        string error = Assert.Throws<UserError>(() => Builder.CheckLinkOptions(project, [])).Message;
        Assert.Contains("Game.vcxproj", error);
        Assert.Contains("/XEXCONFIG", error);
        Assert.Contains("ImageXex.ConfigurationFile", error);
    }

    [Theory]
    [InlineData("/XEXCONFIG:missing.xml")]
    [InlineData("\"-xexconfig:my game.xml\"")]
    [InlineData("/NOLOGO /XexConfig:\"my game.xml\"")]
    public void RejectsXexConfigInExtraLinkArguments(string argument)
    {
        var project = Load("");
        Assert.Throws<UserError>(() => Builder.CheckLinkOptions(project, ["/DEBUG", argument]));
    }

    [Fact]
    public void AllowsImageXexConfigurationAndUnrelatedLinkArguments()
    {
        var project = Load("""
            <ItemDefinitionGroup><ImageXex><ConfigurationFile>my game.xml</ConfigurationFile></ImageXex></ItemDefinitionGroup>
            """);
        Builder.CheckLinkOptions(project, ["/PDBALTPATH:\"folder /XEXCONFIG:example.pdb\""]);
        Assert.Contains("/config:\"my game.xml\"", Switches.ForImager(project.Definition("ImageXex"), _ => { }));
    }

    [Fact]
    public void AppliesConfigurationsInheritanceAndItemSettings()
    {
        var project = Load("""
            <PropertyGroup><OutDir>$(ProjectDir)out\$(Configuration)</OutDir></PropertyGroup>
            <ItemDefinitionGroup Condition="'$(Configuration)|$(Platform)'=='Release|Xbox 360'">
              <ClCompile><PreprocessorDefinitions>NDEBUG;%(PreprocessorDefinitions)</PreprocessorDefinitions></ClCompile>
              <Link><AdditionalOptions>/ignore:4098 %(AdditionalOptions)</AdditionalOptions></Link>
            </ItemDefinitionGroup>
            <ItemDefinitionGroup Condition="'$(Configuration)'=='Debug'"><ClCompile><Optimization>Disabled</Optimization></ClCompile></ItemDefinitionGroup>
            <ItemGroup>
              <ClCompile Include="a.cpp"><ObjectFileName>$(IntDir)x-%(Filename).obj</ObjectFileName></ClCompile>
              <ClCompile Include="b.cpp" />
            </ItemGroup>
            """);
        Assert.Equal("NDEBUG;_XBOX;_MBCS;", project.Items[0].Settings.Get("PreprocessorDefinitions"));
        Assert.Equal("MaxSpeed", project.Items[1].Settings.Get("Optimization"));
        Assert.Equal(@"Release\x-a.obj", project.Items[0].Settings.Get("ObjectFileName"));
        Assert.Equal("/ignore:4098 /XEX:NO", project.Definition("Link").Get("AdditionalOptions"));
        Assert.EndsWith(@"out\Release\Game.xex", project["ImageXexOutput"]);
        Assert.Empty(project.Warnings);
    }

    [Fact]
    public void FillsInFileNamesInProjectWideSettings()
    {
        var project = Load("""
            <ItemDefinitionGroup><ClCompile><ObjectFileName>$(IntDir)%(RelativeDir)</ObjectFileName></ClCompile></ItemDefinitionGroup>
            <Choose>
              <When Condition="'$(Configuration)'=='Debug'"><ItemGroup><ClCompile Include="wrong.cpp" /></ItemGroup></When>
              <Otherwise><ItemGroup><ClCompile Include="src\a\main.cpp" /></ItemGroup></Otherwise>
            </Choose>
            <Target Name="Version" BeforeTargets="ClCompile"><Exec Command="echo hi" /></Target>
            """);
        Assert.Equal(@"Release\src\a\", Assert.Single(project.Items).Settings.Get("ObjectFileName"));
        var named = Load("<PropertyGroup><OutputFile>$(OutDir)$(TargetName)-v2$(TargetExt)</OutputFile></PropertyGroup>");
        Assert.Equal("Game-v2", named["TargetName"]);
        Assert.Equal(["ClCompile"], Assert.Single(project.Targets).Before);
    }

    [Fact]
    public void RefusesOrReportsWhatItCannotHonour()
    {
        Assert.Throws<UserError>(() => Load("<UsingTask TaskName=\"X\" />"));
        Assert.Throws<UserError>(() => Load("<PropertyGroup><A>$([System.DateTime]::Now)</A></PropertyGroup>"));
        Assert.Throws<UserError>(() => Load("<PropertyGroup><OutDir>$(SolutionDir)out</OutDir></PropertyGroup>"));
        Assert.Contains("NOPE_SDK", Assert.Single(Load("<PropertyGroup><A>$(NOPE_SDK)</A></PropertyGroup>").Warnings));
    }

    [Fact]
    public void LinksObjectsInVisualStudioOrder() => Assert.Equal([@"o\a.obj", @"o\c.obj", @"p\b.obj", @"o\x-1.obj", @"o\x-2.obj"],
        Builder.LinkOrder([(@"o\x-1.obj", @"o\x-1.obj"), (@"o\", @"o\a.obj"), (@"p\", @"p\b.obj"), (@"o\x-2.obj", @"o\x-2.obj"), (@"o\", @"o\c.obj")]));

    [Theory]
    [InlineData("/c /nologo /Gm- /Zi /Yustdafx.h", true)]
    [InlineData("/c /D N=a/Yc", true)]
    [InlineData("/c /Gm /Zi", false)]
    [InlineData("/c /analyze:only", false)]
    [InlineData("/c \"/Ycmy header.h\"", false)]
    [InlineData("/c -Ycstdafx.h", false)]
    public void KnowsWhichFilesCanCompileTogether(string arguments, bool expected) => Assert.Equal(expected, Builder.CanRunTogether(arguments));

    [Fact]
    public void ExplainsVisualStudio2008Solutions()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "Project(\"{8BC9CEB8}\") = \"Old\", \"Old.vcproj\", \"{A}\"\nEndProject\n");
            Assert.Contains("2008", Assert.Throws<UserError>(() => Solution.Load(WinPath.FromHost(path))).Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void LooksPastSolutionsItCannotUse()
    {
        string folder = Path.Combine(_folder, "app"), project = Path.Combine(folder, "App.vcxproj");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Tool.sln"), "Project(\"{FAE04EC0}\") = \"Tool\", \"Tool.csproj\", \"{T}\"\nEndProject\n");
        File.WriteAllText(Path.Combine(_folder, "Old.sln"), "Project(\"{8BC9CEB8}\") = \"Old\", \"Old.vcproj\", \"{A}\"\nEndProject\n");
        Assert.Null(XenonKiln.Program.FindSolution(project));
        File.WriteAllText(Path.Combine(_folder, "All.sln"), "Project(\"{8BC9CEB8}\") = \"App\", \"app\\App.vcxproj\", \"{B}\"\nEndProject\n");
        Assert.EndsWith("All.sln", XenonKiln.Program.FindSolution(project)!.Path);
    }

    [Fact]
    public void SolutionReadsProjectsMappingAndOrder()
    {
        string path = Path.Combine(_folder, "All.sln");
        File.WriteAllText(path, """
            Project("{8BC9CEB8}") = "App", "app\App.vcxproj", "{A}"
            	ProjectSection(ProjectDependencies) = postProject
            		{B} = {B}
            	EndProjectSection
            EndProject
            Project("{8BC9CEB8}") = "Lib", "Lib.vcxproj", "{B}"
            EndProject
            Global
            	GlobalSection(SolutionConfigurationPlatforms) = preSolution
            		Release|Xbox 360 = Release|Xbox 360
            	EndGlobalSection
            	GlobalSection(ProjectConfigurationPlatforms) = postSolution
            		{A}.Release|Xbox 360.ActiveCfg = Release_LTCG|Xbox 360
            		{A}.Release|Xbox 360.Build.0 = Release_LTCG|Xbox 360
            		{B}.Release|Xbox 360.ActiveCfg = Release|Xbox 360
            	EndGlobalSection
            EndGlobal
            """);
        var solution = Solution.Load(WinPath.FromHost(path));
        Assert.Equal(["{B}"], solution.Projects[0].Needs);
        Assert.EndsWith(@"app\App.vcxproj", solution.Projects[0].Path);
        Assert.Equal("Release_LTCG", solution.ConfigurationFor(solution.Projects[0], "Release"));
        Assert.Null(solution.ConfigurationFor(solution.Projects[1], "Release"));
        Assert.Equal("Release", solution.ConfigurationFor(solution.Projects[1], "Release", evenIfNotSelected: true));
    }
}

/// <summary>Decodes LZX data written by hand, so that it's tested on Linux too.</summary>
public class LzxTests
{
    /// <summary>LZX stores bits in little-endian 16-bit words, high bit first.</summary>
    sealed class Bits
    {
        readonly List<byte> _bytes = [];
        int _word, _count;

        public Bits Add(int value, int count)
        {
            while (count-- > 0)
            {
                _word = _word << 1 | value >> count & 1;
                if (++_count == 16) { _bytes.Add((byte)_word); _bytes.Add((byte)(_word >> 8)); (_word, _count) = (0, 0); }
            }
            return this;
        }

        public byte[] Done(params byte[] rest) { while (_count != 0) Add(0, 1); return [.. _bytes, .. rest]; }
    }

    const int MainSymbols = 256 + 30 * 8; // for a 32 KB window

    /// <summary>Starts a compressed block in which main symbols take 9 bits, match lengths 8 and aligned offsets 3.</summary>
    static Bits Block(int size, bool aligned = false)
    {
        var bits = new Bits().Add(0, 1).Add(aligned ? 2 : 1, 3).Add(size, 24);
        if (aligned) for (int i = 0; i < 8; i++) bits.Add(3, 3);
        void Lengths(int delta, int count)
        {
            for (int i = 0; i < 20; i++) bits.Add(i == delta ? 1 : 0, 4); // one symbol, so each length is a single 0 bit
            for (int i = 0; i < count; i++) bits.Add(0, 1);
        }
        Lengths(8, 256);
        Lengths(8, MainSymbols - 256);
        Lengths(9, 249);
        return bits;
    }

    static byte[] Decode(byte[] data, int size)
    {
        var output = new byte[Lzx.FrameSize];
        new Lzx(15).DecodeFrame(data, data.Length, output, size);
        return output[..size];
    }

    [Fact]
    public void DecodesLiteralsAndMatches()
    {
        var bits = Block(12);
        foreach (char c in "abc") bits.Add(c, 9);
        bits.Add(256 + (4 << 3) + 7, 9).Add(0, 8).Add(1, 1); // 9 bytes from 3 back: slot 4 is 4 - 2 plus one extra bit
        Assert.Equal("abcabcabcabc", System.Text.Encoding.ASCII.GetString(Decode(bits.Done(), 12)));
    }

    [Fact]
    public void RefusesFramesThatOverrunTheWindow()
    {
        static byte[] Raw(int size, bool first)
        {
            var bits = first ? new Bits().Add(0, 1) : new Bits();
            return bits.Add(3, 3).Add(size, 24).Done([1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, .. new byte[size]]);
        }
        var lzx = new Lzx(15);
        var output = new byte[Lzx.FrameSize];
        byte[] one = Raw(20000, true), two = Raw(20000, false);
        lzx.DecodeFrame(one, one.Length, output, 20000);
        Assert.Throws<InvalidDataException>(() => lzx.DecodeFrame(two, two.Length, output, 20000));
    }

    [Fact]
    public void ReportsDamagedDataWithoutCrashing()
    {
        var random = new Random(360);
        int refused = 0;
        for (int run = 0; run < 5000; run++)
        {
            var noise = new byte[random.Next(2, 600)];
            random.NextBytes(noise);
            byte[] data = noise;
            if (run % 3 != 0)
            {
                var bits = Block(random.Next(1, 40000), run % 3 == 2);
                for (int i = 0; i < 200; i++) bits.Add(random.Next(MainSymbols), 9);
                data = bits.Done(noise);
                if (run % 2 == 0) data[random.Next(data.Length)] ^= (byte)(1 << random.Next(8));
            }
            var lzx = new Lzx(15);
            var output = new byte[Lzx.FrameSize];
            try { for (int frame = 0; frame < 3; frame++) lzx.DecodeFrame(data, data.Length, output, random.Next(1, Lzx.FrameSize + 1)); }
            catch (InvalidDataException) { refused++; } // anything else fails the test
        }
        Assert.InRange(refused, 4000, 5000);
    }
}

public sealed class CabinetTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("xekiln-cab").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    /// <summary>Packs generated data with Windows' own makecab and checks that every byte comes back.</summary>
    [Theory]
    [InlineData(15)]
    [InlineData(21)]
    public void UnpacksLzx(int window)
    {
        if (!OperatingSystem.IsWindows()) return; // makecab only exists on Windows
        var random = new Random(360);
        var noise = new byte[200_001];
        random.NextBytes(noise); // incompressible, odd length: stored blocks
        var text = new byte[3_000_000];
        for (int i = 0; i < text.Length; i++) text[i] = i > 5000 && random.Next(50) != 0 ? text[i - 1 - i % 4099] : (byte)random.Next(32, 90);
        var code = new byte[400_000];
        for (int i = 0; i < code.Length; i++) code[i] = i % 7 == 0 ? (byte)0xE8 : (byte)(i % 7 > 2 ? 0 : i / 900); // x86 calls
        var files = new Dictionary<string, byte[]> { ["noise.bin"] = noise, ["text.txt"] = text, ["code.exe"] = code, ["tail.bin"] = noise[..777] };
        foreach (var (name, data) in files) File.WriteAllBytes(Path.Combine(_folder, name), data);
        File.WriteAllText(Path.Combine(_folder, "make.ddf"), $".Set CompressionType=LZX\r\n.Set CompressionMemory={window}\r\n.Set CabinetNameTemplate=t.cab\r\n.Set DiskDirectoryTemplate=.\r\n.Set MaxDiskSize=0\r\n{string.Join("\r\n", files.Keys)}\r\n");
        using (var make = Process.Start(new ProcessStartInfo("makecab", "/F make.ddf") { WorkingDirectory = _folder, RedirectStandardOutput = true })!)
        {
            make.StandardOutput.ReadToEnd();
            make.WaitForExit();
            Assert.Equal(0, make.ExitCode);
        }

        string cab = Path.Combine(_folder, "t.cab");
        var cabinet = new Cabinet(cab, 0);
        var found = new Dictionary<string, MemoryStream>();
        cabinet.Extract(e => found[e.Name] = new MemoryStream());
        Assert.Equal(files.Keys.Order(), found.Keys.Order());
        foreach (var (name, data) in files) Assert.Equal(SHA256.HashData(data), SHA256.HashData(found[name].ToArray()));

        var damaged = File.ReadAllBytes(cab);
        damaged[damaged.Length / 2] ^= 0x10;
        File.WriteAllBytes(cab, damaged);
        Assert.Throws<InvalidDataException>(() => new Cabinet(cab, 0).Extract(_ => new MemoryStream()));
    }
}

/// <summary>Skipping work is only safe if every kind of change is noticed.</summary>
public sealed class HistoryTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("xekiln-history").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    string File(string name, string text)
    {
        string path = Path.GetFullPath(Path.Combine(_folder, name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, text);
        return WinPath.FromHost(path);
    }
    string State => WinPath.FromHost(Path.Combine(_folder, "test.x360"));
    History Open(bool forget = false) => new(State, new FileContents(), forget);

    (string Source, string Header, string Output) Build()
    {
        var files = (File("a.cpp", "source"), File("a.h", "header"), File("a.obj", "object"));
        var history = Open();
        history.Add(files.Item3, "command", DateTime.UtcNow.AddSeconds(5), [files.Item1, files.Item2], [files.Item3]);
        history.Save();
        return files;
    }

    [Fact]
    public void SkipsOnlyWhenNothingChanged()
    {
        var (source, header, output) = Build();
        Assert.True(Open().IsCurrent(output, "command"));
        Assert.False(Open().IsCurrent(output, "other command"));
        Assert.False(Open().IsCurrent(source, "command"));
        Assert.False(Open(forget: true).IsCurrent(output, "command"));
        foreach (string file in new[] { source, header, output })
        {
            string host = WinPath.ToHost(file), old = System.IO.File.ReadAllText(host);
            var time = System.IO.File.GetLastWriteTimeUtc(host);
            System.IO.File.WriteAllText(host, old.ToUpperInvariant()); // same size and date
            System.IO.File.SetLastWriteTimeUtc(host, time);
            Assert.False(Open().IsCurrent(output, "command"));
            System.IO.File.Delete(host);
            Assert.False(Open().IsCurrent(output, "command"));
            System.IO.File.WriteAllText(host, old); // only the date is new
            Assert.True(Open().IsCurrent(output, "command"));
        }
    }

    [Fact]
    public void DoesNotTrustFilesEditedDuringTheStep()
    {
        string source = File("b.cpp", "source"), output = File("b.obj", "object");
        var history = Open();
        history.Add(output, "command", DateTime.UtcNow.AddSeconds(-5), [source], [output]); // written after the step began
        Assert.Null(history[output]);
        history.Add(output, "command", DateTime.UtcNow.AddSeconds(5), [source, WinPath.FromHost(Path.Combine(_folder, "gone.h"))], [output]);
        Assert.Null(history[output]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("something else\nend\n")]
    [InlineData("x360 build history 2\nmade\tcommand")]
    [InlineData("x360 build history 2\nnonsense\nend\n")]
    public void IgnoresDamagedHistory(string text)
    {
        var (_, _, output) = Build();
        System.IO.File.WriteAllText(WinPath.ToHost(State), text);
        Assert.False(Open().IsCurrent(output, "command"));
    }

    [Fact]
    public void IgnoresHistoryThatCouldLackHeaders()
    {
        var (_, _, output) = Build();
        string host = WinPath.ToHost(State), text = System.IO.File.ReadAllText(host);
        Assert.StartsWith("x360 build history 2\n", text);
        System.IO.File.WriteAllText(host, text.Replace("history 2", "history 1"));
        Assert.False(Open().IsCurrent(output, "command"));
    }

    [Fact]
    public void DiscardsOldPrecompiledHeaders()
    {
        string header = File("obj/App.pch", "old");
        Builder.DiscardPrecompiledHeader(header);
        Assert.False(WinPath.FileExists(header));
        Builder.DiscardPrecompiledHeader(header); // nothing there
        Builder.DiscardPrecompiledHeader(WinPath.FromHost(_folder + Path.DirectorySeparatorChar)); // no name set
        Assert.True(Directory.Exists(_folder));
    }

    [Fact]
    public void NoticesHeadersThatCouldTakeOver()
    {
        string used = File("second/sub/a.h", "used"), first = WinPath.FromHost(Path.Combine(_folder, "first")), second = WinPath.FromHost(Path.Combine(_folder, "second"));
        SortedSet<string> Rivals() => Open().RivalFinder([used], [first, second])([used]);
        Assert.Empty(Rivals());
        File("first/other.h", "unrelated");
        Assert.Empty(Rivals());
        string rival = File("first/sub/A.h", "new");
        Assert.Equal([rival], Rivals());
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("/FC /FIcommon.h /EHsc /Gm- /favor:x /Zc:auto", true)]
    [InlineData("/Ycstdafx.h", false)]
    [InlineData("/FC /Yustdafx.h", false)]
    [InlineData("/Fdother.pdb", false)]
    [InlineData("-Foother.obj", false)]
    [InlineData("/P", false)]
    [InlineData("/E", false)]
    [InlineData("@more.rsp", false)]
    [InlineData("\"/Foa b.obj\"", false)]
    [InlineData("/Gm", false)]
    [InlineData("/analyze", false)]
    public void KnowsWhichSwitchesHideFiles(string switches, bool expected) => Assert.Equal(expected, Builder.CanSkip(switches));

    [Fact]
    public void FindsFilesInCommands()
    {
        string a = File("main.obj", ""), b = File("my exports.def", ""), c = File("order.txt", ""), d = File("data.bin", ""), e = File("lib/x.lib", "");
        string folder = WinPath.FromHost(_folder);
        var found = Builder.FilesNamedIn("/OUT:none.exe main.obj /DEF:\"my exports.def\" /ORDER:@order.txt\r\n/section:name,data.bin,RW x.lib missing.lib", [folder, folder + "\\lib"]);
        Assert.Equal([a, b, c, d, e], found);
    }
}

public class ContainerTests
{
    [Fact]
    public void MakesALocalContainerUnlessTold()
    {
        Assert.Equal(["/install:Local"], new Container(["game.xlast"]).Switches);
        Assert.Equal(["/nologo", "/install:Local"], new Container(["/nologo", "/home/me/game.XLAST"]).Switches);
        Assert.Equal(["/build:DVD"], new Container(["game.xlast", "/build:DVD"]).Switches);
    }

    [Theory]
    [InlineData()]
    [InlineData("a.xlast", "b.xlast")]
    [InlineData("a.xlast", "/install:LIVE")]
    [InlineData("a.xlast", "/x", "console")]
    [InlineData("a.xlast", "/build /install:Live")]
    [InlineData("a.txt")]
    public void RefusesWhatItCannotDo(params string[] args) => Assert.Throws<UserError>(() => new Container(args));

    [Fact]
    public void TellsNewFilesFromRecentOnes()
    {
        string folder = Directory.CreateTempSubdirectory("xekiln-online").FullName;
        try
        {
            string left = Path.Combine(folder, "left"), again = Path.Combine(folder, "again"), made = Path.Combine(folder, "made");
            File.WriteAllText(left, "LIVE");
            File.WriteAllText(again, "LIVE");
            var before = Container.FilesIn(folder);
            Assert.Empty(Container.FilesIn(folder).Except(before)); // only just written, but not by this run
            File.SetLastWriteTimeUtc(again, DateTime.UtcNow.AddSeconds(5));
            File.WriteAllText(made, "LIVE");
            Assert.Equal([again, made], Container.FilesIn(folder).Except(before).Select(f => f.Path).Order());
            Assert.Empty(Container.FilesIn(Path.Combine(folder, "none")));
        }
        finally { Directory.Delete(folder, true); }
    }
}

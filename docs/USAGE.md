# Using xekiln

Start with the [Windows walkthrough](../README.md#build-your-first-project-on-windows) or
the [Fedora walkthrough](FEDORA.md). The examples below use `xekiln` as shorthand for
`./dist/win-x64/xekiln.exe` on Windows or `./dist/linux-x64/xekiln` on Fedora, from the checkout.
Use `xekiln help` for a quick command list.

- [Choose a project and configuration](#choose-a-project-and-configuration)
- [Project compatibility](#project-compatibility)
- [Rebuild or speed up a build](#rebuild-or-speed-up-a-build)
- [Set up or remove the SDK](#set-up-or-remove-the-sdk)
- [Add XeXTool](#add-xextool)
- [Build a container](#build-a-container)

## Choose a project and configuration

Give `build` a solution, project or directory. With no path, it searches the current directory.
It picks a single `.sln` first. If there's no solution, it looks for a single `.vcxproj`.
If there are several candidates of the same type, name the file you want.

```text
xekiln build "../MyGame/MyGame.sln"
xekiln build "../MyGame/Game.vcxproj" -c Debug
xekiln build "../MyGame/MyGame.sln" --project Game -c Release_LTCG
```

The default is `Release`. Use `-c` or `--config` with a configuration your project defines for Xbox 360.
A solution can map that name to a different configuration for each project.

Use `--project` only with a solution. Give the project name as it appears in the solution.
Repeat the option to select several projects. XenonKiln also builds required dependencies.

When you build a `.vcxproj` directly, XenonKiln looks for a solution containing it in the project folder
and up to two levels above. If it finds a unique match at the nearest level, it uses the solution for
properties such as `$(SolutionDir)` and for build order. If the match is ambiguous, pass the `.sln` explicitly.

### Override a setting or inspect a command

- Use `-p:Name=value` to supply a project property. For example, `-p:BuildNumber=42` sets `$(BuildNumber)`
  for a project that uses it. Quote the whole argument if the value contains spaces.
- Use `--link-arg /PDBALTPATH:build.pdb` to add a linker switch. Repeat `--link-arg` for other switches.
- Use `-v` or `--verbose` to see the commands. Redact private paths before sharing logs.

## Project compatibility

Check the following if your project builds in Visual Studio but fails here.

- **Platform and toolset:** Select an Xbox 360 configuration. If the project specifies `PlatformToolset`,
  it must be `2010-01`. Win32 projects are outside the supported scope.
- **Outputs:** Applications and DLLs normally produce a `.xex`, and static libraries produce a `.lib`.
  For a Makefile project, XenonKiln runs its build command and reports the declared output or `done`.
  An analysis-only build can report `code analysis finished`.
- **Custom steps:** XenonKiln supports build events and a subset of MSBuild. Custom targets can use
  `Exec`, `Message` and `MakeDir` with supported options. A target must run before or after a supported
  step or be a dependency of a target that runs. See [how projects are read](DESIGN.md#reading-projects).
- **Settings:** XenonKiln doesn't import your PC's environment variables as project properties.
  If a property is missing, use `-p:Name=value`. Check any `note:` messages for ignored settings.
  Wildcards in build items and profile-guided optimization are unsupported.
- **XEX configuration:** Set `ImageXex.ConfigurationFile` in the project. XenonKiln rejects the linker
  switch `/XEXCONFIG` because it runs the XEX tool separately.

For Visual Studio 2008 `.vcproj` files, convert the project to `.vcxproj` in Visual Studio 2010 first.
Check dependencies, per-file include paths, and any C files that the compiler now treats as C++.

XenonKiln skips deployment and leaves out the SDK's console tools. **Only build projects you trust.**
Project commands can still run their own tools and access the network or a console.

## Rebuild or speed up a build

XenonKiln reuses earlier results when the commands, inputs and outputs still match. A header change
can recompile several files. Some compiler options or paths prevent reuse. Project commands still
run on every build, even when the summary says `nothing changed`.

- **For a release**, use `xekiln build MyGame.sln --rebuild`. This bypasses build history without
  cleaning the output folder. It also refreshes compiler warnings and any embedded `__DATE__` and
  `__TIME__` values in files that would otherwise be skipped.
- **To limit parallel compilation**, use `-j 4` or `--jobs 4`. The default is half the available
  processor threads, rounded down to at least one. Explicit values range from 1 to 64.
- **For faster builds on Fedora**, try `--fast`. It changes the compiler's program database setting
  (`/Zi`) to debug information in object files (`/Z7`). It leaves extra compiler switches and linker
  settings alone. Use a normal build if your project needs the shared compiler PDB or you see
  [warning LNK4206](FEDORA.md#speed-up-builds).

## Set up or remove the SDK

Run `xekiln setup "../sdk-installer.exe"` with your own licensed installer. Setup prints the installer's
SHA-256 so you can compare it with a trusted copy. The tested version is `2.0.21256.3`. Setup prints
a note for other versions, which may fail or produce different output. Alternative SDKs are unsupported.

Run `xekiln info` after setup to see the CLI and SDK versions, location, size, installer hash and
whether you added XeXTool.

### Choose where to store the SDK

By default, the SDK lives in `sdk` beside the executable. To reuse an existing XenonKiln setup, set
`XEKILN_HOME` to the **parent** of `sdk`. Use the same setting for setup, builds and removal.
On Fedora, this directory also holds the private `wine` folder.

For example, if the SDK is at `C:\Tools\XenonKiln\sdk`, set this in PowerShell:

```powershell
$env:XEKILN_HOME = 'C:\Tools\XenonKiln'
```

On Fedora, if the SDK is at `~/tools/xekiln/sdk`, set this in your shell:

```bash
export XEKILN_HOME="$HOME/tools/xekiln"
```

Version 0.2.0 also reads `X360_HOME` if `XEKILN_HOME` is unset.

### Remove a setup

**`xekiln remove` deletes the entire SDK folder, including XeXTool and any files you added.**
On Fedora it also deletes XenonKiln's private Wine setup. Check the location with `info` first.
The command asks for confirmation. Use `--yes` to skip the prompt.

## Add XeXTool

XeXTool is optional. XenonKiln runs it only when a project asks for it. After SDK setup, add your own
Windows executable:

```text
xekiln setup --xextool "../xextool.exe"
```

You can also pass `--xextool` with the installer during the initial setup. For a download, use an HTTPS
URL without credentials and the 64-digit SHA-256 hash published for that exact file by a source you trust:

```text
xekiln setup --download-xextool <https-url> --sha256 <hash>
```

For a ZIP, use the hash of the whole archive. It must contain exactly one `xextool.exe`. The download
and extracted executable are each limited to 16 MiB. A failed download or verification leaves the
existing copy in place.

For a command that names an existing file explicitly, XenonKiln keeps that path. If the file is missing
and XenonKiln can resolve the path, it substitutes your installed copy. For a bare `xextool` command,
the SDK tools directory comes before the inherited Windows search path.

## Build a container

Run `xekiln blast game.xlast` to build a container in the `Online` folder beside the `.xlast` file.
The default `/install:Local` mode tries to copy the container to a console after creating it.
XenonKiln blocks that connection, so you may see a copy error even when a container was created.

Check the `->` line for the output path and type. XenonKiln checks for a new or changed file and
returns the SDK tool's exit code when it finds one. For a submission cabinet, use
`xekiln blast game.xlast /build`. XenonKiln rejects `/install:Live` and `/x`.

For other build failures, see [common errors](../README.md#if-a-build-fails).

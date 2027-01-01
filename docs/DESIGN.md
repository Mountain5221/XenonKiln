# How XenonKiln works

## Scope

The goal is to build Xbox 360 projects with the same code and data as Visual Studio 2010 with SDK 21256.3.

- **Matching output:** link timestamps, checksums, debug IDs and encryption keys can vary between builds.
  See the [build and test results](STATUS.md) for the comparisons and their limits.
- **Isolation:** keep the SDK and private build files under `XEKILN_HOME` or beside the executable by default.
  Projects control their output paths. [Project commands](#isolation) run with the user's permissions.
- **Small footprint:** extract only the SDK folders needed for builds.
- **Supported systems:** Windows 11 x64 and Fedora x64.
- **Optional XeXTool:** the user supplies a file or selects an HTTPS download and its SHA-256. Builds work without it unless a project calls it.

Out of scope: console access, debugging, an editor, other SDKs, Visual Studio 2008 projects and signing.

## Extracting the SDK

Source files [SdkInstaller](../src/xekiln/SdkInstaller.cs), [Cabinet](../src/xekiln/Cabinet.cs),
[Lzx](../src/xekiln/Lzx.cs) and [Unfinished](../src/xekiln/Unfinished.cs).

The 21256.3 installer is a small program followed by 15 cabinet files. One holds `manifest.csv`, which lists everything setup
would do: files, copies, registry changes, drivers, shortcuts and commands. `xekiln` follows only the `file` and `copy`
rows whose target is in a selected SDK folder, excluding console tools. The `copy` rows matter because many
headers and libraries are stored once and placed twice. English and Japanese files can share a path, and
the first (English) one is used.

Unpacking goes to a temporary folder that is renamed when complete, so a failed setup never leaves an SDK that looks
finished. If setup is stopped or killed the folder stays, and the next `setup` or `remove` deletes it. A lock file beside it
shows that `xekiln` made it and whether a setup is still using it. Folders without one are left alone.

## Reading projects

Source files [Project](../src/xekiln/Project.cs), [Condition](../src/xekiln/Condition.cs),
[Solution](../src/xekiln/Solution.cs) and [Switches](../src/xekiln/Switches.cs).

XenonKiln reads a subset of MSBuild for Xbox 360 `.vcxproj` files. It evaluates properties first, then item
definitions, then items. It supplies defaults for standard Visual Studio imports. It doesn't automatically
load per-user property sheets or use environment variables as fallback project properties.

The switch tables translate settings into tool arguments. An unsupported value for a known setting can
stop the build. An unknown setting can produce a note. Some settings, including PC-only linker options,
are deliberately ignored. Undefined properties expand to an empty string. Conditions suppress the usual
missing-property note.

The [builder](../src/xekiln/Builder.cs) runs custom targets attached to supported steps through
`BeforeTargets` or `AfterTargets`, and follows their `DependsOnTargets` references to other custom targets.
It rejects replacements for standard steps and unsupported hooks. A target attached only to deployment
is skipped with a note. See [project compatibility](USAGE.md#project-compatibility) for task limits.

## Parallel compilation

Source file [Builder](../src/xekiln/Builder.cs).

XenonKiln normally runs one compiler per file, several at a time. This lets projects name each output
file individually, which prevents Visual Studio's `/MP` from doing the same work in parallel.
Files that create a precompiled header go first. Code analysis and extra options such as `/Gm` or
`/Yc` can require sequential launches. The shared debug helper can record entries in a different order
in the `.pdb` on each build.

## How fast builds handle debug information

Source files [Switches](../src/xekiln/Switches.cs) and [Builder](../src/xekiln/Builder.cs).

With `--fast`, the compiler's `/Zi` setting becomes `/Z7`. Debug information goes into each object file
instead of a shared compiler database such as `vc100.pdb`. This reduces [Wine traffic](FEDORA.md#speed-up-builds).
The linker still follows the project's debug settings. Extra options such as an explicit `/Zi` pass through
unchanged. Switching modes recompiles files whose compiler arguments changed.

## When a build can reuse an output

Source files [History](../src/xekiln/History.cs) and [Builder](../src/xekiln/Builder.cs).

Each project keeps `<name>.x360` in its intermediate folder. For steps eligible for reuse, it stores
a command digest and fingerprints of inputs and outputs. A step runs again if these change.

- **Content checks.** Going back to an older file or switching branches can't hide a change.
- **Results count too.** An object, EXE or XEX that was deleted, cut short or changed by something else is made again.
  `.pdb` files only have to exist, because the debug-information helper keeps changing them.
- **What a step read** comes from the tools: `/showIncludes` for headers, `/VERBOSE:LIB` for libraries. `xekiln` hides that
  extra output. It also notices a new header or library with the same name that might now be found first.
- **When unsure, it runs.** Nothing is recorded if a file may have changed while it was being read. Everything is compiled if
  extra options could redirect files. `imagexex` always runs if there's a configuration file, which can name others.
- **Path encoding.** If the tools substitute similar letters in messages, a header or library could appear
  to come from a different folder. XenonKiln disables reuse for affected steps. On Windows it checks the
  system, OEM and console code pages. On Fedora it checks Windows-1252.
- **Project commands always run.** `xekiln` can't tell what they depend on. Later steps can still reuse
  their outputs if the commands produce the same contents.
- **Precompiled headers start fresh.** The old `.pch` is deleted before a new one is made. The compiler reuses one that
  still fits without listing its headers, which would hide later edits to them, and it stops at one that was cut short.
- **Linker layout.** XenonKiln deletes the linker's `.ilk` file before linking because continuing from it
  changes the layout. It disables the compiler's minimal rebuild setting (`/Gm`) because that check misses new headers.

## Isolation

Source files [Toolbox](../src/xekiln/Toolbox.cs) and [ConsoleStub](../src/xekiln/ConsoleStub.cs).

The compiler and linker see only the SDK and Windows in `PATH`. On Windows, project commands also get the
host's `PATH` except directories containing `xbdm.dll`, `xbcp.exe` or `xbreboot.exe`. Commands that name
the SDK's usual install folder are pointed at this SDK. All get a private temporary folder under
`XEKILN_HOME/xekiln-tmp` that is deleted afterwards. A later build clears marked folders left by a killed
build once they're more than a day old.

The compiler starts a background helper (`mspdbsrvX.exe`) for debug information. It gets a private name
per build and stops at the end. On Windows a job object ties child processes to `xekiln` so they end if it is killed.

Some sample projects try to install themselves on the PC's default console. To prevent that,
setup leaves out the console tools and replaces the SDK's console library, `xbdm.dll`. Some
ordinary tools (`xbcompress`, `blast`) need that library just to start, so `ConsoleStub` generates a stand-in with the
same function names, where every function returns "cannot connect".

This isn't a sandbox. A project's own commands run with the user's permissions and network access, so one that brings its own
tools, names another copy by its full path or uses an ordinary network program could still reach a console.

## Installing and locating XeXTool

Source files [Toolbox](../src/xekiln/Toolbox.cs) and [XexToolDownload](../src/xekiln/XexToolDownload.cs).

After SDK setup, `setup --download-xextool` verifies the supplied SHA-256 against the complete response before
reading an archive. It writes only the executable to a temporary file beside the destination, checks the
`MZ` signature and replaces the previous file in one rename. The URL and hash are required on each download.

`setup --xextool` copies the user's file to `sdk/bin/win32`, so project commands find it by name. Many projects expect it
in their own folder instead. If it isn't there, that path in the command is swapped for the user's copy. Nothing is
written into the project, and paths `xekiln` can't work out are left alone.

## Checking container output

Source file [Container](../src/xekiln/Container.cs).

The SDK's `blast` loads its components from the SDK folder without registry entries.
`xekiln blast` uses `/install:Local` unless told otherwise. That mode makes the
container, then tries to copy it to a console, which the stand-in `xbdm.dll` prevents. `/build` makes a cabinet for
submitting to Xbox Live instead. Plain `/install` needs a console, so it fails.

`blast` can report success after failing. Except for `/clean`, XenonKiln checks for a recognized output
in `Online` with a new path, modification time or size. It rejects `/install:Live` and `/x`.

## Running Windows tools on Fedora

Source files [Wine](../src/xekiln/Wine.cs) and [WinPath](../src/xekiln/WinPath.cs).

Projects and tools speak Windows paths. `WinPath` converts them at the file-access boundary (Wine shows `/` as `Z:\`) and
finds the spelling that's on the disk, because projects often use different upper and lower case.

- **Private Wine setup:** the first build creates one in `XEKILN_HOME/wine` (1.7 GB), with its own home folder. `~/.wine` is
  never used. Setup disables menu entries and .NET and sets the graphics driver to `null` in Wine's private
  registry. `xekiln remove` deletes the private setup. XenonKiln leaves a nonempty, unmarked `wine` folder alone.
  Wine can report success with only its 64-bit components present. Before marking the setup ready,
  `xekiln` checks for both versions of `cmd.exe` and `kernel32.dll`.
- **Nothing left running:** a small shell process waits for `xekiln` to end, even if it's killed, then stops that Wine setup
  and removes the folder Wine leaves in `/tmp`. It takes the place of the Windows job object.
- **Several builds at once:** builds share a lock (`wine.lock`), and the last one out stops Wine. If a build is killed
  while another is running, its tools can keep running until that one ends.
- **Exit codes and `TEMP`:** Linux cuts exit codes to 8 bits and Wine ignores `TEMP` from outside, so each tool starts from a
  short script inside Wine that sets one and reports the other.
- **Other alphabets in project commands:** Wine's `cmd` reads scripts in an old character set, so those characters are
  passed in variables. Setup checks whether `cmd` writes redirected output in code page 437 or Windows-1252.
  `xekiln` reads project command output accordingly and SDK messages in Windows-1252.

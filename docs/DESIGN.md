# How it works

## Scope

The goal is to build Xbox 360 projects with the same code and data as Visual Studio 2010 with SDK 21256.3.

- **Same output:** code and data match an official build of the same source. Link time, checksum, debug ID and
  encryption key change on every build, in Visual Studio too.
- **Portable and isolated:** nothing on the PC is changed, and deleting the folder removes everything.
- **Smallest footprint:** keep only the SDK files that builds need.
- **Windows 11 and Linux,** with Fedora as the Linux target.
- **Optional `xextool`:** the user supplies a file or selects an HTTPS download and its SHA-256. Builds work without it unless a project calls it.

Out of scope: console access, debugging, an editor, other SDKs, Visual Studio 2008 projects and signing.

## Unpacking (`SdkInstaller`, `Cabinet`, `Lzx`)

The SDK installer is a small program followed by 15 cabinet files. One holds `manifest.csv`, which lists everything setup
would do: files, copies, registry changes, drivers, shortcuts and commands. `xekiln` follows only the `file` and `copy`
rows whose target is inside the SDK folder. The `copy` rows matter: many headers and libraries are stored once and
placed twice. English and Japanese files can share a path, and the first (English) one is used.

Unpacking goes to a temporary folder that is renamed when complete, so a failed setup never leaves an SDK that looks
finished. If setup is stopped or killed the folder stays, and the next `setup` or `remove` deletes it. A lock file beside it
shows that `xekiln` made it and whether a setup is still using it. Folders without one are left alone.

## Reading projects (`Project`, `Condition`, `Solution`, `Switches`)

This is a small reader for Xbox 360 `.vcxproj` files, not MSBuild. It evaluates in MSBuild's order (properties, item
definitions, items) and has its own defaults where projects import Visual Studio's files. Settings become switches
through the tables in `Switches`. Anything it can't honour is an error or a printed note, never silence.

Per-user Visual Studio property sheets and this PC's environment variables are deliberately not read.

## Compiling at once (`Builder`)

`xekiln` runs one compiler per file, several at a time (`-j`, by default half of the PC's processor threads). Visual Studio's
own `/MP` can't do this for projects that name each output file. Files that create a precompiled header go
first. If a project uses code analysis, or `/Gm` or `/Yc` in its extra options, its files are compiled one launch at a time, because they can depend on each other. The compilers share one debug-information helper, so the order of
records in the `.pdb` can vary between builds. The program itself doesn't.

## Fast builds (`--fast`)

Off by default, because it isn't what the project asks for. `/Zi` becomes `/Z7`: debug information goes into each object
instead of a `vc100.pdb` shared through the helper. On Linux the helper is the bottleneck, as FEDORA.md explains. The
program's code and data are the same, and the linker still makes the final `.pdb`. A project that uses `vc100.pdb` itself,
or passes `/Zi` in its extra options, needs a normal build or gains nothing. Switching between the two compiles everything
again.

## Skipping what hasn't changed (`History`)

Each project keeps `<name>.x360` in its intermediate folder. For every object, library, EXE and XEX it holds the command and
a hash of each file that went in and came out. A step is skipped only when all of them are the same.

- **Contents, not dates.** Going back to an older file or switching branches can't hide a change.
- **Results count too.** An object, EXE or XEX that was deleted, cut short or changed by something else is made again.
  `.pdb` files only have to exist, because the debug-information helper keeps changing them.
- **What a step read** comes from the tools: `/showIncludes` for headers, `/VERBOSE:LIB` for libraries. `xekiln` hides that
  extra output. It also notices a new header or library with the same name that might now be found first.
- **When unsure, it runs.** Nothing is recorded if a file may have changed while it was being read. Everything is compiled if
  extra options could redirect files. `imagexex` always runs if there's a configuration file, which can name others.
- **Letters the tools can't write.** Their messages use an old character set (on Windows, the console's), and letters it
  lacks are swapped for similar ones, which could name another folder's header. So nothing is skipped when the project's
  path has such letters, for example `Ł`, or `ø` on a US English PC.
- **Project commands always run.** `xekiln` can't tell what they depend on. If they produce the same contents, nothing after
  them is repeated.
- **Precompiled headers start fresh.** The old `.pch` is deleted before a new one is made. The compiler reuses one that
  still fits without listing its headers, which would hide later edits to them, and it stops at one that was cut short.
- **Same result as a full build.** The linker's `.ilk` file is deleted first, because continuing from it changes the layout.
  Minimal rebuild (`/Gm`) is turned off, because the compiler's own check misses new headers. It doesn't affect the program.

## Isolation (`Toolbox`)

The compiler and linker see only the SDK and Windows in `PATH`. A project's own commands also get this PC's `PATH`,
except folders that hold console tools. Commands that name the SDK's usual install folder are pointed at this SDK. All
of them get a private temporary folder in `XEKILN_HOME/xekiln-tmp` that is deleted afterwards. Folders left by a killed
build are deleted a day later, but only if they hold `xekiln`'s marker. The
compiler starts a background helper (`mspdbsrvX.exe`) for debug information; it gets a private name per build and is
stopped at the end. All processes belong to a Windows job object, so they also end if `xekiln` is killed.

Project scripts can run any SDK tool, and some samples install themselves on the PC's default console. To stop such accidents,
setup leaves out the console tools and replaces `xbdm.dll`, the library every tool needs to reach a console. Some
ordinary tools (`xbcompress`, `blast`) need that library just to start, so `ConsoleStub` generates a stand-in with the
same function names, where every function returns "cannot connect".

This isn't a sandbox. A project's own commands run with the user's permissions and network access, so one that brings its own
tools, names another copy by its full path or uses an ordinary network program could still reach a console.

## xextool (`Toolbox`, `XexToolDownload`)

After SDK setup, `setup --download-xextool` verifies the supplied SHA-256 against the complete response before
reading an archive. It writes only the executable to a temporary file beside the destination, checks its Windows
header and replaces the previous file in one rename. The URL and hash are required on each download.

`setup --xextool` copies the user's file to `sdk/bin/win32`, so project commands find it by name. Many projects expect it
in their own folder instead. If it isn't there, that path in the command is swapped for the user's copy. Nothing is
written into the project, and paths `xekiln` can't work out are left alone.

## Containers (`Container`)

The SDK's `blast` loads its components from the SDK folder without registry entries.
`xekiln blast` uses `/install:Local` unless told otherwise. That mode makes the
container, then tries to copy it to a console, which the stand-in `xbdm.dll` prevents. `/build` makes a cabinet for
submitting to Xbox Live instead. Plain `/install` needs a console, so it fails.

`blast` can report success after failing, so `xekiln` looks for a new or changed container in the `Online` folder. `/install:Live`, which
uploads, and `/x`, which picks a console, are refused.

## Linux (`Wine`, `WinPath`)

Projects and tools speak Windows paths. `WinPath` converts them at the file-access boundary (Wine shows `/` as `Z:\`) and
finds the spelling that's on the disk, because projects often use different upper and lower case.

- **Private Wine setup:** the first build creates one in `XEKILN_HOME/wine` (1.7 GB), with its own home folder. `~/.wine` is
  never used, and menu entries, .NET and windows are turned off. `xekiln remove` deletes it. A `wine` folder without
  `xekiln`'s marker is never used or deleted. Wine can report a successful setup with only its 64-bit components
  present. Before marking the setup ready, `xekiln` checks for both versions of `cmd.exe` and `kernel32.dll`.
- **Nothing left running:** a small shell process waits for `xekiln` to end, even if it's killed, then stops that Wine setup
  and removes the folder Wine leaves in `/tmp`. It takes the place of the Windows job object.
- **Several builds at once:** builds share a lock (`wine.lock`), and the last one out stops Wine. If a build is killed
  while another is running, its tools can keep running until that one ends.
- **Exit codes and `TEMP`:** Linux cuts exit codes to 8 bits and Wine ignores `TEMP` from outside, so each tool starts from a
  short script inside Wine that sets one and reports the other.
- **Other alphabets in project commands:** Wine's `cmd` reads scripts in an old character set, so those characters are
  passed in variables. Setup checks whether `cmd` writes redirected output in code page 437 or Windows-1252.
  `xekiln` reads project command output accordingly and SDK messages in Windows-1252.
  The SDK tools swap letters their character set lacks for similar ones, which could name another folder's header, so
  nothing is skipped when a path has such letters.

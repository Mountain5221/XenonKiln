# Build and test status

XenonKiln 0.2.0 targets Visual Studio 2010 Xbox 360 projects with SDK 21256.3. The checks below cover setup,
compilation, linking and output comparisons.

## Version 0.2.0

- **Unit tests:** GitHub Actions builds the executable and runs the tests on Windows and Ubuntu for every pull request
  and push to `main`. The tests use generated inputs, not an Xbox 360 SDK or Wine. A few apply to only one system. On the
  other they return early but still count as passed.
- **Wine smoke test:** the Ubuntu job also runs a generated Makefile project with the published CLI. It checks a
  32-bit command, accented output, private temporary files, prefix reuse, the full exit code and Wine shutdown.
  It needs no Xbox SDK.
- **Windows 11:** a clean checkout built with the .NET 10 SDK and passed the unit tests.
- **Linux:** real builds pass on Fedora 45 with Wine and the SDK. See [Linux validation](#linux-validation).

## Linux validation

### Fedora 45 follow-up

On Fedora 45 x64 with Wine 11.23 Staging and SDK 21256.3, the small solution built in Release, Debug, Profile
and Release_LTCG, both normally and with `--fast`. Four builds ran concurrently in separate project folders
sharing one Wine setup. All 16 linker images matched the corresponding earlier Linux builds outside build
stamps, with `/PDBALTPATH:build.pdb` on both sides. An unchanged library was skipped, a precompiled header edit
changed the application, and a truncated precompiled header was rebuilt.

The saved Linux and Windows runs used identical copies of the small solution and the same debug-file path.
All 16 linker images matched across systems outside build stamps. The XEX settings checked for the application
and DLL also matched in all four configurations, normally and with `--fast`. The comparison excluded packed
data hashes, checksums and timestamps.

In a restricted environment, Wine reported success with an empty 32-bit system directory. `xekiln` now stops
before marking that setup ready. A retry on the host completed setup and ran a project command. The command's
output showed that Wine 11.23 on Fedora uses code page 437. The Ubuntu CI runner with Wine 10.0 wrote
the same text in Windows-1252. Setup now checks the encoding of redirected `cmd` output before the first build.

### LIVE container comparison

On Fedora 45 with Wine 11.23 Staging and SDK 21256.3, `xekiln blast` built a LIVE container from a copy
of the Windows project. The copy used relative paths for the two icons and the Windows build's saved
`nxebg.jpg` because the original image was missing.

The Linux and Windows containers matched byte for byte. Both were 380,928 bytes with SHA-256
`35fa1ea7a34ec095c6772660ad087eb14076dfa73e12101b90782f6e506528e9`. The output filenames differed.
The intermediate `content.xbx` files differed only in the tool version and the two icon paths.

### Warnings in the small solution

Windows and Linux reported the same warnings. The following checks used disposable copies of the Release
project on Fedora. The DLL was not run.

- **IM1034 and IM1040:** the DLL's XEX configuration requests a system module with `<sysdll/>` but supplies
  no export container. Using an ordinary DLL configuration with a title ID in place of the system module
  setting and its fixed base address cleared both warnings. This changes the XEX configuration.
- **LNK4070:** the module definition names `Plug.dll` while the linker writes `Plug.exe`. Naming `Plug.exe`
  in the definition cleared the warning and changed the embedded export name.
- **LNK4206:** in Release, Debug and Profile with `--fast`, the linker omitted the library's unreferenced
  `pch.obj` and lost debug information for two objects that used the precompiled header. Explicitly linking
  `pch.obj` cleared the warning but changed the linker image. A normal build avoided the warning.

### December 2026

Tested on 27 December 2026 with Fedora 45 x64 (kernel 7.3.10), Wine 11.23 Staging, .NET SDK 10.0.204, PowerShell 7.6.9 and
SDK 21256.3, on btrfs. The tests started from revision d5bcfc0 and found the bugs below. The results are for 0.2.0 with them fixed.

| Check | Result |
| --- | --- |
| Setup | Unpacked 965 files. A second setup, missing or damaged installers and a missing `wine` or `flock` gave clear errors. |
| Small solution | A library with a precompiled header, an application and a DLL with XEX settings, and build events built in Release, Debug, Profile and Release_LTCG. |
| Build modes | `-j 1`, `-j 3`, `-j 8` and `--fast` produced matching code and data in all four configurations. |
| Larger solution | An application and a DLL with 137 source files matched across `-j 1`, `-j 8` and `--fast`, apart from an embedded `__TIME__`. |
| Windows comparison | The same larger solution, built on Windows and on Linux from the same revision with SDK 21256.3, had matching code and data in both programs, with and without `--fast` on Linux. Only build stamps and the embedded `__TIME__` differed. For the normal builds, the XEX load address, image size, flags, regions and media types also matched. |
| SDK sample framework | The 49-file library built with `--fast` in all six of its configurations, including CodeAnalysis and Profile_FastCap. |
| Incremental builds | Edited sources, headers, precompiled headers and settings, older timestamps, same-named headers and libraries, and an edit during a compile all matched `--rebuild`. |
| Damaged files | Deleted, cut-short and overwritten objects, libraries, precompiled headers, linker outputs, XEX files and history files were made again correctly. |
| Paths | Spaces, `&`, parentheses, `é`, wrong upper and lower case, `Ł`, `Š`, `я` and Japanese all built. Paths with letters outside the Western set were compiled in full every time, as designed. |
| Failures | Compile, link and event errors kept their full exit codes, didn't stop unrelated projects, and the next build recovered. |
| Interrupted builds | After Ctrl+C, SIGTERM and SIGKILL, during a compile or an event, no process or held lock remained and the next build was correct. Killed builds leave a small session folder, which is cleared after a day. |
| Setup and removal | A setup stopped with Ctrl+C, SIGTERM or SIGKILL never left an SDK that looked finished, and the next one worked. `remove` was refused during a build, then deleted the SDK and Wine setup but kept other files. |
| Two homes | Two builds in one new home and one in another ran at once, including the first Wine setups. Removing one home didn't affect the other. |
| XeXTool download | Over local HTTPS, the right hash installed an EXE or a ZIP. A wrong hash, missing file, untrusted certificate or wrong contents was refused and kept the old copy. |
| Containers | `blast` made a LIVE container with an application and a second file, and `/build` made a cabinet. All of the application's data was in the container. |
| Isolation | `~/.wine` wasn't created and no menu entries were added. Two builds sharing one home didn't disturb each other. |

Times for the larger solution on a PC with 16 processor threads:

| Build | Normal | `--fast` |
| --- | --- | --- |
| Full, `-j 8` | 106 s | 44 s |
| Full, `-j 1` | 416 s | 186 s |
| One file edited, `-j 8` | 10 s | 10 s |
| Nothing changed, `-j 8` | 5 s | not timed |

Bugs found and fixed:

- A setup that was stopped left its partly unpacked folder behind for good. The next `setup` or `remove` now deletes it. Folders
  left by earlier versions, named `sdk.partial-` and eight characters with no `.lock` file beside them, have to be deleted by hand.
- `blast` failing within about two seconds of an earlier success was reported as a success, with the earlier container.
- After a rebuild that left the old `.pch` in place, later edits to headers inside it could be missed. A `.pch` that was
  cut short also stopped every build until it was deleted.
- A header included with a dot after its name, as in one SDK sample, was compiled again every time on Linux.

Not tested yet:

- Containers on a console and comparison of `blast /build` cabinets with Windows.
- A full SDK build on another Linux distribution or Wine version.

## Earlier build comparisons

The following results are from the 0.1.0 development series in December 2026. They describe the projects and
configurations tested at the time.

| Check | Result |
| --- | --- |
| SDK extraction on Windows | All 917 files shared with an installed SDK matched byte for byte. |
| SDK samples in Release | 244 of 246 projects built. One required a missing audio file and one depended on a Windows desktop program. |
| Nine SDK samples in Release, Debug, Profile and Release_LTCG | All 36 comparisons matched the reference code, data and XEX settings after accounting for build stamps, encryption keys and paths embedded in Debug builds. |
| Incremental builds | Changing headers, source files or settings, restoring old timestamps and rebuilding after interrupted compiles produced the same code and data as full builds. |
| Parallel builds | Single and parallel compiler runs produced matching code and data. |
| Fedora 45 with Wine 11.23 | A solution with a library, precompiled headers and build events built in Release, Debug and LTCG. Normal and fast builds produced matching code and data. |

For the sample comparisons, the test copies used a shared solution, a fixed debug-file path and no deployment
or packaging steps. The comparison also corrected a duplicated output folder in one sample on both sides.

## Comparing builds

The linker records a timestamp, checksum and debug identifier. A build can also embed the source folder,
SDK folder and debug-file path. Match those paths and any uses of `__DATE__` and `__TIME__` before comparing
the linker outputs. See the [Fedora comparison procedure](FEDORA.md#compare-with-windows).

## Older project formats

Visual Studio 2008 `.vcproj` files need conversion to `.vcxproj` in Visual Studio 2010. Check the converted
project for missing dependencies, per-file include paths and C files that the compiler now treats as C++.

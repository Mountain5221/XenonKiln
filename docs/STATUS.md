# Build and test results

XenonKiln 0.2.0 supports Windows 11 x64 and Fedora x64 for Visual Studio 2010 Xbox 360 projects.
The SDK builds used version 21256.3. The final tested source is revision `ce59322`.

## What was tested

| Environment | Checks and results |
| --- | --- |
| Windows 11 | A clean checkout built with the .NET 10 SDK and passed the unit tests. Windows builds supplied the reference outputs for the Fedora comparisons. |
| Fedora 45 with Wine 11.23 Staging | The small solution's linker images matched Windows outside build stamps in four configurations, with and without `--fast`. The larger solution matched in Release apart from build stamps and an embedded time. One LIVE container matched byte for byte. |
| Windows and Ubuntu in GitHub Actions | Both jobs build the CLI and run generated tests. Ubuntu also runs a generated Makefile project through Wine. These checks require no Xbox SDK. |
| Earlier Windows builds | In the 0.1.0 development series, 244 of 246 SDK sample projects built in Release. Nine samples matched the reference in four configurations each, with the exceptions described below. |

See the [Fedora results](#linux-validation), [earlier comparisons](#earlier-build-comparisons) and
[comparison procedure](COMPARING.md). Full SDK builds on other Linux distributions and Wine versions,
console testing and Windows comparisons of `blast /build` cabinets remain untested.

### Automated checks

GitHub Actions runs on pull requests and pushes to `main`. Some unit tests return early on the other
operating system and still count as passed. The Ubuntu Wine check covers a 32-bit command, accented output,
private temporary files, reuse of the Wine setup, the full exit code and Wine shutdown.

## Linux validation

### Fedora 45 follow-up comparisons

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

### December 2026 build checks

Testing began on 27 December 2026 at revision `d5bcfc0`. The table reports results after the fixes below.
The system ran Fedora 45 x64 (kernel 7.3.10), Wine 11.23 Staging, .NET SDK 10.0.204, PowerShell 7.6.9 and
SDK 21256.3 on btrfs.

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
| Paths | Spaces, `&`, parentheses, `é`, wrong upper and lower case, `Ł`, `Š`, `я` and Japanese all built. Paths with characters outside Windows-1252 were compiled in full every time. |
| Failures | Compile, link and event errors kept their full exit codes, didn't stop unrelated projects, and the next build recovered. |
| Interrupted builds | After Ctrl+C, SIGTERM and SIGKILL, during a compile or an event, no process or held lock remained and the next build was correct. A later build clears marked session folders more than a day old. |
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
the linker outputs. See [how to compare builds](COMPARING.md) for the commands and the limits of the script.

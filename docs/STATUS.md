# Build and test status

XenonKiln 0.2.0 targets Visual Studio 2010 Xbox 360 projects with SDK 21256.3. The checks below cover setup,
compilation, linking and output comparisons.

## Version 0.2.0

- **Unit tests:** GitHub Actions builds the executable and runs the tests on Windows and Ubuntu for every pull request
  and push to `main`. The tests use generated inputs, not an Xbox 360 SDK or Wine. A few apply to only one system. On the
  other they return early but still count as passed.
- **Windows 11:** a clean checkout built with the .NET 10 SDK and passed the unit tests.
- **Linux:** real builds pass on Fedora 45 with Wine and the SDK. See [Linux validation](#linux-validation).

## Linux validation

Tested on 27 December 2026 with Fedora 45 x64 (kernel 7.3.10), Wine 11.23 Staging, .NET SDK 10.0.204, PowerShell 7.6.9 and
SDK 21256.3, on btrfs. The tests started from revision d5bcfc0 and found the two bugs below. The results are for 0.2.0 with both fixed.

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
| Isolation | `~/.wine` wasn't created and no menu entries were added. Two builds sharing one home didn't disturb each other. |

Times for the larger solution on a PC with 16 processor threads:

| Build | Normal | `--fast` |
| --- | --- | --- |
| Full, `-j 8` | 106 s | 44 s |
| Full, `-j 1` | 416 s | 186 s |
| One file edited, `-j 8` | 10 s | 10 s |
| Nothing changed, `-j 8` | 5 s | not timed |

Bugs found and fixed:

- After a rebuild that left the old `.pch` in place, later edits to headers inside it could be missed. A `.pch` that was
  cut short also stopped every build until it was deleted.
- A header included with a dot after its name, as in one SDK sample, was compiled again every time on Linux.

Not tested yet:

- Comparison with Windows for the small solution, and for the Debug, Profile and Release_LTCG configurations.
- Making a container with `blast` from a valid `.xlast`. Only its error handling was checked.
- `remove` on a full installation. A generated stand-in passed, including refusal while its lock was held.
- An interrupted setup, two separate `XEKILN_HOME` folders at once, and a successful XeXTool download or a wrong hash.
- Another Linux distribution or Wine version.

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

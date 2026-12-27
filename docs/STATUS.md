# Build and test status

XenonKiln 0.2.0 targets Visual Studio 2010 Xbox 360 projects with SDK 21256.3. The checks below cover setup,
compilation, linking and output comparisons.

## Version 0.2.0

- **Unit tests:** GitHub Actions builds the executable and runs the tests on Windows and Ubuntu for every pull request
  and push to `main`. The tests use generated inputs, not an Xbox 360 SDK or Wine. A few apply to only one system. On the
  other they return early but still count as passed.
- **Windows 11:** a clean checkout built with the .NET 10 SDK and passed the unit tests.
- **Linux:** real builds with 0.2.0, using Wine and the SDK, are still to be tested.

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

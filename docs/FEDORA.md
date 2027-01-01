# Fedora

`xekiln` builds on Fedora through Wine. DESIGN.md explains how, and STATUS.md lists what has been tested.

## Set up

1. Install PowerShell 7 and run `sudo dnf install dotnet-sdk-10.0 git wine`. Don't run `wine` or `winecfg` yourself: they create `~/.wine`, which `xekiln`
   doesn't need.
2. Clone XenonKiln and run `pwsh -NoProfile -File ./build.ps1` from the checkout.
3. Run `./dist/linux-x64/xekiln setup "/path/to/XBOX360 SDK 21256.3.exe"`. If you need XeXTool, follow the
   [optional setup](../README.md#optional-xextool) with the Windows executable.

The first build also prepares Wine, which takes several seconds and 1.7 GB. The SDK tools are 32-bit Windows
programs. On Fedora x64, `xekiln` checks for both the 64-bit and 32-bit components before marking Wine ready.

If Wine setup fails, fix the reported problem and run the build again. The next build retries an unfinished setup.
For an incomplete setup marked ready by an older version, close any builds and rename the `wine` folder beside
`sdk`. The next build creates a fresh one.

## Build speed and disk space

Wine routes messages between the compilers and their debug-information helper through a single `wineserver` process.
This can limit the benefit of increasing `-j`. For everyday builds, `--fast` stores debug information in each object
file and avoids most of that traffic. Linking still uses the helper.

If the linker reports LNK4206 with `--fast`, a static library may have a precompiled header whose object
file the linker didn't pull in. Use a normal build when you need the missing debug information.
See the [warning investigation](STATUS.md#warnings-in-the-small-solution).

Most of the 1.7 GB for the Wine setup is Wine's own copy of its Windows libraries.

## Compare with Windows

1. On each system, copy the same source under `work/`. In both copies, replace uses of `__DATE__` and `__TIME__`
   with the same fixed strings so the compiler doesn't embed different timestamps.
2. Build the same solution on both systems with `-c Release --rebuild --link-arg /PDBALTPATH:build.pdb`.
3. Run `python tests/compare_images.py linux.exe windows.exe` with the two linker outputs. Look for differences
   outside the build stamps.

## Limits

- Project commands run in Wine's `cmd`. They can't use Linux programs such as `git`, and .NET programs don't run.
- Only `Z:` (the whole Linux disk) works for project files. A path on another drive, such as `D:\`, isn't found.
- Wine's `cmd` can replace characters it can't print with `?`. On Fedora with Wine 11.23 it uses code page 437.
  Programs that print in a different encoding may also display incorrectly.
- The SDK's tools can only write Western European letters, such as `é`. If a project's path has others, such as `Ł` or `я`,
  `xekiln` can't tell which headers were used, so it compiles and links everything every time.

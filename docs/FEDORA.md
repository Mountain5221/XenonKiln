# Build on Fedora

XenonKiln supports Fedora x64. It runs the 32-bit Windows SDK tools in a private Wine setup.
See the [build and test results](STATUS.md#linux-validation) for the Fedora and Windows comparisons.

## Install the prerequisites

Bring your own licensed Xbox 360 SDK 21256.3 installer. Allow about 2.4 GB for the unpacked SDK and
1.7 GB for Wine, plus space for your project outputs.

Install PowerShell 7, then run this in a terminal:

```bash
sudo dnf install dotnet-sdk-10.0 git wine util-linux
```

You need Wine with 32-bit Windows support and the `flock` command from `util-linux`. XenonKiln sets up
Wine automatically. Skip `winecfg` and other manual setup commands to avoid creating `~/.wine`.

## Build your first project

```bash
git clone https://github.com/Mountain5221/XenonKiln.git
cd XenonKiln
pwsh -NoProfile -File ./build.ps1
```

Replace the installer path below with your own. Keep the installer outside the checkout.

```bash
./dist/linux-x64/xekiln setup "../sdk-installer.exe"
./dist/linux-x64/xekiln info
```

Check for `version=2.0.21256.3`. If the project needs XeXTool, [add the Windows executable](USAGE.md#add-xextool).

**Only build projects you trust.** Project commands run with your permissions and can access the network.
Replace the example path with your solution or project. The default configuration is `Release`.

```bash
./dist/linux-x64/xekiln build "../MyGame/MyGame.sln"
```

The first build prepares Wine. Look for the output path after `->` under each project name, for example
`-> /home/user/MyGame/Release/MyGame.xex`. See [build options](USAGE.md#choose-a-project-and-configuration)
for other configurations and [common errors](../README.md#if-a-build-fails) for troubleshooting.

## If Wine setup fails

XenonKiln checks for both the 64-bit and 32-bit components before marking Wine ready.

If Wine setup fails, fix the reported problem and run the build again. The next build retries an unfinished setup.
For an incomplete setup marked ready by an older version, close any builds and rename the `wine` folder beside
`sdk`. The next build creates a fresh one.

## Speed up builds

Wine routes messages between the compilers and their debug-information helper through a single `wineserver` process.
This can limit the benefit of increasing `-j`. For everyday builds, try `--fast`. When the project uses
`/Zi`, this option stores debug information in object files and avoids most of that traffic. Linking
still uses the helper when the project requests linker debug information.

If the linker reports LNK4206 with `--fast`, a static library may have a precompiled header whose object
file the linker didn't pull in. Use a normal build when you need the missing debug information.
See the [warning investigation](STATUS.md#warnings-in-the-small-solution).

## Project commands and paths

- Project commands run in Wine's `cmd`. They can't use Linux programs such as `git`, and .NET programs don't run.
- Only `Z:` (the whole Linux disk) works for project files. A path on another drive, such as `D:\`, isn't found.
- Wine's `cmd` can replace characters it can't print with `?`. On Fedora with Wine 11.23 it uses code page 437.
  Programs that print in a different encoding may also display incorrectly.
- The SDK tools report paths in Windows-1252. If a path contains characters such as `Ł` or `я`, XenonKiln
  may have to compile or link again because it can't reliably identify the files the tools used.

For developer checks, see [Compare builds](COMPARING.md).

# XenonKiln

`xekiln` builds Xbox 360 projects the way Visual Studio 2010 and SDK 21256.3 do, from one folder. It unpacks what it needs
from your own SDK installer. No installers run, no registry entries are made, and Visual Studio 2010 isn't needed.
Delete the folder and it's gone.

The [MIT license](LICENSE) covers XenonKiln. You supply your own licensed SDK installer. The SDK and optional XeXTool
have their own terms and are kept out of Git.

## Build from the checkout

On Windows, use Git, PowerShell 7 and the .NET 10 SDK. Keep your SDK installer outside the checkout.

```powershell
git clone https://github.com/Mountain5221/XenonKiln-Public.git
cd XenonKiln-Public
pwsh -NoProfile -File ./build.ps1
./dist/win-x64/xekiln.exe setup "../sdk-installer.exe"
./dist/win-x64/xekiln.exe build "../MyGame"
```

On Fedora, see the [Linux setup](docs/FEDORA.md). The build script writes a self-contained executable to
`dist/linux-x64/xekiln` on Linux. The examples below use `xekiln` as shorthand for the executable's path.

## Commands

| Command | What it does |
| --- | --- |
| `xekiln setup <installer>` | Unpacks the compiler, Xbox headers and libraries, and the samples' shared code (2.4 GB). |
| `xekiln setup --xextool <file>` | Adds your own `xextool`, for projects that use it. |
| `xekiln setup --download-xextool <https-url> --sha256 <hash>` | Downloads and verifies XeXTool after SDK setup. |
| `xekiln build [path]` | Builds a `.sln`, a `.vcxproj`, or the one in the current folder. |
| `xekiln blast <file.xlast>` | Makes a container with the SDK's `blast` and puts it in an `Online` folder beside the `.xlast`. |
| `xekiln info` | Shows the CLI and SDK versions, SDK location and size, and whether XeXTool is present. |
| `xekiln remove` | Deletes the unpacked SDK and its copy of XeXTool, plus the private Wine setup on Linux. |

Useful build options: `-c Debug`, `--rebuild`, `--fast`, `-j 4`, `--project Name`, `-p:Setting=value`, `-v`. Run `xekiln help` for the rest.

`--fast` speeds up everyday Linux builds by storing debug information in object files. It skips the shared
`vc100.pdb` file and still produces the final linker PDB. Leave it off for releases.

The SDK is kept in `sdk` beside the executable. Set `XEKILN_HOME` to use another parent folder. To reuse an existing SDK,
set it to the folder containing the unpacked `sdk` directory. Version 0.2.0 also reads `X360_HOME` when `XEKILN_HOME` is unset.

## Optional XeXTool

For projects that need it, add your own Windows executable with `xekiln setup --xextool <file>` or use the download
command with an HTTPS URL and the SHA-256 published for that exact download by a source you trust. For a ZIP, use
the hash of the whole archive. It must contain exactly one `xextool.exe`. Both the download and executable are limited
to 16 MiB. A failed download or verification leaves the current copy in place.

Only an explicit download command contacts the source. A project's own copy takes precedence during a build.

## What works

- Windows 11 with SDK 21256.3. Other SDK versions haven't been tried.
- Visual Studio 2010 "Xbox 360" projects: applications, DLLs, static libraries, precompiled headers, project references,
  custom build steps, build events and every normal configuration, including LTCG.
- Custom `<Target>` steps that run commands, such as one that writes a version header. Commands can use programs on this
  PC, such as `git`.

## Limits

- **Linux support is experimental.** Testing on Fedora 45 with Wine 11.23 covered a limited set of projects.
  See [docs/FEDORA.md](docs/FEDORA.md) for setup and known limits.
- Only files that changed are compiled again. Skipped files don't repeat their warnings and keep their old `__DATE__` and
  `__TIME__`. Use `--rebuild` for releases, or whenever you want everything built again.
- Builds can't contact a console. Deployment settings are ignored, and scripts inside a project that try to copy to a
  console fail. The SDK's console tools aren't unpacked.
- Alternative SDKs aren't supported.
- Visual Studio 2008 projects (`.vcproj`) have to be converted with Visual Studio 2010 first, and usually need fixes
  after that. See docs/STATUS.md.
- Not supported: MSBuild tasks other than `Exec`, `Message` and `MakeDir`, wildcards in projects, profile-guided optimization, and PC (Win32) projects.
  `xekiln` stops or prints a note instead of silently building something different.
- Custom build steps and events in a project run as ordinary commands, as in Visual Studio. `xekiln` isolates the SDK; it
  isn't a security sandbox. Only build projects you trust.

## Develop

Run the tests with generated inputs. They need no Xbox SDK or XeXTool.

```powershell
dotnet test tests/xekiln.Tests -c Release
```

## If a build fails

- **"Can't read ...vcxproj" or a missing header:** the project may need its submodules. Run
  `git submodule update --init --recursive` in it.
- **Missing files in only one configuration:** try another, such as `-c Release_LTCG`. Many projects only maintain one.
- **A step uses `xextool`:** it isn't part of the SDK. Add yours once with `xekiln setup --xextool <file>`. `xekiln` runs it only
  when a project asks for it, and a project's own copy is used first.

See [docs/DESIGN.md](docs/DESIGN.md) for how it works and [docs/STATUS.md](docs/STATUS.md) for what has been tested.

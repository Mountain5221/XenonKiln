# XenonKiln

`xekiln` builds Visual Studio 2010 Xbox 360 projects from the command line. It extracts the tools, headers and
libraries it needs from your Xbox 360 SDK 21256.3 installer. You can build without installing Visual Studio or
running the SDK installer. Setup writes no registry entries.

The [MIT license](LICENSE) covers XenonKiln. You supply your own licensed SDK installer. The SDK and optional XeXTool
have their own terms and are kept out of Git.

## Build from the checkout on Windows

Use **Windows 11 x64** with Git, PowerShell 7 and the .NET 10 SDK. Have your own Xbox 360 SDK 21256.3 installer
ready outside the checkout. For Fedora, see the [Linux setup](docs/FEDORA.md).

**Only build projects you trust.** Custom build steps and events can run ordinary commands on your PC.

Open PowerShell 7 in the folder where you want to clone XenonKiln. Replace `../sdk-installer.exe` with the path
to your installer and `../MyGame/MyGame.sln` with the path to your solution. Both examples are relative to the
new `XenonKiln` folder.

```powershell
git clone https://github.com/Mountain5221/XenonKiln.git
cd XenonKiln
pwsh -NoProfile -File ./build.ps1
./dist/win-x64/xekiln.exe setup "../sdk-installer.exe"
./dist/win-x64/xekiln.exe info
```

Check that `info` reports `version=2.0.21256.3`, then build the solution. The default configuration is `Release`.

```powershell
./dist/win-x64/xekiln.exe build "../MyGame/MyGame.sln"
```

Look for the line beginning with `->` under each project name to find its output file, even when the project
sets a custom output directory.

The examples below use `xekiln` as shorthand for `./dist/win-x64/xekiln.exe` on Windows or
`./dist/linux-x64/xekiln` on Linux.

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

## Supported projects

XenonKiln builds Visual Studio 2010 Xbox 360 applications, DLLs and static libraries. It handles precompiled headers,
project references, build events and custom `<Target>` steps such as generating a version header.

Earlier Windows tests with SDK 21256.3 covered `Release`, `Debug`, `Profile` and `Release_LTCG` on nine SDK samples.
See the [build and test results](docs/STATUS.md) for the comparisons and their limits.

## Limits

- **Linux support is experimental.** Real builds pass on Fedora 45 with Wine 11.23. A small solution
  matched Windows in four configurations, and a larger solution matched in Release. See the [results](docs/STATUS.md#linux-validation) and the
  [Fedora guide](docs/FEDORA.md) for known limits.
- Only files that changed are compiled again. Skipped files don't repeat their warnings and keep their old `__DATE__` and
  `__TIME__`. Use `--rebuild` for releases, or whenever you want everything built again.
- Builds don't deploy to a console. Deployment settings are ignored, the SDK's console tools aren't unpacked, and a stand-in
  library stops the unpacked tools from connecting. This prevents accidents but isn't a sandbox: a project's own commands
  can use the network or bring their own tools, and could still reach a console.
- Other Microsoft SDK versions are untested, and setup prints a note for them. It also shows the installer's SHA-256, which
  you can compare with a copy you trust. Alternative SDKs aren't supported.
- Visual Studio 2008 projects (`.vcproj`) have to be converted with Visual Studio 2010 first, and usually need fixes
  after that. See docs/STATUS.md.
- Not supported: MSBuild tasks other than `Exec`, `Message` and `MakeDir`, wildcards in projects, profile-guided optimization, and PC (Win32) projects.
  `xekiln` stops or prints a note instead of silently building something different.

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

See the [design notes](docs/DESIGN.md) for how XenonKiln reads projects, runs tools and decides which files to rebuild.

AI tools helped with implementation, testing and documentation.

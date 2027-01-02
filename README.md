# XenonKiln

XenonKiln builds Xbox 360 games and libraries from Visual Studio 2010 solutions (`.sln`) and C++ projects
(`.vcxproj`). Its command-line tool, `xekiln`, extracts the compiler, headers and libraries from your Xbox 360
SDK installer. You can build without installing Visual Studio or running the SDK installer.

## Can I build my project?

- **Supported systems:** Windows 11 x64 and Fedora x64. Fedora runs the SDK tools through Wine.
  Start with the [Fedora setup and first build](docs/FEDORA.md).
- **SDK:** Bring your own licensed Xbox 360 SDK 21256.3 installer. Allow about 2.4 GB for the unpacked SDK
  and another 1.7 GB for Wine on Fedora.
- **Projects:** Use an Xbox 360 configuration for an application, DLL or static library. XenonKiln handles
  project references, precompiled headers, build events and common custom steps.
- **Limits:** XenonKiln builds files locally and skips deployment. It doesn't build Win32 projects or
  support all MSBuild features. Convert Visual Studio 2008 `.vcproj` files in Visual Studio 2010 first.
  See [project compatibility](docs/USAGE.md#project-compatibility).

**Only build projects you trust.** Build events and custom steps can run commands with your permissions,
including commands that access the network or a console.

## Build your first project on Windows

Install Git, PowerShell 7 and the .NET 10 SDK to build XenonKiln from source. The published `xekiln.exe`
runs on its own without a separate .NET installation.

Open PowerShell 7 in the folder where you want to clone the repository. Keep the SDK installer outside
the checkout.

```powershell
git clone https://github.com/Mountain5221/XenonKiln.git
cd XenonKiln
pwsh -NoProfile -File ./build.ps1
```

Replace `../sdk-installer.exe` with the path to your installer. The example assumes it sits beside the
`XenonKiln` folder.

```powershell
./dist/win-x64/xekiln.exe setup "../sdk-installer.exe"
./dist/win-x64/xekiln.exe info
```

Check that `info` reports `version=2.0.21256.3`. It also shows where the SDK is stored.

Replace `../MyGame/MyGame.sln` with your solution or project path. The default configuration is `Release`.
For Debug, add `-c Debug`.

```powershell
./dist/win-x64/xekiln.exe build "../MyGame/MyGame.sln"
```

Look for the line beginning with `->` under each project name. It shows the output path, including any
custom output directory. An application might show:

```text
MyGame (Release)
  -> C:\Projects\MyGame\Release\MyGame.xex  (4.2s)
Built 1 project in 4.2s.
```

Applications and DLLs produce an Xbox executable (`.xex`). Static libraries produce a `.lib` file.

## If a build fails

- **Missing project or header:** If the repository uses Git submodules, run
  `git submodule update --init --recursive` in the game's checkout.
- **Missing configuration:** Check the Xbox 360 configurations listed in the error. Choose one with
  `-c`, for example `-c Release_LTCG`.
- **Missing XeXTool:** Some projects call this separate utility. See [how to add XeXTool](docs/USAGE.md#add-xextool).
- **Need more detail?** Add `-v` to the build command to see the commands XenonKiln runs.

## More guides

- [Using xekiln](docs/USAGE.md) covers build options, SDK storage and removal, XeXTool and `blast` containers.
- [Build and test results](docs/STATUS.md) shows what matched Windows on Fedora and which checks used real SDK projects.
- [Contributing](CONTRIBUTING.md) explains how to build and test XenonKiln with generated inputs.
- [How XenonKiln works](docs/DESIGN.md) covers project evaluation, incremental builds and isolation.
- [Reporting a security problem](SECURITY.md) explains how to report privately.

The [MIT license](LICENSE) covers XenonKiln. The SDK and optional XeXTool have their own terms and are kept out of Git.

AI tools helped with implementation, testing and documentation.

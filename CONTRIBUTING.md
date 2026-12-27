# Contributing

Bug reports and focused pull requests are welcome. For a larger change, open an issue first so we can check that it fits.

## Keep SDK material out

Never commit, attach or paste Xbox 360 SDK files, their contents, installers, XeXTool or anything built from them. This
applies to issues, pull requests and tests. Tests must use generated data.

## Scope

XenonKiln builds what Visual Studio 2010 with SDK 21256.3 builds, with matching output. Console access, other SDKs and
Visual Studio 2008 projects are out of scope. Read the [design notes](docs/DESIGN.md) before changing how it works.

- Don't write to the registry, leave processes running, contact a console, or write files outside `XEKILN_HOME` and the
  project's own output folders.
- When a project uses something unsupported, stop with an error or print a note. Don't guess.

## Make a change

You need PowerShell 7 and the .NET 10 SDK. The tests don't need the Xbox 360 SDK.

```powershell
dotnet test tests/xekiln.Tests -c Release
pwsh -NoProfile -File ./build.ps1
```

Add a test for changed behavior where you can, and update the docs if they no longer match. In the pull request, say what you
tested and on which system. Both CI checks must pass before it can be merged.

Report security problems [privately](SECURITY.md), not in an issue or pull request.

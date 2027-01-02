# Contributing

Bug reports and focused pull requests are welcome. For a larger change, open an issue first so we can check that it fits.

## Keep SDK material out

Never commit, attach or paste Xbox 360 SDK files, their contents, installers, XeXTool or anything built from them. This
applies to issues, pull requests and tests. Tests must use generated data.

## Scope

XenonKiln builds what Visual Studio 2010 with SDK 21256.3 builds, with matching output. Console access, other SDKs and
Visual Studio 2008 projects are out of scope. Read the [design notes](docs/DESIGN.md) before changing how it works.

- Keep the host registry untouched. Keep files under `XEKILN_HOME` and the project's own output folders.
  Wine keeps its registry in the private setup and uses temporary server files under `/tmp`.
  See [Wine cleanup](docs/DESIGN.md#running-windows-tools-on-fedora).
- Don't leave processes running or contact a console.
- When a project uses something unsupported, stop with an error or print a note. Don't guess.

## Build and test XenonKiln

Use PowerShell 7 and the .NET 10 SDK. From the checkout, restore the locked test dependencies,
run the tests and publish the CLI. These steps use generated test data and require no Xbox 360 SDK or XeXTool.

```powershell
dotnet restore tests/xekiln.Tests --locked-mode
dotnet test tests/xekiln.Tests -c Release --no-restore
pwsh -NoProfile -File ./build.ps1
```

On Fedora, you can also run the Wine smoke test after publishing. It uses a generated Makefile project
under `work/`. See the [Fedora prerequisites](docs/FEDORA.md#install-the-prerequisites).

```bash
bash tests/wine-smoke.sh
```

For local SDK-backed checks, work on copies under `work/`. Follow the [comparison procedure](docs/COMPARING.md)
before reporting an output difference.

## Submit a pull request

Add a test for changed behavior where you can, and update the docs if they no longer match. Say what you
tested and on which system. Check that both [Windows and Ubuntu CI jobs](.github/workflows/ci.yml) pass.

Report security problems [privately](SECURITY.md), not in an issue or pull request.

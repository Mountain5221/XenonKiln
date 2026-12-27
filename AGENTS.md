# XenonKiln agent guide

`xekiln` is a C#/.NET 10 command-line tool. Read README.md, then docs/DESIGN.md and docs/STATUS.md.
On Linux, also read docs/FEDORA.md.

- Never commit or copy in Microsoft SDK files, their text, or anything built from them. `sdk/`, `dist/` and `work/` are
  ignored; tests must use generated data.
- Isolation is the product: no registry writes, no files outside `XEKILN_HOME` and the project's own output folders, no
  processes left behind, no console contact.
- Prefer an error or a note over guessing when a project uses something unsupported.
- The scope in docs/DESIGN.md is the owner's decision. It builds what Visual Studio 2010 with SDK 21256.3 builds, with
  matching output, and nothing else.
- Use `WinPath` for project paths, so the same code works through Wine.
- Commit or push only when the owner asks.
- XenonKiln development tests use copies under `work/`.
- `tests/compare_images.py` compares a build with a reference. Compile date and debug-file path change string layout,
  so match both (`--link-arg /PDBALTPATH:...`) before calling a difference real.

# Compare builds

Use this procedure to compare the linker output from two builds, such as a Fedora build and a Windows
reference. You'll need Python 3 and the same project and Xbox 360 SDK 21256.3 on both systems.
Keep the project copies and outputs under `work/` on each system.

## Prepare matching inputs

1. Copy the same source revision into each checkout's `work/` folder. Use separate copies for concurrent builds.
2. In both copies, replace uses of `__DATE__` and `__TIME__` with the same fixed strings. A different string
   can shift data in the image. Check for embedded source and SDK paths, especially in Debug builds.
3. Use the same configuration and linker settings. The example below fixes the debug-file path recorded
   in the image. For a Visual Studio reference, set the equivalent linker option there.

## Build and compare

From the XenonKiln checkout, replace `MyGame` and the solution name with your own. On Windows, use PowerShell 7:

```powershell
./dist/win-x64/xekiln.exe build work/MyGame/MyGame.sln -c Release --rebuild --link-arg /PDBALTPATH:build.pdb
```

On Fedora, use a terminal:

```bash
./dist/linux-x64/xekiln build work/MyGame/MyGame.sln -c Release --rebuild --link-arg /PDBALTPATH:build.pdb
```

Find the linker's `.exe` for the same project in each build. The `->` line normally points to the
finished `.xex`. If the linker path is unclear, add `-v` and look for the linker's output argument.

Place the two linker outputs under `work/` on one machine. From the checkout, run:

```text
python tests/compare_images.py work/linux.exe work/windows.exe
```

Use `python3` if that's how your system runs Python 3. Keep these files local and out of Git and issue reports.

## Interpret the result

- **`DIFFERENT layout`** means the file sizes or section tables differ. Check the configuration, source revision
  and embedded strings first.
- **`0 outside build stamps`** means the script found no differences outside the bytes it excludes.
  It skips the link timestamp, checksum and debug identifier, including repeated timestamp bytes.
  A coincidental match for those bytes elsewhere can hide a difference.
- **Other differences** appear as a count and up to ten file offsets with the two byte values.
  The script exits with status 1 for a layout mismatch or differences outside the excluded bytes.

The script also accepts program images already extracted from a XEX. It doesn't compare packaged XEX
settings, encryption keys or container contents. See the [validation results](STATUS.md) for the
separate checks performed on those outputs.

#requires -Version 7.0
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
if ($IsWindows) { $runtime = 'win-x64' }
elseif ($IsLinux) { $runtime = 'linux-x64' }
else { throw 'XenonKiln builds on Windows and Linux.' }

$project = Join-Path $PSScriptRoot 'src/xekiln/xekiln.csproj'
$output = Join-Path $PSScriptRoot "dist/$runtime"
dotnet publish $project -c Release -r $runtime -o $output
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE)." }

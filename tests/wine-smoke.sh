#!/usr/bin/env bash
set -euo pipefail

# Run from the checkout after publishing. A Makefile project needs only cmd.exe.
cli="$PWD/dist/linux-x64/xekiln"
mkdir -p work
export XEKILN_HOME
XEKILN_HOME=$(mktemp -d "$PWD/work/wine-smoke.XXXXXXXX")
export HOME="$XEKILN_HOME"
project="$XEKILN_HOME/test project"
mkdir -p "$XEKILN_HOME/sdk" "$project"
printf 'version=test\n' > "$XEKILN_HOME/sdk/x360-sdk.txt"
trap '"$cli" remove --yes' EXIT

check_cleanup() {
    local prefix="$XEKILN_HOME/wine/prefix"
    local server
    # Wine identifies its server by the prefix's device and inode. Running wineserver -w
    # here would create a new lock file even after xekiln removed the server directory.
    server=$(printf '/tmp/.wine-%d/server-%s-%x' "$(id -u)" "$(stat -c %D "$prefix")" "$(stat -c %i "$prefix")")
    if [[ -e "$XEKILN_HOME/xekiln-tmp" || -e "$HOME/.wine" || -e "$server" ]]; then
        echo "Wine left a session folder, default prefix or server directory behind" >&2
        exit 1
    fi
    flock -n "$XEKILN_HOME/wine.lock" true
}

cat > "$project/Smoke.vcxproj" <<'XML'
<Project>
  <ItemGroup>
    <ProjectConfiguration Include="Release|Xbox 360" />
  </ItemGroup>
  <PropertyGroup>
    <ConfigurationType>Makefile</ConfigurationType>
    <NMakeBuildCommandLine>echo café
&gt;temp.txt echo %TEMP%
&gt;"32 bit.txt" "%SystemRoot%\SysWOW64\cmd.exe" /d /c echo ready
exit /b $(ResultCode)</NMakeBuildCommandLine>
  </PropertyGroup>
</Project>
XML

"$cli" build "$project" -p:ResultCode=0 | tee "$project/build.log"
grep -Fxq '  café' "$project/build.log"
tr -d '\r' < "$project/32 bit.txt" | grep -Fx 'ready'
temp=$(tr -d '\r\n' < "$project/temp.txt")
prefix="Z:${XEKILN_HOME//\//\\}"
[[ $temp == "$prefix"'\xekiln-tmp\'* ]]
check_cleanup

# A second build should reuse the prefix and report the full Windows exit code.
if "$cli" build "$project" -p:ResultCode=1024 > "$project/failure.log" 2>&1; then
    echo "Expected the failing project command to fail the build" >&2
    exit 1
fi
cat "$project/failure.log"
grep -Fq 'build command returned 1024' "$project/failure.log"
if grep -F 'Preparing Wine' "$project/failure.log"; then
    echo "Expected the second build to reuse the Wine prefix" >&2
    exit 1
fi
check_cleanup

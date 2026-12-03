#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
project=src/SharpAssert.IncrementalBuildTest
mkdir -p TestResults/incremental-rewrite
output=TestResults/incremental-rewrite/console.log

timeout 300 dotnet build "$project" -c Release -warnaserror --disable-build-servers
touch "$project/SharpAssert.IncrementalBuildTest.csproj"
timeout 300 dotnet build "$project" -c Release -warnaserror --disable-build-servers
timeout 60 dotnet "$project/bin/Release/net9.0/SharpAssert.IncrementalBuildTest.dll" > "$output"

grep -Eq 'Left: +1' "$output"
grep -Eq 'Right: +2' "$output"

marker=TestResults/incremental-rewrite/after-second-build
touch "$marker"
timeout 300 dotnet build "$project" -c Release -warnaserror --disable-build-servers
if [[ -n "$(find "$project/obj/Release/net9.0/SharpAssert.IncrementalBuildTest.dll" -newer "$marker")" ]]; then
    echo 'A build without changes compiled the project again' >&2
    exit 1
fi
echo 'A rebuild compiles the rewritten sources, and a build without changes does not compile again'

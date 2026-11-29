#!/bin/sh
# Builds the off-Windows tests (fonts, settings round trip, filter layout, Arabic/English runs, zoom)
# and runs them with Mono (Linux/macOS, needs mono-devel + dotnet SDK). On Windows run
# tests/unit/bin/Release/net48/PulpTests.exe after `dotnet build tests/unit -c Release`.
set -e
cd "$(dirname "$0")/.."
dotnet build tests/unit -c Release -nologo -v q
mono tests/unit/bin/Release/net48/PulpTests.exe

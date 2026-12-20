#!/usr/bin/env bash
# Builds the whole editor and runs the engine tests. Works on Linux, macOS and Windows (Git Bash).
# The WPF window can't run outside Windows, so the full in-app check (--check) runs in CI on Windows.
set -euo pipefail
cd "$(dirname "$0")/.."
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

echo "== Compiling the desktop editor"
dotnet build Studio/aRigStudio.csproj -c Release -p:EnableWindowsTargeting=true

echo "== Running engine tests"
dotnet test Engine.Tests/aRigStudio.Engine.Tests.csproj -c Release

#!/usr/bin/env bash
# Builds the whole editor and runs the engine tests. Works on Linux, macOS and Windows (Git Bash).
# The WPF window can't run outside Windows, so the full in-app check (--check) runs in CI on Windows.
# Usage:
#   scripts/check.sh          # full suite (editor, all tests, Unreal checks, no-mouse examples)
#   scripts/check.sh --fast   # quick loop (<60s): editor + CLI build, fast tests (Category!=Slow), Unreal checks
#   scripts/check.sh --slow   # heavy software-render & multi-frame physics simulation tests (Category=Slow)
set -euo pipefail
cd "$(dirname "$0")/.."
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

MODE="${1:-full}"
case "$MODE" in
  full|--full) MODE="full" ;;
  --fast)      MODE="fast" ;;
  --slow)      MODE="slow" ;;
  *)
    echo "Usage: scripts/check.sh [--fast|--slow|--full]" >&2
    exit 2
    ;;
esac

echo "== Compiling the desktop editor"
dotnet build Studio/aRigStudio.csproj -c Release -p:EnableWindowsTargeting=true

if [ "$MODE" = "fast" ]; then
  echo "== Running fast engine tests (Category!=Slow)"
  dotnet test Engine.Tests/aRigStudio.Engine.Tests.csproj -c Release --filter "Category!=Slow"
elif [ "$MODE" = "slow" ]; then
  echo "== Running slow render & physics engine tests (Category=Slow)"
  dotnet test Engine.Tests/aRigStudio.Engine.Tests.csproj -c Release --filter "Category=Slow"
  exit 0
else
  echo "== Running engine tests"
  dotnet test Engine.Tests/aRigStudio.Engine.Tests.csproj -c Release
fi

echo "== Checking the Unreal placement script (without Unreal)"
if command -v python3 >/dev/null; then python3 Unreal/check_place.py; else echo "Python is not installed here, so this was skipped."; fi

echo "== Checking the walk through a built place (on made-up places)"
if python3 -c "import numpy" 2>/dev/null; then python3 Unreal/check_walk.py; else echo "Python with numpy is not installed here, so this was skipped."; fi

echo "== Compiling the CLI"
dotnet build Cli/aRigStudio.Cli.csproj -c Release

if [ "$MODE" = "fast" ]; then
  echo "== Fast check complete (skipped heavy no-mouse render examples; run scripts/check.sh for full check)."
  exit 0
fi

echo "== Running the no-mouse examples (pictures land in output/no-mouse)"
rm -rf output/no-mouse && mkdir -p output/no-mouse
cp Docs/examples/*.txt Docs/examples/*.bvh output/no-mouse/
for file in output/no-mouse/*.txt; do
  # Props and places are built by Blender. Without it, the only acceptable failure is the plain
  # "not installed" message.
  if grep -Eq '^build-(prop|place)' "$file"; then
    if ! dotnet Cli/bin/Release/net10.0/aRigStudio.Cli.dll run "$file"; then
      grep -q 'Blender is not installed' "$file.log.txt"
      echo "Blender is not installed here, so $(basename "$file") was skipped."
    fi
    continue
  fi
  dotnet Cli/bin/Release/net10.0/aRigStudio.Cli.dll run "$file"
done

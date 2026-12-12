#!/usr/bin/env bash
# Runs the Udon VM tests headless in a test project that already has this package (as an embedded copy), the VRChat
# Worlds SDK, VRRefAssist and TextMesh Pro's resources. It copies the test driver into that copy's Runtime folder, so it
# can call the runtime's internals, and the harness into Assets/Editor. Never point it at a real world project.
#
# Usage: run.sh <test project> [log file]
set -euo pipefail
project="${1:?Usage: run.sh <test project> [log file]}"
log="${2:-$project/../udon-tests.log}"
here="$(cd "$(dirname "$0")" && pwd)"
unity="${UNITY:-C:/Program Files/Unity/Hub/Editor/2022.3.22f1/Editor/Unity.exe}"

cp "$here/TV_UdonTestDriver.cs" "$project/Packages/software.kat.jetsim.tacview/Runtime/"
mkdir -p "$project/Assets/Editor"
cp "$here/TV_UdonTests.cs" "$project/Assets/Editor/"

status=0
python -I C:/Users/kstor/.claude/skills/vrchat-batch-profiling/scripts/hidden_desktop.py -- \
    "$unity" -batchmode -projectPath "$project" -executeMethod TV_UdonTests.Run -logFile "$log" || status=$?
grep "\[UT\]" "$log" | grep -v "^\[UT\] PASS" || true
echo "$(grep -c "^\[UT\] PASS" "$log" || true) checks passed, exit $status"
exit $status

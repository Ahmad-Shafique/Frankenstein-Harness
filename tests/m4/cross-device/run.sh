#!/usr/bin/env bash
set -euo pipefail

REPO_ROOT=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../../.." && pwd)
cd "$REPO_ROOT"

source "$REPO_ROOT/eng/resolve-dotnet.sh"
resolve_pinned_dotnet "$REPO_ROOT"

TEMP_BASE=${TMPDIR:-/tmp}
mkdir -p "$TEMP_BASE"
FH_BUILD_ROOT=$(mktemp -d "$TEMP_BASE/frankenstein-harness-e1.XXXXXX")
export FH_BUILD_ROOT
trap 'rm -rf "$FH_BUILD_ROOT"' EXIT

"${NODE:-node}" tests/m4/cross-device/desktop-two-route.test.mjs

project=tests/m4/cross-device/E1Fixture.csproj
"$DOTNET_BIN" restore "$project" --locked-mode --disable-parallel -m:1 \
  "-p:FH_BUILD_ROOT=$FH_BUILD_ROOT"
"$DOTNET_BIN" build "$project" --no-restore -m:1 \
  "-p:FH_BUILD_ROOT=$FH_BUILD_ROOT"
"$DOTNET_BIN" "$FH_BUILD_ROOT/bin/E1Fixture/Debug/net9.0/E1Fixture.dll" "$REPO_ROOT"

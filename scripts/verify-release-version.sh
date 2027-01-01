#!/usr/bin/env bash

set -euo pipefail

VERSION="${1:?usage: verify-release-version.sh <version> [configuration]}"
CONFIG="${2:-Release}"

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
METADATA="$ROOT/PCL.Launcher/Resources/metadata.json"
PROJECT="$ROOT/PCL.Launcher/PCL.Launcher.csproj"

fail() {
    echo "[release-version] $*" >&2
    exit 1
}

BASE="$(jq -er '.version.base' "$METADATA" | tr -d '\r')"
SUFFIX="$(jq -er '.version.suffix' "$METADATA" | tr -d '\r')"

[[ "$BASE" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] \
    || fail "invalid version.base: $BASE"

[[ -z "$SUFFIX" || "$SUFFIX" =~ ^[a-zA-Z0-9-]+(\.[a-zA-Z0-9-]+)*$ ]] \
    || fail "invalid version.suffix: $SUFFIX"

EXPECTED="$BASE${SUFFIX:+-$SUFFIX}"

[[ "$VERSION" == "$EXPECTED" ]] \
    || fail "expected $EXPECTED from metadata.json, got $VERSION"

jq -e '.version.code | type == "number" and . > 0 and . == floor' "$METADATA" >/dev/null \
    || fail "version.code must be a positive integer"

PROPERTIES="$("${DOTNET:-dotnet}" msbuild "$PROJECT" \
    -nologo \
    -p:Configuration="$CONFIG" \
    -getProperty:Version,AssemblyVersion,FileVersion,InformationalVersion,PackageVersion,IncludeSourceRevisionInInformationalVersion)"

check_version() {
    local actual

    actual="$(jq -r --arg name "$1" '.Properties[$name]' <<< "$PROPERTIES" | tr -d '\r')"

    [[ "$actual" == "$2" ]] \
        || fail "$1 should be $2, got $actual"
}

check_version Version "$VERSION"
check_version AssemblyVersion "$BASE.0"
check_version FileVersion "$BASE.0"
check_version InformationalVersion "$VERSION"

if [[ "$SUFFIX" =~ ^nightly\.[0-9a-f]{12}$ ]]; then
    PACKAGE_VERSION="$VERSION"

    if [[ "$SUFFIX" =~ ^nightly\.(0[0-9]{11})$ ]]; then
        PACKAGE_VERSION="$BASE-nightly-${BASH_REMATCH[1]}"
    fi

    check_version PackageVersion "$PACKAGE_VERSION"
    check_version IncludeSourceRevisionInInformationalVersion false
fi
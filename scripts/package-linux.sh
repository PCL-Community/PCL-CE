#!/usr/bin/env bash

# 生成 Linux 发行包：tar.gz（含 .install-manifest.json）、deb、rpm。
# 用法：scripts/package-linux.sh <linux-x64|linux-arm64> [configuration] [version] [output-dir]

set -euo pipefail

RID="${1:?usage: package-linux.sh <linux-x64|linux-arm64> [configuration] [version] [output-dir]}"
CONFIG="${2:-Beta}"
VERSION="${3:?usage: package-linux.sh <linux-x64|linux-arm64> [configuration] [version] [output-dir]}"
OUT="${4:-dist}"

case "$RID" in
    linux-x64)
        PLATFORM=x64
        ASSET_ARCH=x64
        DEB_ARCH=amd64
        RPM_ARCH=x86_64
        PKG_ARCH=amd64
        ;;
    linux-arm64)
        PLATFORM=ARM64
        ASSET_ARCH=ARM64
        DEB_ARCH=arm64
        RPM_ARCH=aarch64
        PKG_ARCH=arm64
        ;;
    *)
        echo "unsupported RID: $RID (expected linux-x64 or linux-arm64)" >&2
        exit 2
        ;;
esac

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DOTNET="${DOTNET:-dotnet}"
OUT="$(mkdir -p "$OUT" && cd "$OUT" && pwd)"
PUBLISH="$OUT/$RID"
ASSET_PREFIX="PCL2_CE_${CONFIG}_linux_${ASSET_ARCH}"
NFPM="${NFPM:-nfpm}"

fail() {
    echo "[linux-package] $*" >&2
    exit 1
}

normalize_app_tree() {
    local root="$1"

    find "$root" -type f -exec chmod 0644 {} +
    chmod 0755 "$root/PCL.Launcher"
}

write_install_manifest() {
    local root="$1"

    node --input-type=module - "$root" <<'JS'
import {readdirSync, statSync, writeFileSync} from "node:fs";
import {join} from "node:path";

const root = process.argv[2];
const files = [];

function visit(directory) {
    for (const entry of readdirSync(join(root, directory), {withFileTypes: true})) {
        const path = join(directory, entry.name);

        if (entry.isDirectory()) {
            visit(path);
        } else if (
            entry.name !== ".install-manifest.json"
            && !(entry.isSymbolicLink()
                && statSync(join(root, path), {throwIfNoEntry: false})?.isDirectory())
        ) {
            files.push(path);
        }
    }
}

visit("");

writeFileSync(
    join(root, ".install-manifest.json"),
    JSON.stringify({files: files.sort()}, null, 2) + "\n",
);
JS
}

if [ ! -x "$PUBLISH/PCL.Launcher" ]; then
    DOTNET="$DOTNET" "$ROOT/scripts/publish.sh" "$RID" "$CONFIG" "$OUT"
fi

[ -x "$PUBLISH/PCL.Launcher" ] || fail "missing publish output: $PUBLISH/PCL.Launcher"

"$ROOT/scripts/verify-artifact.sh" "$RID" "$PUBLISH"

mkdir -p "$OUT"

# ── tar.gz（便携目录包，内置 .install-manifest.json 支持精确自更新） ────────

TARBALL_STAGE="$OUT/.tarball-$RID"
TARBALL_APP="$TARBALL_STAGE/PCL-CE"

rm -rf "$TARBALL_STAGE"
mkdir -p "$TARBALL_APP"
cp -a "$PUBLISH"/. "$TARBALL_APP/"

printf 'tar-gz\n' > "$TARBALL_APP/.package-kind"

normalize_app_tree "$TARBALL_APP"
write_install_manifest "$TARBALL_APP"

chmod 0644 "$TARBALL_APP/.install-manifest.json"

TARBALL_PATH="$OUT/${ASSET_PREFIX}.tar.gz"

rm -f "$TARBALL_PATH"
tar -czf "$TARBALL_PATH" -C "$TARBALL_STAGE" "PCL-CE"

rm -rf "$TARBALL_STAGE"

if [[ "${PCL_BUILD_DEB:-1}" == 0 && "${PCL_BUILD_RPM:-1}" == 0 ]]; then
    exit 0
fi

if [[ "$VERSION" =~ ^([0-9]+\.[0-9]+\.[0-9]+)-nightly\.([a-f0-9]{12})$ ]]; then
    base="${BASH_REMATCH[1]}"
    commit="${BASH_REMATCH[2]}"

    [[ "${GITHUB_RUN_NUMBER:-}" =~ ^[1-9][0-9]*$ ]] \
        || fail "missing Nightly build number"

    PACKAGE_VERSION="$base+nightly.$GITHUB_RUN_NUMBER.$commit"
elif [[ "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[a-zA-Z0-9.]+)?$ ]]; then
    PACKAGE_VERSION="${VERSION/-/\~}"
else
    fail "invalid package version"
fi

# ── deb / rpm ───────────────────────────────────────────────────────────────

command -v "$NFPM" >/dev/null 2>&1 || fail "nfpm not found; install nfpm or set NFPM"

make_nfpm_config() {
    local kind="$1"
    local stage="$2"
    local config="$3"

    local depends

    if [ "$kind" = "deb" ]; then
        depends='  - libc6 (>= 2.27)
  - libx11-6
  - libwayland-client0
  - libwayland-cursor0
  - libwayland-egl1
  - libxkbcommon0
  - libegl1
  - libgbm1
  - libdrm2
  - libglib2.0-0
  - libice6
  - libsm6
  - libfontconfig1
  - libfreetype6
  - libgl1
  - libasound2
  - libpulse0'
    else
        depends='  - glibc >= 2.27
  - libX11
  - libwayland-client
  - libwayland-cursor
  - libwayland-egl
  - libxkbcommon
  - libglvnd-egl
  - mesa-libgbm
  - libdrm
  - glib2
  - libICE
  - libSM
  - fontconfig
  - freetype
  - mesa-libGL
  - alsa-lib
  - pulseaudio-libs'
    fi

    cat > "$config" <<EOF
name: pcl-ce
arch: $PKG_ARCH
platform: linux
version: "$PACKAGE_VERSION"
version_schema: none
release: 1
section: games
priority: optional
maintainer: PCL Community <pcl-community@users.noreply.github.com>
description: PCL Community Edition Minecraft launcher
vendor: PCL Community
homepage: https://github.com/PCL-Community/PCL-CE
license: Apache-2.0 AND LicenseRef-PCL
depends:
$depends
  - dotnet-runtime-10.0
contents:
  - src: "$stage/"
    dst: /opt/pcl-ce
    type: tree
  - src: "$ROOT/scripts/linux/pcl-ce-wrapper"
    dst: /usr/bin/pcl-ce
    file_info:
      mode: 0755
  - src: "$ROOT/scripts/linux/pcl-ce-repository"
    dst: /usr/libexec/pcl-ce-repository
    file_info:
      mode: 0755
  - src: "$ROOT/scripts/linux/pcl-community-edition.desktop"
    dst: /usr/share/applications/pcl-community-edition.desktop
    file_info:
      mode: 0644
  - src: "$ROOT/PCL.Launcher/Assets/Images/icon.png"
    dst: /usr/share/icons/hicolor/256x256/apps/pcl-community-edition.png
    file_info:
      mode: 0644
  - src: "$ROOT/LICENSE"
    dst: /usr/share/doc/pcl-ce/LICENSE
    file_info:
      mode: 0644
  - src: "$ROOT/PCL.Launcher/LICENCE"
    dst: /usr/share/doc/pcl-ce/LICENCE.PCL.Launcher
    file_info:
      mode: 0644
  - src: "$ROOT/PCL.Launcher.Core/LICENCE"
    dst: /usr/share/doc/pcl-ce/LICENCE.PCL.Launcher.Core
    file_info:
      mode: 0644
scripts:
  postinstall: "$ROOT/scripts/linux/postinstall.sh"
EOF
}

PKG_DIR="$OUT/.packages-$RID"

rm -rf "$PKG_DIR"
mkdir -p "$PKG_DIR"

for kind in deb rpm; do
    if [[ "$kind" == deb && "${PCL_BUILD_DEB:-1}" == 0 ]]; then
        continue
    fi

    if [[ "$kind" == rpm && "${PCL_BUILD_RPM:-1}" == 0 ]]; then
        continue
    fi

    stage="$OUT/.pkg-stage-$RID-$kind"
    config="$PKG_DIR/nfpm-$kind.yaml"

    rm -rf "$stage"
    cp -a "$PUBLISH" "$stage"

    normalize_app_tree "$stage"

    printf '%s\n' "$kind" > "$stage/.package-kind"

    make_nfpm_config "$kind" "$stage" "$config"

    "$NFPM" pkg --config "$config" --packager "$kind" --target "$PKG_DIR"

    rm -rf "$stage"
done

shopt -s nullglob

for f in "$PKG_DIR"/*.deb; do
    mv -f "$f" "$OUT/${ASSET_PREFIX}_${DEB_ARCH}.deb"
done

for f in "$PKG_DIR"/*.rpm; do
    mv -f "$f" "$OUT/${ASSET_PREFIX}_${RPM_ARCH}.rpm"
done

rm -rf "$PKG_DIR"

echo "[linux-package] created:"
ls -lh "$OUT/${ASSET_PREFIX}"*
#!/usr/bin/env bash

# 生成 macOS .app。可选 Developer ID 签名、公证与 staple。
# 用法：scripts/package-macos.sh <osx-arm64|osx-x64> <configuration> <version> <output-dir>
#
# 可选环境变量：
#   CODESIGN_IDENTITY             Developer ID Application 证书名称
#   APPLE_ID / APPLE_TEAM_ID / APPLE_APP_SPECIFIC_PASSWORD
#   PCL_BUILD_VERSION             CFBundleVersion（默认读取 metadata.json 的 version.code）
#   PCL_SKIP_CODESIGN=1           跳过签名
#   PCL_SKIP_NOTARIZATION=1       跳过公证

set -euo pipefail

RID="${1:?usage: package-macos.sh <osx-arm64|osx-x64> <configuration> <version> <output-dir>}"
CONFIG="${2:?usage: package-macos.sh <osx-arm64|osx-x64> <configuration> <version> <output-dir>}"
VERSION="${3:?usage: package-macos.sh <osx-arm64|osx-x64> <configuration> <version> <output-dir>}"
OUT="${4:?usage: package-macos.sh <osx-arm64|osx-x64> <configuration> <version> <output-dir>}"

case "$RID" in
    osx-arm64)
        PLATFORM=ARM64
        ;;
    osx-x64)
        PLATFORM=x64
        ;;
    *)
        echo "unsupported RID: $RID (expected osx-arm64 or osx-x64)" >&2
        exit 2
        ;;
esac

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DOTNET="${DOTNET:-dotnet}"
APP_NAME="PCL CE.app"
APP="$OUT/$APP_NAME"
TEMP="$OUT/.publish-$RID"

fail() {
    echo "[macos-package] $*" >&2
    exit 1
}

SIGN_IDENTITY="${CODESIGN_IDENTITY:-}"

if [ "${PCL_REQUIRE_APPLE_SIGNING:-0}" = 1 ]; then
    [ "${PCL_SKIP_CODESIGN:-0}" != 1 ] \
        && [ "${PCL_SKIP_NOTARIZATION:-0}" != 1 ] \
        || fail "release builds require signing and notarization"

    [ -n "$SIGN_IDENTITY" ] && [ "$SIGN_IDENTITY" != "-" ] \
        || fail "missing Developer ID identity"

    [ -n "${APPLE_ID:-}" ] \
        && [ -n "${APPLE_TEAM_ID:-}" ] \
        && [ -n "${APPLE_APP_SPECIFIC_PASSWORD:-}" ] \
        || fail "missing Apple notarization credentials"

    command -v codesign >/dev/null || fail "codesign not found"

    security find-identity -v -p codesigning \
        | grep -F -- "$SIGN_IDENTITY" >/dev/null \
        || fail "Developer ID signing identity not found in keychain"

    xcrun --find notarytool >/dev/null || fail "notarytool not found"
    xcrun --find stapler >/dev/null || fail "stapler not found"
fi

rm -rf "$APP" "$TEMP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"

"$DOTNET" publish "$ROOT/PCL.Launcher/PCL.Launcher.csproj" \
    -c "$CONFIG" \
    -r "$RID" \
    --no-self-contained \
    -p:Platform="$PLATFORM" \
    -p:DebugType=None \
    -p:DebugSymbols=false \
    -o "$TEMP"

cp -a "$TEMP"/. "$APP/Contents/MacOS/"
find "$APP/Contents/MacOS" -name '*.pdb' -delete

chmod +x "$APP/Contents/MacOS/PCL.Launcher"

"$ROOT/scripts/verify-artifact.sh" "$RID" "$APP/Contents/MacOS"

cp "$ROOT/PCL.Launcher/Assets/Images/icon.icns" "$APP/Contents/Resources/icon.icns"
cp "$ROOT/LICENSE" "$APP/Contents/Resources/LICENSE"
cp "$ROOT/PCL.Launcher/LICENCE" "$APP/Contents/Resources/LICENCE.PCL.Launcher"
cp "$ROOT/PCL.Launcher.Core/LICENCE" "$APP/Contents/Resources/LICENCE.PCL.Launcher.Core"

printf 'macos-app\n' > "$APP/Contents/Resources/package-kind"

BUILD_VERSION="${PCL_BUILD_VERSION:-}"
SHORT_VERSION="${VERSION%%-*}"

[[ "$SHORT_VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] \
    || fail "invalid short version"

if [ -z "$BUILD_VERSION" ]; then
    BUILD_VERSION="$(jq -er '.version.code' "$ROOT/PCL.Launcher/Resources/metadata.json")"
fi

[[ "$BUILD_VERSION" =~ ^[0-9]+$ ]] \
    || fail "invalid CFBundleVersion: $BUILD_VERSION"

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key>
    <string>PCL CE</string>
    <key>CFBundleDisplayName</key>
    <string>PCL Community Edition</string>
    <key>CFBundleIdentifier</key>
    <string>cc.pclc.pcl-ce</string>
    <key>CFBundleExecutable</key>
    <string>PCL.Launcher</string>
    <key>CFBundleIconFile</key>
    <string>icon.icns</string>
    <key>CFBundlePackageType</key>
    <string>APPL</string>
    <key>CFBundleInfoDictionaryVersion</key>
    <string>6.0</string>
    <key>CFBundleVersion</key>
    <string>${BUILD_VERSION}</string>
    <key>CFBundleShortVersionString</key>
    <string>${SHORT_VERSION}</string>
    <key>NSHighResolutionCapable</key>
    <true/>
    <key>LSMinimumSystemVersion</key>
    <string>12.0</string>
    <key>LSApplicationCategoryType</key>
    <string>public.app-category.utilities</string>
    <key>NSHumanReadableCopyright</key>
    <string>Copyright © PCL Community</string>
    <key>CFBundleLocalizations</key>
    <array>
        <string>zh-Hans</string>
        <string>zh-Hant</string>
        <string>en</string>
        <string>en-GB</string>
        <string>ja</string>
        <string>fr</string>
        <string>es</string>
    </array>
    <key>CFBundleAllowMixedLocalizations</key>
    <true/>
</dict>
</plist>
PLIST

printf 'APPL????' > "$APP/Contents/PkgInfo"

if [[ "${PCL_SPARKLE:-0}" == 1 ]]; then
    [[ "${PCL_REQUIRE_APPLE_SIGNING:-0}" == 1 ]] \
        || fail "Sparkle requires signed and notarized releases"

    [[ "${SPARKLE_PUBLIC_KEY:-}" =~ ^[a-zA-Z0-9+/]{43}=$ ]] \
        || fail "invalid SPARKLE_PUBLIC_KEY"

    FEED="${PCL_APIV3_BASE_URL:-https://service.pclc.cc}"
    ORG="${PCL_APIV3_ORG:-pclc}"
    PROJECT="${PCL_APIV3_PROJECT:-pcl-ce}"

    [[ "$FEED" == https://* ]] \
        || fail "Sparkle requires APIV3_BASE_URL"

    [[ "${CHANNEL:-}" ]] \
        || fail "missing feed scope"

    FEED="${FEED%/}"
    [[ "$FEED" == */v3 ]] || FEED="$FEED/v3"

    FEED="$FEED/$ORG/$PROJECT/sparkle/$CHANNEL/appcast.xml?arch=${RID#osx-}&package_format=macos-app"

    plutil -insert SUFeedURL -string "$FEED" "$APP/Contents/Info.plist"
    plutil -insert SUPublicEDKey -string "$SPARKLE_PUBLIC_KEY" "$APP/Contents/Info.plist"
    plutil -insert SUEnableAutomaticChecks -bool NO "$APP/Contents/Info.plist"
    plutil -insert SUAutomaticallyUpdate -bool NO "$APP/Contents/Info.plist"
    plutil -insert SUVerifyUpdateBeforeExtraction -bool YES "$APP/Contents/Info.plist"

    PACKAGE="$TEMP/Sparkle.zip"

    curl -fsSL --retry 3 \
        -o "$PACKAGE" \
        https://github.com/sparkle-project/Sparkle/releases/download/2.11.1/Sparkle-for-Swift-Package-Manager.zip

    printf '%s  %s\n' \
        a2117a9371eae8058cee212525e16c0613b553ab068e66e70642e3b0a3ef9628 \
        "$PACKAGE" \
        | shasum -a 256 -c -

    ditto -x -k "$PACKAGE" "$TEMP/sparkle"

    FRAMEWORKS="$APP/Contents/Frameworks"
    FRAMEWORK="$FRAMEWORKS/Sparkle.framework"
    SOURCE="$(find "$TEMP/sparkle" -type d -name Sparkle.framework -print -quit)"

    [[ -d "$SOURCE" ]] || fail "missing Sparkle.framework"

    ditto "$SOURCE" "$FRAMEWORK"

    ARCH=arm64
    if [[ "$RID" == osx-x64 ]]; then
        ARCH=x86_64
    fi

    xcrun clang -dynamiclib \
        -arch "$ARCH" \
        -mmacosx-version-min=12.0 \
        -fobjc-arc \
        -Werror=protocol \
        -F"$FRAMEWORKS" \
        -framework Sparkle \
        -framework Cocoa \
        -Wl,-rpath,@loader_path/../Frameworks \
        -install_name @rpath/libPclSparkle.dylib \
        -o "$APP/Contents/MacOS/libPclSparkle.dylib" \
        "$ROOT/scripts/macos/SparkleBridge.m"

    sign_sparkle() {
        codesign --force --options runtime --timestamp --sign "$SIGN_IDENTITY" "$@"
    }

    sign_sparkle "$FRAMEWORK/Versions/B/XPCServices/Installer.xpc"
    sign_sparkle --preserve-metadata=entitlements "$FRAMEWORK/Versions/B/XPCServices/Downloader.xpc"
    sign_sparkle "$FRAMEWORK/Versions/B/Autoupdate"
    sign_sparkle "$FRAMEWORK/Versions/B/Updater.app"
    sign_sparkle "$FRAMEWORK"
fi

if command -v plutil >/dev/null 2>&1; then
    plutil -lint "$APP/Contents/Info.plist"
fi

if [ "${PCL_SKIP_CODESIGN:-0}" != "1" ] \
    && [ -n "$SIGN_IDENTITY" ] \
    && command -v codesign >/dev/null 2>&1; then

    echo "[macos-package] signing with: $SIGN_IDENTITY"

    while IFS= read -r -d '' file; do
        if file "$file" | grep -q "Mach-O"; then
            if [ "$file" = "$APP/Contents/MacOS/PCL.Launcher" ]; then
                codesign --force \
                    --options runtime \
                    --timestamp \
                    --entitlements "$ROOT/scripts/macos/Entitlements.plist" \
                    --sign "$SIGN_IDENTITY" \
                    "$file"
            else
                codesign --force \
                    --options runtime \
                    --timestamp \
                    --sign "$SIGN_IDENTITY" \
                    "$file"
            fi
        fi
    done < <(find "$APP/Contents/MacOS" -type f -print0)

    codesign --force \
        --options runtime \
        --timestamp \
        --entitlements "$ROOT/scripts/macos/Entitlements.plist" \
        --sign "$SIGN_IDENTITY" \
        "$APP"

    codesign --verify --deep --strict --verbose=2 "$APP"

    if [ "${PCL_SKIP_NOTARIZATION:-0}" != "1" ] \
        && [ -n "${APPLE_ID:-}" ] \
        && [ -n "${APPLE_TEAM_ID:-}" ] \
        && [ -n "${APPLE_APP_SPECIFIC_PASSWORD:-}" ]; then

        NOTARY_ZIP="$OUT/.notary-$RID.zip"

        ditto -c -k --sequesterRsrc --keepParent "$APP" "$NOTARY_ZIP"

        NOTARY_RESULT="$(xcrun notarytool submit "$NOTARY_ZIP" \
            --apple-id "$APPLE_ID" \
            --team-id "$APPLE_TEAM_ID" \
            --password "$APPLE_APP_SPECIFIC_PASSWORD" \
            --wait \
            --output-format json)"

        jq -e '.status == "Accepted"' <<< "$NOTARY_RESULT" >/dev/null \
            || fail "notarization failed: $NOTARY_RESULT"

        xcrun stapler staple "$APP"
        xcrun stapler validate "$APP"

        rm -f "$NOTARY_ZIP"
    fi
elif [ "${PCL_SKIP_CODESIGN:-0}" != "1" ] && command -v codesign >/dev/null 2>&1; then
    codesign --force --deep --sign - "$APP" >/dev/null
fi

rm -rf "$TEMP"

echo "created: $APP"
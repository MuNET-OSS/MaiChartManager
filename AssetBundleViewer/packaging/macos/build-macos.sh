#!/usr/bin/env bash
set -euo pipefail

# 构建 macOS AssetBundleViewer.app（含 Quick Look 缩略图扩展）及可选 DMG。
# 用法：
#   ./packaging/macos/build-macos.sh [--universal | --target <triple>] [--version <ver>] \
#       [--out-dir <dir>] [--sign <identity>] [--dmg] [--install]

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
AB_ROOT="$(cd "$SCRIPT_DIR/../.." && pwd)"
REPO_ROOT="$(cd "$AB_ROOT/.." && pwd)"

UNIVERSAL=0
TARGET=""
VERSION=""
OUT_DIR="$AB_ROOT/target/macos"
SIGN_IDENTITY="-"
MAKE_DMG=0
INSTALL_APP=0
MIN_MACOS="12.0"

while [[ $# -gt 0 ]]; do
    case "$1" in
        --universal)
            UNIVERSAL=1
            shift
            ;;
        --target)
            TARGET="$2"
            shift 2
            ;;
        --version)
            VERSION="$2"
            shift 2
            ;;
        --out-dir)
            OUT_DIR="$2"
            shift 2
            ;;
        --sign)
            SIGN_IDENTITY="$2"
            shift 2
            ;;
        --dmg)
            MAKE_DMG=1
            shift
            ;;
        --install)
            INSTALL_APP=1
            shift
            ;;
        -h|--help)
            sed -n '3,7p' "$0" | sed 's/^# \{0,1\}//'
            exit 0
            ;;
        *)
            echo "Unknown argument: $1" >&2
            exit 1
            ;;
    esac
done

if [[ -z "$VERSION" ]]; then
    VERSION="$(awk -F'"' '/^version[[:space:]]*=/ { print $2; exit }' "$AB_ROOT/Cargo.toml")"
fi

HOST_ARCH="$(uname -m)"
USE_CARGO_TARGET=0
if [[ "$UNIVERSAL" -eq 1 ]]; then
    TARGETS=("aarch64-apple-darwin" "x86_64-apple-darwin")
    ARCH_LABEL="universal"
    USE_CARGO_TARGET=1
else
    if [[ -z "$TARGET" ]]; then
        if [[ "$HOST_ARCH" == "arm64" ]]; then
            TARGET="aarch64-apple-darwin"
            ARCH_LABEL="arm64"
        else
            TARGET="x86_64-apple-darwin"
            ARCH_LABEL="x86_64"
        fi
    else
        USE_CARGO_TARGET=1
        case "$TARGET" in
            aarch64-apple-darwin) ARCH_LABEL="arm64" ;;
            x86_64-apple-darwin) ARCH_LABEL="x86_64" ;;
            *) ARCH_LABEL="$TARGET" ;;
        esac
    fi
    TARGETS=("$TARGET")
fi

SDK_PATH="$(xcrun --sdk macosx --show-sdk-path)"
WORK_DIR="$(mktemp -d)"
ACTIVE_TMP=""
ACTIVE_BAK=""
ACTIVE_DEST=""
DMG_TMP=""
cleanup() {
    if [[ -n "$ACTIVE_BAK" && -e "$ACTIVE_BAK" && -n "$ACTIVE_DEST" && ! -e "$ACTIVE_DEST" ]]; then
        mv "$ACTIVE_BAK" "$ACTIVE_DEST" || true
    fi
    if [[ -n "$ACTIVE_TMP" ]]; then
        rm -rf "$ACTIVE_TMP"
    fi
    if [[ -n "$DMG_TMP" ]]; then
        rm -f "$DMG_TMP"
    fi
    if [[ -n "$WORK_DIR" ]]; then
        rm -rf "$WORK_DIR"
    fi
    return 0
}
trap cleanup EXIT

replace_app_bundle() {
    local src="$1"
    local dest="$2"
    local dest_dir dest_base tmp bak
    dest_dir="$(dirname "$dest")"
    dest_base="$(basename "$dest")"
    tmp="$dest_dir/.${dest_base}.tmp.$$"
    bak="$dest_dir/.${dest_base}.bak.$$"

    rm -rf "$tmp" "$bak"
    ACTIVE_TMP="$tmp"
    ACTIVE_DEST="$dest"
    cp -R "$src" "$tmp"

    if [[ -e "$dest" ]]; then
        mv "$dest" "$bak"
        ACTIVE_BAK="$bak"
    fi

    if mv "$tmp" "$dest"; then
        ACTIVE_TMP=""
        if [[ -n "$ACTIVE_BAK" ]]; then
            rm -rf "$ACTIVE_BAK"
            ACTIVE_BAK=""
        fi
        ACTIVE_DEST=""
    else
        if [[ -n "$ACTIVE_BAK" && -e "$ACTIVE_BAK" && ! -e "$dest" ]]; then
            mv "$ACTIVE_BAK" "$dest" || true
            ACTIVE_BAK=""
        fi
        rm -rf "$tmp" || true
        ACTIVE_TMP=""
        ACTIVE_DEST=""
        return 1
    fi
}

mkdir -p "$OUT_DIR"

swift_target_for_rust() {
    case "$1" in
        aarch64-apple-darwin) echo "arm64-apple-macos${MIN_MACOS}" ;;
        x86_64-apple-darwin)  echo "x86_64-apple-macos${MIN_MACOS}" ;;
        *)
            echo "Unsupported macOS target: $1" >&2
            exit 1
            ;;
    esac
}

VIEWER_BINS=()
APPEX_BINS=()

for t in "${TARGETS[@]}"; do
    echo "==> Building Rust crates for $t..."
    if [[ "$USE_CARGO_TARGET" -eq 1 ]]; then
        (
            cd "$AB_ROOT"
            MACOSX_DEPLOYMENT_TARGET="$MIN_MACOS" \
                cargo build --release --locked --target "$t" \
                -p ab-viewer -p ab-macos-thumbnailer
        )
        RUST_RELEASE_DIR="$AB_ROOT/target/$t/release"
    else
        (
            cd "$AB_ROOT"
            MACOSX_DEPLOYMENT_TARGET="$MIN_MACOS" \
                cargo build --release --locked \
                -p ab-viewer -p ab-macos-thumbnailer
        )
        RUST_RELEASE_DIR="$AB_ROOT/target/release"
    fi

    VIEWER_BINS+=("$RUST_RELEASE_DIR/asset-bundle-viewer")

    SWIFT_TARGET="$(swift_target_for_rust "$t")"
    APPEX_BIN="$WORK_DIR/AssetBundleThumbnailer-$t"
    echo "==> Compiling Quick Look Thumbnail Extension for $SWIFT_TARGET..."
    xcrun swiftc \
        -O \
        -parse-as-library \
        -module-name AssetBundleThumbnailer \
        -target "$SWIFT_TARGET" \
        -sdk "$SDK_PATH" \
        -import-objc-header "$AB_ROOT/crates/ab-macos-thumbnailer/include/ab_macos_thumbnailer.h" \
        "$SCRIPT_DIR/QuickLookThumbnailer/ThumbnailProvider.swift" \
        "$RUST_RELEASE_DIR/libab_macos_thumbnailer.a" \
        -framework Foundation \
        -framework QuickLookThumbnailing \
        -framework CoreGraphics \
        -Xlinker -e -Xlinker _NSExtensionMain \
        -o "$APPEX_BIN"

    APPEX_BINS+=("$APPEX_BIN")
done

STAGE_APP="$WORK_DIR/AssetBundleViewer.app"
STAGE_APPEX="$STAGE_APP/Contents/PlugIns/AssetBundleThumbnailer.appex"
mkdir -p \
    "$STAGE_APP/Contents/MacOS" \
    "$STAGE_APP/Contents/Resources" \
    "$STAGE_APPEX/Contents/MacOS"

if [[ "${#TARGETS[@]}" -gt 1 ]]; then
    echo "==> Creating universal binaries with lipo..."
    lipo -create "${VIEWER_BINS[@]}" -output "$STAGE_APP/Contents/MacOS/asset-bundle-viewer"
    lipo -create "${APPEX_BINS[@]}" -output "$STAGE_APPEX/Contents/MacOS/AssetBundleThumbnailer"
else
    cp "${VIEWER_BINS[0]}" "$STAGE_APP/Contents/MacOS/asset-bundle-viewer"
    cp "${APPEX_BINS[0]}" "$STAGE_APPEX/Contents/MacOS/AssetBundleThumbnailer"
fi
chmod 755 \
    "$STAGE_APP/Contents/MacOS/asset-bundle-viewer" \
    "$STAGE_APPEX/Contents/MacOS/AssetBundleThumbnailer"

cp "$SCRIPT_DIR/Info.plist" "$STAGE_APP/Contents/Info.plist"
cp "$SCRIPT_DIR/QuickLookThumbnailer/Info.plist" "$STAGE_APPEX/Contents/Info.plist"

/usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $VERSION" "$STAGE_APP/Contents/Info.plist"
/usr/libexec/PlistBuddy -c "Set :CFBundleVersion $VERSION" "$STAGE_APP/Contents/Info.plist"
/usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $VERSION" "$STAGE_APPEX/Contents/Info.plist"
/usr/libexec/PlistBuddy -c "Set :CFBundleVersion $VERSION" "$STAGE_APPEX/Contents/Info.plist"

# 从仓库现有应用图标生成 AppIcon.icns
ICON_SRC="$REPO_ROOT/Packaging/Base/Square150x150Logo.scale-400.png"
if [[ -f "$ICON_SRC" ]]; then
    echo "==> Generating AppIcon.icns..."
    ICONSET="$WORK_DIR/AppIcon.iconset"
    mkdir -p "$ICONSET"
    for size in 16 32 128 256 512; do
        sips -z "$size" "$size" "$ICON_SRC" --out "$ICONSET/icon_${size}x${size}.png" >/dev/null
        size2x=$((size * 2))
        sips -z "$size2x" "$size2x" "$ICON_SRC" --out "$ICONSET/icon_${size}x${size}@2x.png" >/dev/null
    done
    iconutil -c icns "$ICONSET" -o "$STAGE_APP/Contents/Resources/AppIcon.icns"
fi

echo "==> Signing app bundle with identity '$SIGN_IDENTITY'..."
CODESIGN_ARGS=(--force --sign "$SIGN_IDENTITY")
if [[ "$SIGN_IDENTITY" != "-" ]]; then
    CODESIGN_ARGS+=(--options runtime --timestamp)
fi

codesign "${CODESIGN_ARGS[@]}" \
    --entitlements "$SCRIPT_DIR/QuickLookThumbnailer/Entitlements.plist" \
    "$STAGE_APPEX"
codesign "${CODESIGN_ARGS[@]}" "$STAGE_APP"

codesign --verify --deep --strict "$STAGE_APP"

APP_BUNDLE="$OUT_DIR/AssetBundleViewer.app"
replace_app_bundle "$STAGE_APP" "$APP_BUNDLE"
echo "==> Built: $APP_BUNDLE"

if [[ "$MAKE_DMG" -eq 1 ]]; then
    DMG_PATH="$OUT_DIR/AssetBundleViewer-${VERSION}-macos-${ARCH_LABEL}.dmg"
    DMG_TMP="$OUT_DIR/.AssetBundleViewer-${VERSION}-macos-${ARCH_LABEL}-tmp.$$.dmg"
    DMG_STAGE="$WORK_DIR/dmg-stage"
    mkdir -p "$DMG_STAGE"
    cp -R "$APP_BUNDLE" "$DMG_STAGE/"
    ln -s /Applications "$DMG_STAGE/Applications"
    rm -f "$DMG_TMP"
    echo "==> Creating DMG: $DMG_PATH..."
    hdiutil create \
        -volname "AssetBundle Viewer" \
        -srcfolder "$DMG_STAGE" \
        -ov -format UDZO \
        "$DMG_TMP" >/dev/null
    mv -f "$DMG_TMP" "$DMG_PATH"
    DMG_TMP=""
    echo "==> Built DMG: $DMG_PATH"
fi

if [[ "$INSTALL_APP" -eq 1 ]]; then
    DEST="/Applications/AssetBundleViewer.app"
    echo "==> Installing to $DEST..."
    replace_app_bundle "$APP_BUNDLE" "$DEST"
    /System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister -f "$DEST"
    if ! pluginkit -a "$DEST/Contents/PlugIns/AssetBundleThumbnailer.appex" \
        || ! pluginkit -e use -i net.mumur.AssetBundleViewer.Thumbnailer; then
        echo "Quick Look extension registration failed." >&2
        exit 1
    fi
    qlmanage -r >/dev/null 2>&1 || true
    qlmanage -r cache >/dev/null 2>&1 || true
    echo "==> Installed and registered with LaunchServices & Quick Look."
fi

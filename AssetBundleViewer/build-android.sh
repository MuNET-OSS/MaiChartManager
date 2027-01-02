#!/usr/bin/env bash
# 构建 Android 版 AssetBundleViewer APK。
#
# 依赖：Android SDK（platform 35、ndk 29.0.14206865）、JDK 21、
# cargo-ndk（cargo install cargo-ndk）及 aarch64-linux-android / x86_64-linux-android rust target。
#
# 用法：
#   ./build-android.sh                  # debug APK
#   ./build-android.sh assembleRelease  # release APK（使用 debug 签名方便直接安装）
set -euo pipefail

cd "$(dirname "$0")"

has_required_sdk() {
    local sdk="$1"
    [ -d "$sdk/platforms/android-35" ] && [ -f "$sdk/ndk/29.0.14206865/source.properties" ]
}

: "${ANDROID_HOME:=${ANDROID_SDK_ROOT:-}}"
if [ -z "$ANDROID_HOME" ] || ! has_required_sdk "$ANDROID_HOME"; then
    if [ -n "${HOME:-}" ] && has_required_sdk "$HOME/Android/Sdk"; then
        ANDROID_HOME="$HOME/Android/Sdk"
    elif [ -z "$ANDROID_HOME" ]; then
        echo "请先设置 ANDROID_HOME 指向包含 android-35 与 ndk/29.0.14206865 的 Android SDK" >&2
        exit 1
    fi
fi
export ANDROID_HOME
export ANDROID_SDK_ROOT="$ANDROID_HOME"
export ANDROID_NDK_HOME="$ANDROID_HOME/ndk/29.0.14206865"

cd android
./gradlew "${@:-assembleDebug}"
if [[ "${1:-assembleDebug}" == *"Release"* || "${1:-assembleDebug}" == *"release"* ]]; then
    echo "产物: AssetBundleViewer/android/app/build/outputs/apk/release/app-release.apk"
else
    echo "产物: AssetBundleViewer/android/app/build/outputs/apk/debug/app-debug.apk"
fi

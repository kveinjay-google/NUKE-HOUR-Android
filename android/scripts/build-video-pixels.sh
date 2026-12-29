#!/bin/sh
set -eu
cd "$(dirname "$0")/../.."
. android/scripts/common.sh
video_ndk="${ANDROID_NDK_HOME:-$ANDROID_HOME/ndk/28.2.13676358}"
video_cc="$video_ndk/toolchains/llvm/prebuilt/darwin-x86_64/bin/aarch64-linux-android24-clang"
"$video_cc" -O3 -fPIC -shared -Wl,-z,max-page-size=16384 -Wl,-soname,libnukehour_video_pixels.so \
    android/native/menu-video-pixels.c android/native/bitmap-pixels.c -ljnigraphics -o android/OpenRA.Android/native/arm64-v8a/libnukehour_video_pixels.so

#!/bin/sh
# Shared helpers for the Android POC scripts.
# Must be run from inside the Android working repository; never from the
# read-only source repository. No host absolute paths are hard-coded.
set -u

# Locate repository root by marker files (independent of any user path).
find_repository_root() {
    d=$(pwd)
    while [ "$d" != "/" ]; do
        if [ -f "$d/OpenRA.Mods.RA2.sln" ] && [ -d "$d/android/OpenRA.Android" ]; then
            printf '%s\n' "$d"
            return 0
        fi
        d=$(dirname "$d")
    done
    echo "ERROR: not inside the RA2Android working repository" >&2
    exit 2
}

REPOSITORY_ROOT=$(find_repository_root)

# .NET: prefer the user-local SDK used for the iOS/Android workloads.
if [ -x "$HOME/.dotnet/dotnet" ]; then
    DOTNET="$HOME/.dotnet/dotnet"
    DOTNET_ROOT="$HOME/.dotnet"
    PATH="$HOME/.dotnet:$PATH"
    export DOTNET_ROOT PATH
else
    DOTNET=dotnet
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export MSBUILDDISABLENODEREUSE=1

# Android SDK / JDK (from environment).
ANDROID_HOME="${ANDROID_HOME:?Set ANDROID_HOME}"
export ANDROID_HOME ANDROID_SDK_ROOT="${ANDROID_SDK_ROOT:-$ANDROID_HOME}"
JAVA_HOME="${JAVA_HOME:?Set JAVA_HOME}"
export JAVA_HOME
PATH="$JAVA_HOME/bin:$PATH"
export PATH

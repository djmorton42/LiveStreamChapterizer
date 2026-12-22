#!/bin/bash
# Build self-contained executables (no .NET install needed on the target computer) and zip each one into dist/.
# Usage: ./build.sh [version]. Without a version, the build has the version in Directory.Build.props.
# Platforms: Windows x64, macOS Apple silicon (arm64) and macOS Intel (x64).
set -euo pipefail
cd "$(dirname "$0")"

version="${1:-$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)}"
rm -rf dist
mkdir -p dist

for rid in win-x64 osx-arm64 osx-x64; do
    echo "Building $rid ($version)..."
    publish="dist/publish/$rid"
    dotnet publish src/LiveStreamChapterizer \
        --configuration Release \
        --runtime "$rid" \
        --self-contained true \
        --output "$publish" \
        -p:PublishSingleFile=true \
        -p:IncludeNativeLibrariesForSelfExtract=true \
        -p:DebugType=none \
        -p:Version="$version" \
        --nologo -v quiet

    package="dist/LiveStreamChapterizer"
    rm -rf "$package"
    mkdir -p "$package"
    # Copy only the executable. Reason: the publish folder can also hold debug and native helper files.
    if [[ $rid == win-* ]]; then
        cp "$publish/LiveStreamChapterizer.exe" "$package/"
    else
        cp "$publish/LiveStreamChapterizer" "$package/"
        chmod +x "$package/LiveStreamChapterizer"
    fi
    cp README.md "$package/"
    [[ -f LICENSE ]] && cp LICENSE "$package/LICENSE.txt"

    platform="${rid/osx/macos}"
    (cd dist && zip -qr "LiveStreamChapterizer-v$version-$platform.zip" LiveStreamChapterizer -x "*.DS_Store")
    rm -rf "$package"
done

rm -rf dist/publish
ls -l dist

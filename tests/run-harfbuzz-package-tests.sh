#!/usr/bin/env bash
# Makes the package XenoAtom.Interop.harfbuzz, and checks that an application gets HarfBuzz from it each way that it can be built and published.
# It runs the application, so it needs the system of the runtime identifier. NativeAOT needs the C compiler of the system.
#
# Usage: run-harfbuzz-package-tests.sh <runtime identifier> [path of a package that exists]
set -euo pipefail

RID="$1"
PACKAGE="${2:-}"
TESTS="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# The folder itself: /var is a link on macOS, and MSBuild then doesn't find the files of a project in its folder
WORK="$(cd "$(mktemp -d)" && pwd -P)"
trap 'rm -rf "$WORK"' EXIT
# .NET on Windows doesn't know the paths of Git Bash
if command -v cygpath > /dev/null; then WORK="$(cygpath -m "$WORK")"; fi

case "$RID" in
    win-*) LIBRARY=xenoatom_harfbuzz.dll; EXE=.exe ;;
    osx-*) LIBRARY=libxenoatom_harfbuzz.dylib; EXE= ;;
    *) LIBRARY=libxenoatom_harfbuzz.so; EXE= ;;
esac

mkdir "$WORK/feed"
cp -r "$TESTS/harfbuzz-package" "$WORK/source"
cp "$TESTS/../src/harfbuzz/XenoAtom.Interop.harfbuzz.Tests/Fonts/NotoSans-Latin.ttf" "$WORK/source/App/font.ttf"
if [[ -n "$PACKAGE" ]]; then
    cp "$PACKAGE" "$WORK/feed"
else
    dotnet pack "$TESTS/../src/harfbuzz/XenoAtom.Interop.harfbuzz" -c Release -p:MinVerVersionOverride=1.0.0-test.1 -p:UseArtifactsOutput=true -p:ArtifactsPath="$WORK/artifacts" -o "$WORK/feed"
fi
VERSION="$(basename "$WORK"/feed/*.nupkg .nupkg)"
export HarfbuzzPackageVersion="${VERSION#XenoAtom.Interop.harfbuzz.}"

# The packages of these applications don't go to the folder of the user
export NUGET_PACKAGES="$WORK/packages"
cat > "$WORK/nuget.config" <<EOF
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
EOF

publish() { # folder, options...
    local name="$1"
    shift
    # Each one has its own sources, and so its own intermediate files
    cp -r "$WORK/source" "$WORK/source-$name"
    if ! dotnet publish "$WORK/source-$name/App" -c Release -o "$WORK/$name" -v quiet --nologo "$@" > "$WORK/$name.log" 2>&1; then
        cat "$WORK/$name.log"
        return 1
    fi
}

check() { # title, folder, path of the library in this folder or nothing, command...
    local title="$1" folder="$WORK/$2" library="$3" files
    shift 3
    files="$(cd "$folder" && find . -iname '*xenoatom_harfbuzz*' | sort | tr '\n' ' ')"
    echo "=== $title: files '$files'"
    [[ "$files" == "${library:+./$library }" ]] || { echo "Expected '$library'" >&2; exit 1; }
    "$@" ${library:+"$LIBRARY"}
}

jobs=()
publish portable & jobs+=($!)
publish system -r "$RID" --self-contained false & jobs+=($!)
publish self-contained -r "$RID" --self-contained & jobs+=($!)
publish single-file -r "$RID" --self-contained -p:PublishSingleFile=true & jobs+=($!)
publish linux-arm -r linux-arm --self-contained false & jobs+=($!)
publish android -r linux-bionic-arm64 --self-contained false -p:UseAppHost=false & jobs+=($!)
for job in "${jobs[@]}"; do wait "$job"; done

# NativeAOT uses all the processors
publish aot -r "$RID" -p:PublishAot=true
publish aot-shared -r "$RID" -p:PublishAot=true -p:XenoAtomInteropHarfbuzzStaticLinking=false

echo "=== For all systems"
[[ "$(find "$WORK/portable/runtimes" -iname '*xenoatom_harfbuzz*' | wc -l)" -eq 9 ]]
# There is no shared .NET for x86 on a computer with x64
if [[ "$RID" != win-x86 ]]; then
    dotnet "$WORK/portable/App.dll" "$LIBRARY"
    check "For this system" system "$LIBRARY" "$WORK/system/App$EXE"
fi
check "Self-contained" self-contained "$LIBRARY" "$WORK/self-contained/App$EXE"
check "Single file" single-file "$LIBRARY" "$WORK/single-file/App$EXE"
check "NativeAOT" aot "" "$WORK/aot/App$EXE"
check "NativeAOT with the shared library" aot-shared "$LIBRARY" "$WORK/aot-shared/App$EXE"

# The package has no library for these systems: there is nothing to ship, and nothing to link
check "For linux-arm" linux-arm "" true
check "For Android" android "" true
[[ "$(dotnet msbuild "$WORK/source-linux-arm/App" -getItem:DirectPInvoke -p:RuntimeIdentifier=linux-arm -p:PublishAot=true)" != *harfbuzz* ]]

echo "=== The package works on $RID. Size of the executables with NativeAOT: $(wc -c < "$WORK/aot/App$EXE") with HarfBuzz, $(wc -c < "$WORK/aot-shared/App$EXE") without."

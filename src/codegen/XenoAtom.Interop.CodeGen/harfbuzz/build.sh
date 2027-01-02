# Builds the shared and the static library of HarfBuzz for one kind of system, which is the variable TARGET:
#   gnu and windows  in a container of AlmaLinux 8
#   musl             in a container of Alpine Linux
#   macos            on macOS, with Xcode or its command line tools
# The standard input is a tar file with the archives, the standard output is a tar file with <runtime identifier>/native/* and <runtime identifier>/static/*.
#
# It is Clang on all systems, so that HarfBuzz is as fast on each of them: its code is 27% faster than the one of MSVC, and 10% faster than the one of
# GCC 8, the compiler of AlmaLinux 8. -O3 only makes the files larger, and -Os makes some fonts three times slower.
set -eu
exec 3>&1 >&2

NAME=xenoatom_harfbuzz
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
cd "$WORK"
mkdir in out source
tar x -C in

lower_names() { # folder
    find "$1" -depth -name '*[A-Z]*' | while read -r file; do
        mv "$file" "$(dirname "$file")/$(basename "$file" | tr '[:upper:]' '[:lower:]')"
    done
}

# One file has all of HarfBuzz. It has no option that removes a function of the binding, and no other library: no glib, FreeType, ICU or Graphite.
# It is made to work without the C++ library. There is no HAVE_ATEXIT: HarfBuzz would free its data at the exit of the process, while other threads
# of a .NET application still run.
SOURCE=source/src/harfbuzz.cc
FLAGS="-DNDEBUG -fno-rtti -fno-threadsafe-statics -Wno-everything"
UNIX_FLAGS="$FLAGS -std=c++17 -O2 -fPIC -fno-exceptions -fvisibility=hidden -fvisibility-inlines-hidden -fstack-protector-strong \
    -DHAVE_PTHREAD -DHAVE_UNISTD_H -DHAVE_SYS_MMAN_H -DHAVE_MMAP -DHAVE_MPROTECT -DHAVE_SYSCONF -DHAVE_NEWLOCALE -DHAVE_USELOCALE"
# The functions of the API are only visible in the shared library: an executable with the static one must not give them to the other libraries of the process
EXPORT='-DHB_EXTERN=__attribute__((visibility("default")))extern'

build_linux() { # runtime identifier, target of the compiler, sysroot, other options of the compiler
    mkdir -p "out/$1/native" "out/$1/static" "$1"
    # A section for each function: the linker removes the ones that are not used
    flags="--target=$2 --sysroot=$3 ${4:-}"
    clang++ $flags $UNIX_FLAGS -ffunction-sections -fdata-sections -c $SOURCE -o "$1/$NAME.o" &
    clang++ $flags $UNIX_FLAGS -ffunction-sections -fdata-sections "$EXPORT" -c $SOURCE -o "$1/shared.o"
    wait $!

    # The name is not libharfbuzz.so.0: GTK and Pango need the one of the system, with all its functions.
    # It is linked as C, without the C++ library. -z defs refuses a function that no library has.
    echo '{ global: hb_*; local: *; };' > "$1/exports"
    clang $flags -shared -fuse-ld=lld "$1/shared.o" -o "out/$1/native/lib$NAME.so" -lm \
        -Wl,-soname,lib$NAME.so,-Bsymbolic,--version-script="$1/exports",--as-needed,--gc-sections,--icf=safe,-O2,-z,defs,-z,relro,-z,now,-z,noexecstack,--strip-all
    llvm-strip --strip-unneeded "$1/$NAME.o"
    llvm-ar rcsD "out/$1/static/lib$NAME.a" "$1/$NAME.o"
}

build_windows() { # runtime identifier, target of the compiler, architecture of the libraries, other options of the linker
    mkdir -p "out/$1/native" "out/$1/static" "$1"
    set -- "$1" "$2" "windows/lib/$3" "${4:-}"
    # /MT and /Zl: the runtime of Visual C++ is static, as in NativeAOT, and the program that links the static library chooses the one of C.
    # The macro NAN of this SDK is not a constant for Clang.
    flags="--target=$2 /nologo /c /O2 /MT /Zl /Gy /Gw /GR- /EHs-c- /Zc:threadSafeInit- /std:c++17 /utf-8 /Brepro /FIwindows/nan.h -DNDEBUG -Wno-everything \
        -imsvc windows/include/msvc -imsvc windows/include/ucrt -imsvc windows/include/um -imsvc windows/include/shared"
    clang-cl $flags $SOURCE "/Fo$1/$NAME.obj" &
    clang-cl $flags -DHB_DLL_EXPORT $SOURCE "/Fo$1/shared.obj"
    wait $!

    # The runtime of Visual C++ is in the DLL, and the one of C is a part of Windows: there is nothing to install
    lld-link /nologo /dll /Brepro /nodefaultlib /opt:ref /opt:icf $4 "/libpath:$3" "$1/shared.obj" libcmt.lib libvcruntime.lib ucrt.lib kernel32.lib \
        "/implib:$1/import.lib" "/out:out/$1/native/$NAME.dll"
    # The headers of Visual C++ ask the linker for the C++ library, which HarfBuzz doesn't use
    llvm-objcopy --strip-debug --remove-section=.drectve "$1/$NAME.obj"
    llvm-lib /nologo "/out:out/$1/static/$NAME.lib" "$1/$NAME.obj"
}

build_macos() { # runtime identifier, architecture, oldest version of macOS
    mkdir -p "out/$1/native" "out/$1/static" "$1"
    set -- "$1" "out/$1/native/lib$NAME.dylib" -arch "$2" "-mmacosx-version-min=$3"
    clang++ "$3" "$4" "$5" $UNIX_FLAGS -DHAVE_XLOCALE_H -c $SOURCE -o "$1/$NAME.o" &
    clang++ "$3" "$4" "$5" $UNIX_FLAGS -DHAVE_XLOCALE_H "$EXPORT" -c $SOURCE -o "$1/shared.o"
    wait $!

    clang "$3" "$4" "$5" -dynamiclib "$1/shared.o" -o "$2" -install_name "@rpath/lib$NAME.dylib" -Wl,-dead_strip,-x
    strip -x "$2"
    # Apple silicon only loads signed code
    codesign --force --sign - --identifier "lib$NAME" "$2"
    ZERO_AR_DATE=1 ar rcs "out/$1/static/lib$NAME.a" "$1/$NAME.o"
}

# The atomic operations would be calls to functions that an old libgcc doesn't have
ARM64_FLAGS=-mno-outline-atomics

case $TARGET in
gnu)
    dnf install -y -q clang-22.1.8 lld-22.1.8 llvm-22.1.8 gcc-c++ xz
    # The headers and the libraries of the other processor. The links come from a package that can't be installed without this processor.
    mkdir -p /arm64/usr/lib /arm64/usr/lib64
    ln -s usr/lib /arm64/lib
    ln -s usr/lib64 /arm64/lib64
    dnf install -y -q --forcearch aarch64 --installroot /arm64 --releasever 8 --setopt=tsflags=noscripts --setopt=install_weak_deps=False gcc-c++ glibc-devel || true
    tar xJf in/harfbuzz-*.tar.xz -C source --strip-components=1
    build_linux linux-x64 x86_64-redhat-linux /
    build_linux linux-arm64 aarch64-redhat-linux /arm64 $ARM64_FLAGS
    ;;
musl)
    apk add -q --no-cache clang22 lld llvm22 g++ xz tar
    apk add -q --no-cache --arch aarch64 --root /arm64 --initdb --no-scripts --keys-dir /usr/share/apk/keys/aarch64 --repositories-file /etc/apk/repositories g++ musl-dev
    PATH=/usr/lib/llvm22/bin:$PATH
    tar xJf in/harfbuzz-*.tar.xz -C source --strip-components=1
    build_linux linux-musl-x64 x86_64-alpine-linux-musl /
    build_linux linux-musl-arm64 aarch64-alpine-linux-musl /arm64 $ARM64_FLAGS
    ;;
windows)
    dnf install -y -q clang-22.1.8 lld-22.1.8 llvm-22.1.8 xz unzip
    tar xJf in/harfbuzz-*.tar.xz -C source --strip-components=1
    lower_names in
    mkdir -p windows/include windows/lib msvc sdk
    unzip -q in/microsoft.vc.*.crt.headers.base.vsix 'Contents/VC/Tools/MSVC/*/include/*' -d msvc
    unzip -q in/microsoft.windows.sdk.cpp.1*.nupkg 'c/Include/*/ucrt/*' 'c/Include/*/um/*' 'c/Include/*/shared/*' -d sdk
    mv msvc/Contents/VC/Tools/MSVC/*/include windows/include/msvc
    mv sdk/c/Include/*/* windows/include
    for arch in x64 x86 arm64; do
        mkdir "windows/lib/$arch"
        unzip -q -j -C in/microsoft.vc.*.crt."$arch".desktop.base.vsix "Contents/VC/Tools/MSVC/*/lib/$arch/libcmt.lib" "Contents/VC/Tools/MSVC/*/lib/$arch/libvcruntime.lib" -d "windows/lib/$arch"
        unzip -q -j -C -LL "in/microsoft.windows.sdk.cpp.$arch".*.nupkg "c/um/$arch/kernel32.lib" "c/ucrt/$arch/ucrt.lib" -d "windows/lib/$arch"
    done
    # The headers of Windows include each other without regard to the case of the names
    lower_names windows/include
    find windows/include -type f -print0 | xargs -0 sed -i -E 's/^[[:space:]]*#[[:space:]]*include[[:space:]]*[<"][^>"]*[>"]/\L&/'
    printf '#include <math.h>\n#undef NAN\n#define NAN __builtin_nanf("")\n' > windows/nan.h
    build_windows win-x64 x86_64-pc-windows-msvc x64 /cetcompat
    build_windows win-x86 i686-pc-windows-msvc x86
    build_windows win-arm64 aarch64-pc-windows-msvc arm64
    ;;
macos)
    tar xJf in/harfbuzz-*.tar.xz -C source --strip-components=1
    build_macos osx-x64 x86_64 10.15
    build_macos osx-arm64 arm64 11.0
    ;;
esac

tar c -C out . >&3

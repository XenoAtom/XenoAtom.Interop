# Builds libSDL3.so for a system with glibc, in a container of AlmaLinux 8.
# The standard input is the source of SDL (tar.gz), the standard output is the library.
set -eu
exec 3>&1 >&2

# All libraries that SDL can use there. SDL only takes their names and their headers: it loads them when a program needs them.
dnf install -y -q epel-release
dnf install -y -q --enablerepo=powertools --setopt=install_weak_deps=False \
    gcc cmake ninja-build git-core pkgconf-pkg-config binutils \
    libX11-devel libXext-devel libXcursor-devel libXfixes-devel libXi-devel libXrandr-devel libXrender-devel libXScrnSaver-devel libXtst-devel \
    fribidi-devel libthai-devel \
    wayland-devel libxkbcommon-devel mesa-libEGL-devel mesa-libGLES-devel mesa-libGL-devel \
    libdrm-devel mesa-libgbm-devel \
    alsa-lib-devel pulseaudio-libs-devel jack-audio-connection-kit-devel \
    dbus-devel ibus-devel systemd-devel libusbx-devel

# PipeWire is too old in AlmaLinux 8, and libdecor is missing: they come from their source.
# The headers are enough, with an empty library that has the name of the real one.
get_source() {
    git init -q "/$1"
    git -C "/$1" fetch -q --depth 1 "$2" "$3"
    git -C "/$1" checkout -q FETCH_HEAD
}

add_library() { # name version soname includes
    # CMake takes the name to load from the target of the link
    echo 'int unused;' | gcc -shared -Wl,-soname,"$3" -x c - -o "/usr/lib64/$3"
    ln -s "$3" "/usr/lib64/$1.so"
    printf 'Name: %s\nDescription: %s\nVersion: %s\nLibs: -l%s\nCflags: %s\n' "$1" "$1" "$2" "${1#lib}" "$4" > "/usr/lib64/pkgconfig/$1.pc"
}

# The versions of Ubuntu 22.04 and the last one with this interface: SDL also works with older and newer ones
get_source pipewire https://gitlab.freedesktop.org/pipewire/pipewire.git 6c4d3a51583f823b789b0de2df1e36d6c2f8dff8
sed -e 's/@PIPEWIRE_VERSION_MAJOR@/0/; s/@PIPEWIRE_VERSION_MINOR@/3/; s/@PIPEWIRE_VERSION_MICRO@/48/; s/@PIPEWIRE_API_VERSION@/0.3/' /pipewire/src/pipewire/version.h.in > /pipewire/src/pipewire/version.h
add_library libpipewire-0.3 0.3.48 libpipewire-0.3.so.0 '-I/pipewire/src -I/pipewire/spa/include -D_REENTRANT'

get_source libdecor https://gitlab.freedesktop.org/libdecor/libdecor.git 149c6f0b05663aaa69fdf7f94be2483776d1a311
add_library libdecor-0 0.2.5 libdecor-0.so.0 '-I/libdecor/src'

mkdir /source
tar xz -C /source --strip-components=1
cmake -S /source -B /build -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_C_FLAGS_RELEASE='-O2 -DNDEBUG' \
    -DSDL_SHARED=ON -DSDL_STATIC=OFF -DSDL_TEST_LIBRARY=OFF -DSDL_TESTS=OFF -DSDL_EXAMPLES=OFF -DSDL_INSTALL=OFF -DSDL_RPATH=OFF

# A driver that is not found is only a warning
for name in \
    SDL_VIDEO_DRIVER_X11_DYNAMIC SDL_VIDEO_DRIVER_X11_XCURSOR SDL_VIDEO_DRIVER_X11_XINPUT2 SDL_VIDEO_DRIVER_X11_XFIXES SDL_VIDEO_DRIVER_X11_XRANDR SDL_VIDEO_DRIVER_X11_XSCRNSAVER SDL_VIDEO_DRIVER_X11_XTEST \
    SDL_VIDEO_DRIVER_WAYLAND_DYNAMIC SDL_VIDEO_DRIVER_WAYLAND_DYNAMIC_LIBDECOR SDL_VIDEO_DRIVER_KMSDRM_DYNAMIC SDL_VIDEO_VULKAN SDL_VIDEO_OPENGL_EGL \
    SDL_AUDIO_DRIVER_PIPEWIRE_DYNAMIC SDL_AUDIO_DRIVER_PULSEAUDIO_DYNAMIC SDL_AUDIO_DRIVER_ALSA_DYNAMIC SDL_AUDIO_DRIVER_JACK_DYNAMIC \
    HAVE_DBUS_DBUS_H HAVE_IBUS_IBUS_H HAVE_FCITX HAVE_LIBUDEV_H; do
    grep -rq "^#define $name " /build/include-config-release/build_config/SDL_build_config.h || { echo "SDL was configured without $name"; exit 1; }
done

# A library without a version in its name is only there with the development packages
if grep -E '^#define SDL_[A-Z0-9_]*DYNAMIC[A-Z0-9_]* "[^"]*\.so"' /build/include-config-release/build_config/SDL_build_config.h; then
    echo "SDL was configured with the names above, without a version"
    exit 1
fi

ninja -C /build
strip --strip-unneeded -o /libSDL3.so "$(readlink -f /build/libSDL3.so)"
cat /libSDL3.so >&3

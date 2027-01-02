# Alpine Linux 3.25 Multi-Architecture Real-World Test Suite

This directory provides a Docker-based test harness that executes all `XenoAtom.Interop` test suites against the **real Alpine Linux 3.25 native shared libraries** on both **`x64` (`linux/amd64`)** and **`arm64` (`linux/arm64`)**. The suites of `accesskit`, `harfbuzz` and `sdl3` use the files of their packages for musl instead.

## What is included

- [alpine/Dockerfile](alpine/Dockerfile): `alpine:3.25` image with `dotnet10-sdk` and the matching Alpine 3.25 native libraries (`musl`, `libdrm`, `mesa-gbm`, `mesa-dri-gallium`, `mesa-vulkan-swrast` (Lavapipe), `vulkan-loader`, `kmod`/`kmod-libs`, `libgit2`, `sqlite-libs`, `zlib`, `shaderc`, `harfbuzz`, plus `gcc`/`binutils`/`git` for test fixtures).
- [run-alpine-tests.ps1](run-alpine-tests.ps1): Cross-platform PowerShell runner (auto-detects/enables `vgem` on WSL2 for `/dev/dri` passthrough).
- [run-alpine-tests.sh](run-alpine-tests.sh): POSIX/Bash runner used locally on Linux/macOS and in GitHub Actions ([ci_test_alpine.yml](../.github/workflows/ci_test_alpine.yml)).
- [run-with-displays.sh](run-with-displays.sh): Runs a command with an X server (Xvfb) and a Wayland compositor (Weston) that need no screen. The tests of `sdl3` open their windows there. Without it, these tests are skipped.
- [run-harfbuzz-package-tests.sh](run-harfbuzz-package-tests.sh): Makes the package of `harfbuzz`, and runs the application of [harfbuzz-package](harfbuzz-package) with it: built, self-contained, and with NativeAOT. The argument is the runtime identifier of this computer.

## Running locally

### Windows / PowerShell
```powershell
# Run all libraries on both x64 and arm64
.\tests\run-alpine-tests.ps1 -Arch all

# Run a specific library on arm64 (reusing the cached Docker image)
.\tests\run-alpine-tests.ps1 -Arch arm64 -Library musl -SkipImageBuild

# Run with an MSTest filter
.\tests\run-alpine-tests.ps1 -Arch x64 -Library libdrm -Filter "FullyQualifiedName~Mode" -SkipImageBuild
```

### Linux / macOS
```bash
# Run all libraries on x64 and arm64
./tests/run-alpine-tests.sh --arch all

# Run a specific library on x64
./tests/run-alpine-tests.sh --arch x64 --library libkmod --no-build-image

# Open the windows of the tests of sdl3 with X11 and with Wayland (it needs the packages xvfb and weston)
./tests/run-with-displays.sh dotnet test src/sdl3/XenoAtom.Interop.sdl3.Tests

# Check an application that uses the package of harfbuzz. On Windows, it runs in Git Bash.
./tests/run-harfbuzz-package-tests.sh linux-x64
```

## GitHub Actions

[.github/workflows/ci_test_alpine.yml](../.github/workflows/ci_test_alpine.yml) runs the exact same Alpine 3.25 test harness natively on:
- `ubuntu-24.04` (`x64`)
- `ubuntu-24.04-arm` (`arm64`)

It enables a virtual DRM kernel device (`vkms` or `vgem`) so `libdrm` and `libgbm` exercise real kernel DRM/KMS/GBM paths in CI as well as locally.

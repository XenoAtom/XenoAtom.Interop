#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"

ARCH="all"
LIBRARY="all"
CONFIGURATION="Release"
FILTER=""
RESULTS_DIR=""
SKIP_IMAGE_BUILD=0

usage() {
    cat <<EOF
Usage: $(basename "$0") [options]

Options:
  --arch <x64|arm64|all>        Target architecture (default: all)
  --library <name|all>          Library to test: common, musl, libdrm, libgbm, libkmod,
                                libgit2, sqlite, zlib, vulkan, libshaderc, harfbuzz, accesskit, sdl3, or all (default: all)
  --configuration <cfg>         Build configuration (default: Release)
  --filter <expr>               Optional dotnet test --filter expression
  --results-dir <dir>           Optional host directory to write TRX test results
  --no-build-image              Skip docker build if the test image already exists
  -h, --help                    Show this help
EOF
}

while [[ $# -gt 0 ]]; do
    case "$1" in
        --arch) ARCH="$2"; shift 2 ;;
        --library) LIBRARY="$2"; shift 2 ;;
        --configuration) CONFIGURATION="$2"; shift 2 ;;
        --filter) FILTER="$2"; shift 2 ;;
        --results-dir) RESULTS_DIR="$2"; shift 2 ;;
        --no-build-image) SKIP_IMAGE_BUILD=1; shift ;;
        -h|--help) usage; exit 0 ;;
        *) echo "Unknown option: $1" >&2; usage; exit 1 ;;
    esac
done

ensure_image() {
    local arch="$1"
    local platform="$2"
    local image="xenoatom-interop-alpine-test:${arch}"
    if [[ "$SKIP_IMAGE_BUILD" -eq 0 ]] || ! docker image inspect "$image" >/dev/null 2>&1; then
        echo "=== Building Docker image $image ($platform) ==="
        docker build --platform "$platform" -t "$image" -f "$REPO_ROOT/tests/alpine/Dockerfile" "$REPO_ROOT/tests/alpine"
    fi
}

run_for_arch() {
    local arch="$1"
    local platform=""
    case "$arch" in
        x64|amd64) arch="x64"; platform="linux/amd64" ;;
        arm64|aarch64) arch="arm64"; platform="linux/arm64" ;;
        *) echo "Unsupported arch: $arch" >&2; exit 1 ;;
    esac

    local image="xenoatom-interop-alpine-test:${arch}"
    ensure_image "$arch" "$platform"

    local target=""
    if [[ "$LIBRARY" == "all" ]]; then
        target="/repo/src/XenoAtom.Interop.slnx"
    else
        target="/repo/src/${LIBRARY}/XenoAtom.Interop.${LIBRARY}.Tests/XenoAtom.Interop.${LIBRARY}.Tests.csproj"
        if [[ ! -f "$REPO_ROOT/src/${LIBRARY}/XenoAtom.Interop.${LIBRARY}.Tests/XenoAtom.Interop.${LIBRARY}.Tests.csproj" ]]; then
            echo "Test project not found for library '$LIBRARY'" >&2
            exit 1
        fi
    fi

    local docker_args=(
        run --rm
        --platform "$platform"
        -v "${REPO_ROOT}:/repo:ro"
        -v "xenoatom-interop-nuget-cache:/root/.nuget/packages"
    )

    if [[ -d /dev/dri ]]; then
        echo "=== Passing through /dev/dri (XENOATOM_INTEROP_REQUIRE_DRI=1) ==="
        docker_args+=(--device /dev/dri -e XENOATOM_INTEROP_REQUIRE_DRI=1)
    fi

    local host_arch
    host_arch="$(uname -m)"

    if [[ "$arch" == "arm64" && ( "$host_arch" == "x86_64" || "$host_arch" == "amd64" ) ]]; then
        ensure_image "x64" "linux/amd64"
        local artifacts_dir
        artifacts_dir="$(mktemp -d)"
        trap 'rm -rf "$artifacts_dir"' RETURN

        echo "=== Building IL in native x64 Alpine container for arm64 execution (library=$LIBRARY) ==="
        docker run --rm --platform linux/amd64 \
            -v "${REPO_ROOT}:/repo:ro" \
            -v "${artifacts_dir}:/artifacts" \
            -v "xenoatom-interop-nuget-cache:/root/.nuget/packages" \
            "xenoatom-interop-alpine-test:x64" \
            bash -c "set -euo pipefail; dotnet build \"$target\" -c \"$CONFIGURATION\" -p:UseArtifactsOutput=true -p:ArtifactsPath=/artifacts -p:NETCoreSdkPortableRuntimeIdentifier=linux-musl-arm64 -p:UseSystemNativeLibraries=true -p:XenoAtomNoMinVer=true"

        local cfg_lower
        cfg_lower="$(echo "$CONFIGURATION" | tr '[:upper:]' '[:lower:]')"
        local dll_pattern=""
        if [[ "$LIBRARY" == "all" ]]; then
            dll_pattern="/artifacts/bin/XenoAtom.Interop.*.Tests/${cfg_lower}/XenoAtom.Interop.*.Tests.dll"
        else
            dll_pattern="/artifacts/bin/XenoAtom.Interop.${LIBRARY}.Tests/${cfg_lower}/XenoAtom.Interop.${LIBRARY}.Tests.dll"
        fi

        local vstest_cmd="dotnet vstest ${dll_pattern} --Logger:\"console;verbosity=normal\""
        if [[ -n "$FILTER" ]]; then
            vstest_cmd+=" --TestCaseFilter:\"$FILTER\""
        fi
        if [[ -n "$RESULTS_DIR" ]]; then
            mkdir -p "$RESULTS_DIR"
            local abs_results
            abs_results="$(cd "$RESULTS_DIR" && pwd)"
            docker_args+=(-v "${abs_results}:/results")
            vstest_cmd+=" --ResultsDirectory:/results --Logger:trx"
        else
            vstest_cmd+=" --ResultsDirectory:/tmp/TestResults"
        fi

        docker_args+=(-v "${artifacts_dir}:/artifacts")
        echo "=== Running Alpine 3.25 tests [$arch] library=$LIBRARY ==="
        docker "${docker_args[@]}" "$image" bash -c "set -euo pipefail; echo \"Kernel: \$(uname -a)\"; echo \"Alpine: \$(cat /etc/alpine-release)\"; echo \"dotnet: \$(dotnet --version)\"; ${vstest_cmd}"
        return
    fi

    local test_cmd="dotnet test \"$target\" -c \"$CONFIGURATION\" -p:UseArtifactsOutput=true -p:ArtifactsPath=/tmp/artifacts -p:UseSystemNativeLibraries=true -p:XenoAtomNoMinVer=true --logger \"console;verbosity=normal\""

    if [[ -n "$FILTER" ]]; then
        test_cmd+=" --filter \"$FILTER\""
    fi

    if [[ -n "$RESULTS_DIR" ]]; then
        mkdir -p "$RESULTS_DIR"
        local abs_results
        abs_results="$(cd "$RESULTS_DIR" && pwd)"
        docker_args+=(-v "${abs_results}:/results")
        test_cmd+=" --results-directory /results --logger \"trx\""
    else
        test_cmd+=" --results-directory /tmp/TestResults"
    fi

    echo "=== Running Alpine 3.25 tests [$arch] library=$LIBRARY ==="
    docker "${docker_args[@]}" "$image" bash -c "set -euo pipefail; echo \"Kernel: \$(uname -a)\"; echo \"Alpine: \$(cat /etc/alpine-release)\"; echo \"dotnet: \$(dotnet --version)\"; ${test_cmd}"
}

if [[ "$ARCH" == "all" ]]; then
    run_for_arch x64
    run_for_arch arm64
else
    run_for_arch "$ARCH"
fi

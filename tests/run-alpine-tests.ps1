<#
.SYNOPSIS
    Runs XenoAtom.Interop real-world tests inside Alpine Linux 3.25 Docker containers on x64 and/or arm64.

.EXAMPLE
    .\tests\run-alpine-tests.ps1 -Arch all
    .\tests\run-alpine-tests.ps1 -Arch arm64 -Library musl
    .\tests\run-alpine-tests.ps1 -Arch x64 -Library libdrm -SkipImageBuild
#>
[CmdletBinding()]
param(
    [ValidateSet("x64", "arm64", "all")]
    [string]$Arch = "all",

    [ValidateSet("all", "common", "musl", "libdrm", "libgbm", "libkmod", "libgit2", "sqlite", "zlib", "vulkan", "libshaderc", "harfbuzz", "accesskit", "sdl3")]
    [string]$Library = "all",

    [string]$Configuration = "Release",

    [string]$Filter = "",

    [string]$ResultsDir = "",

    [switch]$SkipImageBuild
)

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path

function Ensure-DriDevice {
    # Check if Docker Desktop's Linux VM already exposes /dev/dri; if not, try loading vgem via WSL2.
    $hasDri = $false
    docker run --rm --platform linux/amd64 --device /dev/dri alpine:3.25 test -d /dev/dri 2>$null | Out-Null
    if ($LASTEXITCODE -eq 0) {
        return $true
    }

    if ($IsWindows -or $env:OS -eq "Windows_NT") {
        $wslCmd = Get-Command wsl -ErrorAction SilentlyContinue
        if ($null -ne $wslCmd) {
            wsl -u root -- sh -c "modprobe vkms 2>/dev/null || modprobe vgem 2>/dev/null" 2>$null | Out-Null
            docker run --rm --platform linux/amd64 --device /dev/dri alpine:3.25 test -d /dev/dri 2>$null | Out-Null
            if ($LASTEXITCODE -eq 0) {
                $hasDri = $true
            }
        }
    }

    return $hasDri
}

function Ensure-DockerImage {
    param([string]$TargetArch)

    $platform = switch ($TargetArch) {
        "x64"   { "linux/amd64" }
        "arm64" { "linux/arm64" }
        default { throw "Unsupported arch: $TargetArch" }
    }

    $image = "xenoatom-interop-alpine-test:$TargetArch"
    $imageExists = $false
    docker image inspect $image 2>$null | Out-Null
    if ($LASTEXITCODE -eq 0) {
        $imageExists = $true
    }

    if (-not $SkipImageBuild -or -not $imageExists) {
        Write-Host "=== Building Docker image $image ($platform) ===" -ForegroundColor Cyan
        docker build --platform $platform -t $image -f (Join-Path $RepoRoot "tests\alpine\Dockerfile") (Join-Path $RepoRoot "tests\alpine")
        if ($LASTEXITCODE -ne 0) {
            throw "docker build failed for $TargetArch"
        }
    }

    return @{ Image = $image; Platform = $platform }
}

function Invoke-AlpineTests {
    param(
        [string]$TargetArch,
        [bool]$HasDri
    )

    $info = Ensure-DockerImage -TargetArch $TargetArch
    $image = $info.Image
    $platform = $info.Platform

    if ($Library -eq "all") {
        $target = "/repo/src/XenoAtom.Interop.slnx"
    }
    else {
        $target = "/repo/src/$Library/XenoAtom.Interop.$Library.Tests/XenoAtom.Interop.$Library.Tests.csproj"
    }

    $dockerArgs = @(
        "run", "--rm",
        "--platform", $platform,
        "-v", "${RepoRoot}:/repo:ro",
        "-v", "xenoatom-interop-nuget-cache:/root/.nuget/packages"
    )

    if ($HasDri) {
        Write-Host "=== Passing through /dev/dri (XENOATOM_INTEROP_REQUIRE_DRI=1) ===" -ForegroundColor Green
        $dockerArgs += @("--device", "/dev/dri", "-e", "XENOATOM_INTEROP_REQUIRE_DRI=1")
    }

    $resultsArgs = "--ResultsDirectory:/tmp/TestResults"
    $dotnetResultsArgs = "--results-directory /tmp/TestResults"
    if (-not [string]::IsNullOrWhiteSpace($ResultsDir)) {
        $archResults = Join-Path $ResultsDir $TargetArch
        New-Item -ItemType Directory -Force -Path $archResults | Out-Null
        $absResults = (Resolve-Path $archResults).Path
        $dockerArgs += @("-v", "${absResults}:/results")
        $resultsArgs = '--ResultsDirectory:/results --Logger:trx'
        $dotnetResultsArgs = '--results-directory /results --logger "trx"'
    }

    $hostArch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
    $useCrossBuild = ($TargetArch -eq "arm64" -and $hostArch -eq [System.Runtime.InteropServices.Architecture]::X64)

    if ($useCrossBuild) {
        # Build architecture-independent IL in the fast native x64 Alpine container, then execute under arm64 Alpine.
        $x64Info = Ensure-DockerImage -TargetArch "x64"
        $artifactsDir = Join-Path ([System.IO.Path]::GetTempPath()) ("xenoatom-interop-artifacts-" + [Guid]::NewGuid().ToString("N"))
        New-Item -ItemType Directory -Force -Path $artifactsDir | Out-Null
        try {
            Write-Host "=== Building IL in native x64 Alpine container for arm64 execution (library=$Library) ===" -ForegroundColor Cyan
            $buildCmd = "set -euo pipefail; dotnet build `"$target`" -c `"$Configuration`" -p:UseArtifactsOutput=true -p:ArtifactsPath=/artifacts -p:NETCoreSdkPortableRuntimeIdentifier=linux-musl-arm64 -p:UseSystemNativeLibraries=true -p:XenoAtomNoMinVer=true"
            & docker run --rm --platform $x64Info.Platform `
                -v "${RepoRoot}:/repo:ro" `
                -v "${artifactsDir}:/artifacts" `
                -v "xenoatom-interop-nuget-cache:/root/.nuget/packages" `
                $x64Info.Image bash -c $buildCmd
            if ($LASTEXITCODE -ne 0) {
                throw "Cross-build failed for library=$Library"
            }

            $cfgLower = $Configuration.ToLowerInvariant()
            $dllPattern = if ($Library -eq "all") {
                "/artifacts/bin/XenoAtom.Interop.*.Tests/$cfgLower/XenoAtom.Interop.*.Tests.dll"
            }
            else {
                "/artifacts/bin/XenoAtom.Interop.$Library.Tests/$cfgLower/XenoAtom.Interop.$Library.Tests.dll"
            }

            $vstestCmd = "dotnet vstest $dllPattern --Logger:`"console;verbosity=normal`" $resultsArgs"
            if (-not [string]::IsNullOrWhiteSpace($Filter)) {
                $escapedFilter = $Filter.Replace('"', '\"')
                $vstestCmd += " --TestCaseFilter:`"$escapedFilter`""
            }

            $dockerArgs += @("-v", "${artifactsDir}:/artifacts")
            $bashScript = "set -euo pipefail; echo `"Kernel: `$(uname -a)`"; echo `"Alpine: `$(cat /etc/alpine-release)`"; echo `"dotnet: `$(dotnet --version)`"; $vstestCmd"

            Write-Host "=== Running Alpine 3.25 tests [$TargetArch] library=$Library ===" -ForegroundColor Cyan
            & docker @dockerArgs $image bash -c $bashScript
            if ($LASTEXITCODE -ne 0) {
                throw "Tests failed on Alpine 3.25 ($TargetArch) for library=$Library"
            }
        }
        finally {
            Remove-Item -Recurse -Force $artifactsDir -ErrorAction SilentlyContinue
        }
    }
    else {
        $testCmd = "dotnet test `"$target`" -c `"$Configuration`" -p:UseArtifactsOutput=true -p:ArtifactsPath=/tmp/artifacts -p:UseSystemNativeLibraries=true -p:XenoAtomNoMinVer=true --logger `"console;verbosity=normal`" $dotnetResultsArgs"

        if (-not [string]::IsNullOrWhiteSpace($Filter)) {
            $escapedFilter = $Filter.Replace('"', '\"')
            $testCmd += " --filter `"$escapedFilter`""
        }

        $bashScript = "set -euo pipefail; echo `"Kernel: `$(uname -a)`"; echo `"Alpine: `$(cat /etc/alpine-release)`"; echo `"dotnet: `$(dotnet --version)`"; $testCmd"

        Write-Host "=== Running Alpine 3.25 tests [$TargetArch] library=$Library ===" -ForegroundColor Cyan
        & docker @dockerArgs $image bash -c $bashScript
        if ($LASTEXITCODE -ne 0) {
            throw "Tests failed on Alpine 3.25 ($TargetArch) for library=$Library"
        }
    }
}

$hasDri = Ensure-DriDevice
if (-not $hasDri) {
    Write-Warning "/dev/dri is not available; DRM/GBM device-dependent tests will run in non-device mode."
}

$archs = if ($Arch -eq "all") { @("x64", "arm64") } else { @($Arch) }
foreach ($a in $archs) {
    Invoke-AlpineTests -TargetArch $a -HasDri $hasDri
}

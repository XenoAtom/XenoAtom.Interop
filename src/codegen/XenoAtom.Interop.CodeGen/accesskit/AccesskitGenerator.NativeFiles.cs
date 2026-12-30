// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.IO;
using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen.accesskit;

/// <summary>
/// Copies the native binaries of the release to the package, with their licenses and their hashes, and builds the ones that the release doesn't have.
/// </summary>
partial class AccesskitGenerator
{
    /// <summary>
    /// The shared libraries of the release, for the runtime identifiers of .NET. .NET doesn't run on Linux x86.
    /// </summary>
    private static readonly (string RuntimeIdentifier, string Path)[] ReleaseFiles =
    [
        ("win-x64", "lib/windows/x86_64/msvc/shared/accesskit.dll"),
        ("win-x86", "lib/windows/x86/msvc/shared/accesskit.dll"),
        ("win-arm64", "lib/windows/arm64/msvc/shared/accesskit.dll"),
        ("osx-x64", "lib/macos/x86_64/shared/libaccesskit.dylib"),
        ("osx-arm64", "lib/macos/arm64/shared/libaccesskit.dylib"),
        ("linux-x64", "lib/linux/x86_64/shared/libaccesskit.so"),
    ];

    /// <summary>
    /// The shared libraries that the release doesn't have. They are built in Docker from the source of the release, with the version of Rust that built the release.
    /// </summary>
    /// <remarks>
    /// The containers are all for Arm64, also for the x64 library: the linker crashed in an emulated x64 container.
    /// </remarks>
    private static readonly (string RuntimeIdentifier, string Image, string Command)[] BuiltFiles =
    [
        // An image with an old glibc (2.24), because the file needs the versions of the functions that it finds there. Its own Rust is too old.
        ("linux-arm64", "rust:1.45.2-slim-stretch@sha256:552b4153ba23ac427ad35f67a4343c899dc15456feaa2eaec514be7e3c826329",
            $"rustup toolchain install 1.100.1 --profile minimal --no-self-update && rustup default 1.100.1 && {CargoBuild} --target aarch64-unknown-linux-gnu"),

        // The linker of Rust, with the shared libraries of Alpine for x64. The package libgcc doesn't have the name that a linker looks for.
        ("linux-musl-x64", MuslImage,
            "rustup target add x86_64-unknown-linux-musl"
            + " && apk add --no-cache --no-scripts --initdb --root /x64 --arch x86_64 --keys-dir /usr/share/apk/keys/x86_64 --repositories-file /etc/apk/repositories musl-dev libgcc"
            + " && ln -s libgcc_s.so.1 /x64/usr/lib/libgcc_s.so"
            + $" && RUSTFLAGS='{SharedMusl} -C linker=rust-lld -C link-self-contained=yes -L native=/x64/usr/lib' {CargoBuild} --target x86_64-unknown-linux-musl"),

        ("linux-musl-arm64", MuslImage, $"RUSTFLAGS='{SharedMusl}' {CargoBuild} --target aarch64-unknown-linux-musl"),
    ];

    private const string MuslImage = "rust:1.100.1-alpine3.25@sha256:1906bb6dd3d6de828a5b0707f06fb35c1f1de4e79c3bceb0193df54e7caa6d32";

    // Rust links musl statically if nothing else is said, and then it can't build a shared library
    private const string SharedMusl = "-C target-feature=-crt-static";

    // The debug information is nine tenths of the file, as in the release
    private const string CargoBuild = "CARGO_PROFILE_RELEASE_DEBUG=false CARGO_PROFILE_RELEASE_STRIP=symbols cargo build --release --locked";

    private static readonly string[] LicenseFiles = ["LICENSE-APACHE", "LICENSE-MIT", "LICENSE.chromium", "AUTHORS"];

    private async Task UpdateNativeFiles(string releaseFolder)
    {
        var release = Descriptor.Release!;
        var files = new NativeFiles(ProjectFolder, $"AccessKit {release.Version}", release.Archive);

        foreach (var (runtimeIdentifier, path) in ReleaseFiles)
        {
            if (runtimeIdentifier.StartsWith("linux", StringComparison.Ordinal))
            {
                // Nine tenths of this file are debug information
                var source = Path.Combine(releaseFolder, path);
                await files.Make(runtimeIdentifier, Path.GetFileName(path), $"  from    {path}\n  release {await NativeFiles.GetSha256(source)}\n", $", after {StripCommand}",
                    destination => RemoveDebugInformation(source, destination));
            }
            else
            {
                await files.Copy(runtimeIdentifier, releaseFolder, path);
            }
        }

        var nativeSource = release.Source!;
        string? sourceArchive = null;
        foreach (var (runtimeIdentifier, image, command) in BuiltFiles)
        {
            var origin = $"  built   by XenoAtom.Interop, the release has no file for this system\n  source  {nativeSource.Url}, tag {nativeSource.Tag}, commit {nativeSource.Commit}\n  image   {image}, linux/arm64\n  command {command}\n";
            await files.Make(runtimeIdentifier, "libaccesskit.so", origin, string.Empty, async destination =>
            {
                sourceArchive ??= await nativeSource.Download(release.GetCacheFolder(LibName));
                Console.WriteLine($"Building {runtimeIdentifier} with Docker");
                await Docker.Run("linux/arm64", image, $"mkdir /build && cd /build && tar x && {{ {command}; }} >&2 && cat target/*/release/libaccesskit.so", sourceArchive, destination);
            });
        }

        files.CopyLicenses(releaseFolder, LicenseFiles);
        await files.Save();
    }

    private const string StripCommand = "strip --strip-unneeded";

    private static Task RemoveDebugInformation(string source, string destination)
    {
        Console.WriteLine($"Removing the debug information of {source} with Docker");
        return Docker.Run("linux/amd64", "alpine:3.25", $"cat > /tmp/input && apk add --no-cache binutils >&2 && {StripCommand} -o /tmp/output /tmp/input && cat /tmp/output", source, destination);
    }
}

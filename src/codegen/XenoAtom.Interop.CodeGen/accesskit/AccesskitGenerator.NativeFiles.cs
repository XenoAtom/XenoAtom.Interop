// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen.accesskit;

/// <summary>
/// Copies the native binaries of the release to the package, with their licenses and their hashes, and builds the ones that the release doesn't have.
/// </summary>
partial class AccesskitGenerator
{
    private const string HashesFileName = "native-files.txt";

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

    private string ProjectFolder => Path.Combine(LibraryFolder, ManagedPackageName);

    private async Task UpdateNativeFiles(string releaseFolder)
    {
        Directory.CreateDirectory(ProjectFolder);
        var hashesFile = Path.Combine(ProjectFolder, HashesFileName);
        var previousHashes = File.Exists(hashesFile) ? await File.ReadAllTextAsync(hashesFile) : string.Empty;

        var release = Descriptor.Release!;
        var hashes = new StringBuilder();
        hashes.Append($"The native files of AccessKit {release.Version}. The generator of XenoAtom.Interop writes this file.\n\n");
        hashes.Append($"{release.Url}\nSHA-256 {release.Sha256}\n");

        foreach (var (runtimeIdentifier, path) in ReleaseFiles)
        {
            var source = Path.Combine(releaseFolder, path);
            var (destination, title) = GetDestination(runtimeIdentifier, Path.GetFileName(path));
            var entry = $"{title}  from    {path}\n  release {await NativeRelease.GetSha256(source)}\n";

            if (runtimeIdentifier.StartsWith("linux", StringComparison.Ordinal))
            {
                // Nine tenths of this file are debug information. It is only removed again when the file of the release is another one, because this needs Docker.
                if (!File.Exists(destination) || !previousHashes.Contains($"{entry}  package {await NativeRelease.GetSha256(destination)}, after {StripCommand}\n", StringComparison.Ordinal))
                {
                    await RemoveDebugInformation(source, destination);
                }
                hashes.Append($"{entry}  package {await NativeRelease.GetSha256(destination)}, after {StripCommand}\n");
            }
            else
            {
                File.Copy(source, destination, true);
                hashes.Append($"{entry}  package the same\n");
            }
        }

        string? sourceArchive = null;
        foreach (var (runtimeIdentifier, image, command) in BuiltFiles)
        {
            var (destination, title) = GetDestination(runtimeIdentifier, "libaccesskit.so");
            var entry = $"{title}  built   by XenoAtom.Interop, the release has no file for this system\n  source  {release.SourceUrl}, tag {release.Version}, commit {release.SourceCommit}\n  image   {image}, linux/arm64\n  command {command}\n";

            // It is only built again when something of this entry has changed
            if (!File.Exists(destination) || !previousHashes.Contains($"{entry}  package {await NativeRelease.GetSha256(destination)}\n", StringComparison.Ordinal))
            {
                sourceArchive ??= await release.DownloadSource(LibName);
                Console.WriteLine($"Building {runtimeIdentifier} with Docker");
                await RunDocker("linux/arm64", image, $"mkdir /build && cd /build && tar x && {{ {command}; }} >&2 && cat target/*/release/libaccesskit.so", sourceArchive, destination);
            }
            hashes.Append($"{entry}  package {await NativeRelease.GetSha256(destination)}\n");
        }

        var licensesFolder = Path.Combine(ProjectFolder, "licenses");
        Directory.CreateDirectory(licensesFolder);
        foreach (var licenseFile in LicenseFiles)
        {
            File.Copy(Path.Combine(releaseFolder, licenseFile), Path.Combine(licensesFolder, licenseFile), true);
        }

        await File.WriteAllTextAsync(hashesFile, hashes.ToString());
        return;

        (string Destination, string Title) GetDestination(string runtimeIdentifier, string fileName)
        {
            var folder = Path.Combine(ProjectFolder, "runtimes", runtimeIdentifier, "native");
            Directory.CreateDirectory(folder);
            return (Path.Combine(folder, fileName), $"\nruntimes/{runtimeIdentifier}/native/{fileName}\n");
        }
    }

    private const string StripCommand = "strip --strip-unneeded";

    private static Task RemoveDebugInformation(string source, string destination)
    {
        Console.WriteLine($"Removing the debug information of {source} with Docker");
        return RunDocker("linux/amd64", "alpine:3.25", $"cat > /tmp/input && apk add --no-cache binutils >&2 && {StripCommand} -o /tmp/output /tmp/input && cat /tmp/output", source, destination);
    }

    /// <summary>
    /// Runs a script in a new container. The files are its standard input and output: Docker doesn't see all folders of the computer.
    /// </summary>
    private static async Task RunDocker(string platform, string image, string script, string source, string destination)
    {
        var startInfo = new ProcessStartInfo("docker", ["run", "--rm", "-i", "--platform", platform, image, "sh", "-c", script]) { RedirectStandardInput = true, RedirectStandardOutput = true };
        using var process = Process.Start(startInfo)!;
        await using (var output = File.Create(destination))
        {
            var copy = process.StandardOutput.BaseStream.CopyToAsync(output);
            await using (var input = File.OpenRead(source))
            {
                await input.CopyToAsync(process.StandardInput.BaseStream);
            }
            process.StandardInput.Close();
            await copy;
        }

        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            File.Delete(destination);
            throw new InvalidOperationException($"Docker failed with the exit code {process.ExitCode}");
        }
    }
}

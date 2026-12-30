// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen.accesskit;

/// <summary>
/// Copies the native binaries of the release to the package, with their licenses and their hashes.
/// </summary>
partial class AccesskitGenerator
{
    private const string HashesFileName = "native-files.txt";

    /// <summary>
    /// The shared library for each runtime identifier of .NET. The release has none for Linux on Arm, and .NET doesn't run on Linux x86.
    /// </summary>
    private static readonly (string RuntimeIdentifier, string Path)[] NativeFiles =
    [
        ("win-x64", "lib/windows/x86_64/msvc/shared/accesskit.dll"),
        ("win-x86", "lib/windows/x86/msvc/shared/accesskit.dll"),
        ("win-arm64", "lib/windows/arm64/msvc/shared/accesskit.dll"),
        ("osx-x64", "lib/macos/x86_64/shared/libaccesskit.dylib"),
        ("osx-arm64", "lib/macos/arm64/shared/libaccesskit.dylib"),
        ("linux-x64", "lib/linux/x86_64/shared/libaccesskit.so"),
    ];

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

        foreach (var (runtimeIdentifier, path) in NativeFiles)
        {
            var source = Path.Combine(releaseFolder, path);
            var destination = Path.Combine(ProjectFolder, "runtimes", runtimeIdentifier, "native", Path.GetFileName(path));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            var official = await NativeRelease.GetSha256(source);
            var entry = $"\n{Path.GetRelativePath(ProjectFolder, destination).Replace('\\', '/')}\n  from    {path}\n  release {official}\n";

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

        var licensesFolder = Path.Combine(ProjectFolder, "licenses");
        Directory.CreateDirectory(licensesFolder);
        foreach (var licenseFile in LicenseFiles)
        {
            File.Copy(Path.Combine(releaseFolder, licenseFile), Path.Combine(licensesFolder, licenseFile), true);
        }

        await File.WriteAllTextAsync(hashesFile, hashes.ToString());
    }

    private const string StripCommand = "strip --strip-unneeded";

    private static async Task RemoveDebugInformation(string source, string destination)
    {
        // The file goes through the standard input and output: Docker doesn't see all folders of the computer
        Console.WriteLine($"Removing the debug information of {source} with Docker");
        var startInfo = new ProcessStartInfo("docker") { RedirectStandardInput = true, RedirectStandardOutput = true };
        foreach (var argument in (IEnumerable<string>)
                 [
                     "run", "--rm", "-i", "--platform", "linux/amd64", "alpine:3.25", "sh", "-c",
                     $"cat > /tmp/input && apk add --no-cache binutils >&2 && {StripCommand} -o /tmp/output /tmp/input && cat /tmp/output"
                 ])
        {
            startInfo.ArgumentList.Add(argument);
        }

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

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen.sdl3;

/// <summary>
/// Copies the native binaries of the release to the package, with their license and their hashes. The release has none for Linux: they are built
/// from its source for the systems with glibc, and come from the package of Alpine Linux for the ones with musl.
/// </summary>
partial class Sdl3Generator
{
    private static readonly (string RuntimeIdentifier, string Path)[] WindowsFiles =
    [
        ("win-x64", "lib/x64/SDL3.dll"),
        ("win-x86", "lib/x86/SDL3.dll"),
        ("win-arm64", "lib/arm64/SDL3.dll"),
    ];

    /// <summary>
    /// The parts of the universal file for macOS: an application only needs one of them.
    /// </summary>
    private static readonly (string RuntimeIdentifier, string Architecture)[] MacFiles =
    [
        ("osx-x64", "x86_64"),
        ("osx-arm64", "arm64"),
    ];

    /// <summary>
    /// The files for glibc, built by the script build-linux.sh. They can't need a newer glibc than the one of the image: 2.28, as in RHEL 8, the
    /// oldest system that .NET supports. The readme has the version that they really need.
    /// </summary>
    private static readonly (string RuntimeIdentifier, string Platform)[] BuiltFiles =
    [
        ("linux-x64", "linux/amd64"),
        ("linux-arm64", "linux/arm64"),
    ];

    private const string BuildImage = "almalinux:8@sha256:768bedc30fe0a536adb0a65d2eddb7caad364e514fbddd0ae9e026975f590342";

    private const string BuildScript = "build-linux.sh";

    private const string LinuxFileName = "libSDL3.so";

    private const string MacUniversalFile = "SDL3.xcframework/macos-arm64_x86_64/SDL3.framework/Versions/A/SDL3";

    private async Task UpdateNativeFiles(string releaseFolder)
    {
        var release = Descriptor.Release!;
        var diskImage = release.MacDiskImage!;
        var files = new NativeFiles(ProjectFolder, $"SDL {release.Version}", release.Archive, diskImage);

        foreach (var (runtimeIdentifier, path) in WindowsFiles)
        {
            await files.Copy(runtimeIdentifier, releaseFolder, path);
        }

        string? universalFile = null;
        foreach (var (runtimeIdentifier, architecture) in MacFiles)
        {
            await files.Make(runtimeIdentifier, "libSDL3.dylib", $"  from    {MacUniversalFile}\n", $", the part for {architecture} of this universal file", async destination =>
            {
                var cacheFolder = release.GetCacheFolder(LibName);
                universalFile ??= await MacBinary.ExtractFromDiskImage(await diskImage.Download(cacheFolder), "SDL3", MacUniversalFile, cacheFolder);
                MacBinary.ExtractArchitecture(universalFile, architecture, destination);
            });
        }

        // The same text on all systems
        var script = (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, LibName, BuildScript))).ReplaceLineEndings("\n");
        var sourceArchive = release.SourceArchive!;
        var source = new Lazy<Task<string>>(() => sourceArchive.Download(release.GetCacheFolder(LibName)));
        // At the same time: the one for the other processor is emulated, and slow
        await Task.WhenAll(BuiltFiles.Select(file =>
        {
            var (runtimeIdentifier, platform) = file;
            var origin = $"  built   by XenoAtom.Interop, the release has no file for this system\n  source  {sourceArchive.Url}\n  SHA-256 {sourceArchive.Sha256}\n  image   {BuildImage}, {platform}\n  script  {BuildScript}, SHA-256 {NativeFiles.GetSha256OfText(script)}\n";
            return files.Make(runtimeIdentifier, LinuxFileName, origin, string.Empty, async destination =>
            {
                Console.WriteLine($"Building {runtimeIdentifier} with Docker");
                await Docker.Run(platform, BuildImage, script, await source.Value, destination);
            });
        }));

        // 3.4.22 is libSDL3.so.0.4.22. The package is not downloaded again for the file that is already there: Alpine Linux may have deleted it.
        var alpineFile = $"usr/lib/libSDL3.so.0.{release.Version[(release.Version.IndexOf('.') + 1)..]}";
        foreach (var (runtimeIdentifier, package) in release.AlpinePackages)
        {
            var origin = $"  from    {package.Url}\n  SHA-256 {package.Sha256}\n  file    {alpineFile}\n";
            await files.Make(runtimeIdentifier, LinuxFileName, origin, ", the same file with another name", async destination =>
                ExtractFile(await package.Download(Directory.CreateDirectory(Path.Combine(release.GetCacheFolder(LibName), runtimeIdentifier)).FullName), alpineFile, destination));
        }

        files.CopyLicenses(releaseFolder, "LICENSE.txt");
        await files.Save();
        await UpdateNotices();
    }

    private static void ExtractFile(string archive, string path, string destination)
    {
        using var stream = new GZipStream(File.OpenRead(archive), CompressionMode.Decompress);
        using var reader = new TarReader(stream);
        while (reader.GetNextEntry() is { } entry)
        {
            if (entry.Name == path)
            {
                entry.ExtractToFile(destination, true);
                return;
            }
        }
        throw new FileNotFoundException($"{archive} doesn't have the file {path}");
    }
}

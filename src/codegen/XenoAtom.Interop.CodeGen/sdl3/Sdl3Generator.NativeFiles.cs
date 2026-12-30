// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen.sdl3;

/// <summary>
/// Copies the native binaries of the release to the package, with their license and their hashes.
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

        files.CopyLicenses(releaseFolder, "LICENSE.txt");
        await files.Save();
    }
}

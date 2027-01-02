// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen.harfbuzz;

/// <summary>
/// Builds the native binaries from the source of the release, with the script build.sh: a shared library for each system, and a static one that
/// NativeAOT links into an executable.
/// </summary>
partial class HarfbuzzGenerator
{
    /// <summary>
    /// The name of the files. It is not harfbuzz: the library of the system, or the one of another package, can then be in the same process or in
    /// the same folder, and is never taken for this one.
    /// </summary>
    private const string NativeName = "xenoatom_harfbuzz";

    private const string BuildScript = "build.sh";

    private const string BuildPlatform = "linux/amd64";

    private const string AlmaLinuxImage = "almalinux:8@sha256:768bedc30fe0a536adb0a65d2eddb7caad364e514fbddd0ae9e026975f590342";

    private const string AlpineImage = "alpine:3.25@sha256:deacde40308b959536d03736c06b3d40e090189155a25fe244ec5c606cf9dc2e";

    /// <summary>
    /// The targets of the script, with the container that it runs in, or <c>null</c> for macOS. Both processors are built in the same container.
    /// </summary>
    /// <remarks>
    /// The files for glibc can't need a newer one than the one of the image: 2.28, as in RHEL 8. The readme has the version that they really need.
    /// </remarks>
    private static readonly (string Target, string? Image, string[] RuntimeIdentifiers, string SharedLibrary, string StaticLibrary)[] Builds =
    [
        ("windows", AlmaLinuxImage, ["win-x64", "win-x86", "win-arm64"], $"{NativeName}.dll", $"{NativeName}.lib"),
        ("macos", null, ["osx-x64", "osx-arm64"], $"lib{NativeName}.dylib", $"lib{NativeName}.a"),
        ("gnu", AlmaLinuxImage, ["linux-x64", "linux-arm64"], $"lib{NativeName}.so", $"lib{NativeName}.a"),
        ("musl", AlpineImage, ["linux-musl-x64", "linux-musl-arm64"], $"lib{NativeName}.so", $"lib{NativeName}.a"),
    ];

    /// <summary>
    /// The headers and the libraries of Visual C++ and of Windows, from Microsoft. This is the oldest Visual C++ that its installer still has: the
    /// static library then needs nothing that the Visual C++ of an application doesn't have.
    /// </summary>
    private static readonly NativeArchive[] WindowsArchives =
    [
        new($"{VisualCppUrl}/c51ff9c5a79fd66c2c959bba2408468dd50ca43cf87093de2864fe00a64c15bb/Microsoft.VC.14.29.16.11.CRT.Headers.base.vsix", "c51ff9c5a79fd66c2c959bba2408468dd50ca43cf87093de2864fe00a64c15bb"),
        new($"{VisualCppUrl}/7646c88f3762c66e9520e0e229968420b28d24a9ebc478357817468310d31d96/Microsoft.VC.14.29.16.11.CRT.x64.Desktop.base.vsix", "7646c88f3762c66e9520e0e229968420b28d24a9ebc478357817468310d31d96"),
        new($"{VisualCppUrl}/766bb3ddefffb84aba88396ce6b6e823a933987951457b9fcaaca9ddaecd2d0c/Microsoft.VC.14.29.16.11.CRT.x86.Desktop.base.vsix", "766bb3ddefffb84aba88396ce6b6e823a933987951457b9fcaaca9ddaecd2d0c"),
        new($"{VisualCppUrl}/6626cc8378eec97fd99dc5a6bfec31222fcdfeb15ce25741c1b7a5cb31934331/Microsoft.VC.14.29.16.11.CRT.ARM64.Desktop.base.vsix", "6626cc8378eec97fd99dc5a6bfec31222fcdfeb15ce25741c1b7a5cb31934331"),
        new($"{NuGetUrl}/microsoft.windows.sdk.cpp/10.0.20348.19/microsoft.windows.sdk.cpp.10.0.20348.19.nupkg", "51543657aadc44cae022869fc74ffca57352bf8567b685448aab72f7902c8226"),
        new($"{NuGetUrl}/microsoft.windows.sdk.cpp.x64/10.0.20348.19/microsoft.windows.sdk.cpp.x64.10.0.20348.19.nupkg", "d8f6cc9740fb11d9ff656ca07951e42180c017d2cd45b3403caec1da36b28755"),
        new($"{NuGetUrl}/microsoft.windows.sdk.cpp.x86/10.0.20348.19/microsoft.windows.sdk.cpp.x86.10.0.20348.19.nupkg", "d1843529402f0a4e93247619b4d7c46809cab2d15afeb399b01dbdf964a5591f"),
        new($"{NuGetUrl}/microsoft.windows.sdk.cpp.arm64/10.0.20348.19/microsoft.windows.sdk.cpp.arm64.10.0.20348.19.nupkg", "726e573ff189c4218d75fe26e8fd282af3b49f8552816c3a31a4a99249fb13e7"),
    ];

    private const string VisualCppUrl = "https://download.visualstudio.microsoft.com/download/pr/8497e528-d106-4143-95eb-3deb1b2f4851";

    private const string NuGetUrl = "https://api.nuget.org/v3-flatcontainer";

    private async Task UpdateNativeFiles()
    {
        var release = Descriptor.Release!;
        var releaseFolder = await ExtractRelease();
        var files = new NativeFiles(ProjectFolder, $"HarfBuzz {release.Version}", [release.Archive, .. WindowsArchives]);

        // The same text on all systems
        var script = (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, LibName, BuildScript))).ReplaceLineEndings("\n");
        var scriptHash = NativeFiles.GetSha256OfText(script);

        await Task.WhenAll(Builds.Select(build =>
        {
            NativeArchive[] archives = build.Target == "windows" ? [release.Archive, .. WindowsArchives] : [release.Archive];
            var origin = $"  built   by XenoAtom.Interop\n{string.Concat(archives.Select(x => $"  source  {x.FileName}, SHA-256 {x.Sha256}\n"))}  on      {(build.Image is null ? "macOS, with Xcode" : $"{build.Image}, {BuildPlatform}")}\n  script  {BuildScript} for {build.Target}, SHA-256 {scriptHash}\n";
            var paths = build.RuntimeIdentifiers.SelectMany(x => new[] { $"{x}/native/{build.SharedLibrary}", $"{x}/static/{build.StaticLibrary}" });
            return files.MakeAll(paths, origin, folder => Build(build.Target, build.Image, script, archives, folder));
        }));

        files.CopyLicenses(releaseFolder, "COPYING");
        await files.Save();
        await UpdateNotices(releaseFolder);
    }

    /// <summary>
    /// Runs the script for one target. Its input and its output are tar files.
    /// </summary>
    private async Task Build(string target, string? image, string script, IEnumerable<NativeArchive> archives, string folder)
    {
        Console.WriteLine($"Building {LibName} for {target}");
        var cacheFolder = Descriptor.Release!.GetCacheFolder(LibName);
        var input = Path.Combine(cacheFolder, $"{target}-in.tar");
        var output = Path.Combine(cacheFolder, $"{target}-out.tar");
        await using (var writer = new TarWriter(File.Create(input)))
        {
            foreach (var archive in archives)
            {
                await writer.WriteEntryAsync(await archive.Download(cacheFolder), archive.FileName);
            }
        }

        script = $"TARGET={target}\n{script}";
        await (image is null ? MacBinary.RunScript(script, input, output) : Docker.Run(BuildPlatform, image, script, input, output));
        await TarFile.ExtractToDirectoryAsync(output, folder, true);
        File.Delete(input);
        File.Delete(output);
    }
}

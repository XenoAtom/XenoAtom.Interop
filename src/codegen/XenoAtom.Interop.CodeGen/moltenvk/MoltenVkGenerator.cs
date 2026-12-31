// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Formats.Tar;
using System.IO;
using System.Threading.Tasks;
using CppAst.CodeGen.CSharp;

namespace XenoAtom.Interop.CodeGen.moltenvk;

internal partial class MoltenVkGenerator(LibDescriptor descriptor) : GeneratorBase(descriptor)
{
    private const string Library = "MoltenVK/MoltenVK/dynamic/dylib/macOS/libMoltenVK.dylib";

    protected override async Task<CSharpCompilation?> Generate()
    {
        var release = Descriptor.Release!;
        var archive = await release.Archive.Download(release.GetCacheFolder(LibName));
        var files = new NativeFiles(ProjectFolder, $"MoltenVK {release.Version}", release.Archive);

        // Only extract these two files. The archive also has symlinks, headers and static libraries.
        var folder = Directory.CreateTempSubdirectory("moltenvk-");
        try
        {
            await using var reader = new TarReader(File.OpenRead(archive));
            while (await reader.GetNextEntryAsync() is { } entry)
            {
                if (entry.Name is Library or "MoltenVK/LICENSE")
                {
                    await entry.ExtractToFileAsync(Path.Combine(folder.FullName, Path.GetFileName(entry.Name)), false);
                }
            }

            files.CopyLicenses(folder.FullName, "LICENSE");
            var universal = Path.Combine(folder.FullName, Path.GetFileName(Library));
            var origin = $"  from    {Library}\n  release {await NativeFiles.GetSha256(universal)}\n";
            await Make("osx-arm64", "arm64");
            await Make("osx-x64", "x86_64");
            await files.Save();
            await UpdateNotices();

            Task Make(string rid, string architecture) =>
                files.Make(rid, Path.GetFileName(Library), origin, $", the part for {architecture} of this universal file",
                    destination => MacBinary.ExtractSignedArchitecture(universal, architecture, destination));
        }
        finally
        {
            folder.Delete(true);
        }

        return null;
    }
}

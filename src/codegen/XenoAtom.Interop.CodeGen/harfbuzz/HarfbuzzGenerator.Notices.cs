// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen.harfbuzz;

/// <summary>
/// Writes the notices of the work of others that is in the source of HarfBuzz, and so in its native files.
/// </summary>
partial class HarfbuzzGenerator
{
    private const string AllSystems = "Windows, macOS, Linux";

    /// <summary>
    /// The license of the Unicode data: the source of HarfBuzz doesn't have it.
    /// </summary>
    private const string UnicodeLicenseUrl = "https://www.unicode.org/license.txt";

    /// <summary>
    /// The source files with a notice of their own, and a text in the comment with this notice.
    /// </summary>
    private static readonly (string Name, string License, string File, string Text)[] Parts =
    [
        ("Unicode functions of Grigori Goronzy", "ISC", "hb-ucd.cc", "Grigori Goronzy"),
        ("fasthash of Zilong Tan", "MIT", "hb-algs.hh", "Zilong Tan"),
    ];

    /// <summary>
    /// Files that are not in the native files of the package: the other libraries of HarfBuzz.
    /// </summary>
    private static readonly string[] UnusedFiles = ["hb-gpu", "hb-raster", "hb-subset", "hb-vector"];

    /// <summary>
    /// What a license says that is not the one of HarfBuzz.
    /// </summary>
    private static readonly string[] SignsOfNotices = ["Permission is hereby granted, free", "Permission to use, copy", "Redistribution and use", "Apache License"];

    private async Task UpdateNotices(string releaseFolder)
    {
        var release = Descriptor.Release!;
        var notices = new ThirdPartyNotices(ProjectFolder, $"HarfBuzz {release.Version}", $"  source  {release.Archive.Url}\n  SHA-256 {release.Archive.Sha256}");
        if (notices.IsCurrent)
        {
            return;
        }

        var sourceFolder = Path.Combine(releaseFolder, "src");
        var unknown = Directory.EnumerateFiles(sourceFolder, "*", SearchOption.AllDirectories)
            .Where(x => Path.GetExtension(x) is ".cc" or ".hh" or ".h")
            .Select(x => (Name: Path.GetRelativePath(sourceFolder, x).Replace('\\', '/'), Text: File.ReadAllText(x)))
            .Where(x => SignsOfNotices.Any(sign => x.Text.Contains(sign, StringComparison.OrdinalIgnoreCase)) && !Parts.Any(part => part.File == x.Name) && !UnusedFiles.Any(x.Name.StartsWith))
            .Select(x => x.Name)
            .ToList();
        if (unknown.Count > 0)
        {
            throw new InvalidOperationException($"HarfBuzz has files with a license of their own that are not in the list of {nameof(Parts)}: {string.Join(", ", unknown)}");
        }

        var unicodeLicense = await ThirdPartyNotices.Download(UnicodeLicenseUrl) ?? throw new InvalidOperationException($"{UnicodeLicenseUrl} doesn't exist");
        await notices.Save(Parts
            .Select(x => new ThirdPartyPart(x.Name, x.License, AllSystems, $"src/{x.File} in the source of HarfBuzz", ThirdPartyNotices.GetComment(File.ReadAllText(Path.Combine(sourceFolder, x.File)), x.Text)))
            .Append(new("Data of Microsoft for the Universal Shaping Engine", "MIT", AllSystems, "src/ms-use/ in the source of HarfBuzz", File.ReadAllText(Path.Combine(sourceFolder, "ms-use", "COPYING"))))
            .Append(new("Data of Unicode", "Unicode-3.0", AllSystems, "https://www.unicode.org/Public/, for the tables in the source of HarfBuzz", unicodeLicense)));
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen.moltenvk;

/// <summary>
/// Writes the notices of the libraries that are compiled into MoltenVK.
/// </summary>
partial class MoltenVkGenerator
{
    /// <summary>
    /// The libraries, with the name of the file in which MoltenVK has their commit. It has two more, which only its tests and its samples use: Volk and Vulkan-Tools.
    /// </summary>
    private static readonly (string Name, string Repository, string License, string[] Files)[] Parts =
    [
        ("SPIRV-Cross", "KhronosGroup/SPIRV-Cross", "Apache-2.0", ["LICENSE"]),
        ("SPIRV-Tools", "KhronosGroup/SPIRV-Tools", "Apache-2.0", ["LICENSE"]),
        ("SPIRV-Headers", "KhronosGroup/SPIRV-Headers", "MIT", ["LICENSE"]),
        ("Vulkan-Headers", "KhronosGroup/Vulkan-Headers", "Apache-2.0 OR MIT", ["LICENSE.md", "LICENSES/Apache-2.0.txt", "LICENSES/MIT.txt"]),
        ("cereal", "USCiLab/cereal", "BSD-3-Clause", ["LICENSE"]),
    ];

    private async Task UpdateNotices()
    {
        var version = Descriptor.Release!.Version;
        var revisions = $"https://raw.githubusercontent.com/KhronosGroup/MoltenVK/v{version}/ExternalRevisions";
        var notices = new ThirdPartyNotices(ProjectFolder, $"MoltenVK {version}", $"  source  https://github.com/KhronosGroup/MoltenVK/tree/v{version}/ExternalRevisions");
        if (notices.IsCurrent)
        {
            return;
        }

        var parts = new List<ThirdPartyPart>();
        foreach (var (name, repository, license, files) in Parts)
        {
            var commit = (await Download($"{revisions}/{name}_repo_revision")).Trim();
            var texts = new List<string>();
            foreach (var file in files)
            {
                texts.Add(await Download($"https://raw.githubusercontent.com/{repository}/{commit}/{file}"));
            }
            parts.Add(new(name, license, "macOS", $"https://github.com/{repository}/tree/{commit}", texts));
        }
        await notices.Save(parts);
    }

    private static async Task<string> Download(string url) => await ThirdPartyNotices.Download(url) ?? throw new InvalidOperationException($"There is no file {url}");
}

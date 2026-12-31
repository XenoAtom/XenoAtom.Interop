// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen.sdl3;

/// <summary>
/// Writes the notices of the work of others that is in the source of SDL, and so in its native files.
/// </summary>
partial class Sdl3Generator
{
    private const string AllSystems = "Windows, macOS, Linux";

    private const string WaylandProtocols = "wayland-protocols/";

    /// <summary>
    /// The parts, with the file that has the notice. For a source file, the text is in the comment with the notice. The folder has the other files with the same notice.
    /// </summary>
    private static readonly (string Name, string License, string Systems, string File, string? Text, string? Folder)[] Parts =
    [
        ("HIDAPI", "BSD-3-Clause", AllSystems, "src/hidapi/LICENSE-bsd.txt", null, "src/hidapi/"),
        ("yuv2rgb", "BSD-3-Clause", AllSystems, "src/video/yuv2rgb/LICENSE", null, "src/video/yuv2rgb/"),
        ("FreeBSD msun", "SunPro", AllSystems, "src/libm/e_atan2.c", "Sun Microsystems", "src/libm/"),
        ("stb_image", "MIT OR Unlicense", AllSystems, "src/video/stb_image.h", "ALTERNATIVE A - MIT License", null),
        ("miniz", "Unlicense", AllSystems, "src/video/miniz.h", "This is free and unencumbered software", null),
        ("qsort of Gareth McCaughan", "Zlib", AllSystems, "src/stdlib/SDL_qsort.c", "Copyright (c) 1998-2021 Gareth McCaughan", null),
        ("SDL_gfx", "Zlib", AllSystems, "src/video/SDL_rotate.c", "Andreas Schiffler", null),
        ("Khronos headers of EGL and OpenGL ES", "MIT", AllSystems, "include/SDL3/SDL_opengles2_khrplatform.h", "The Khronos Group Inc.", "src/video/khronos/"),
        ("xdg-user-dirs", "MIT", "Linux", "src/filesystem/unix/SDL_sysfilesystem.c", "Red Hat, Inc.", null),
        ("imKStoUCS of X.Org", "MIT", "Linux", "src/events/imKStoUCS.c", "Jamey Sharp", "src/events/imKStoUCS."),
        ("EDID parser of Red Hat", "MIT", "Linux", "src/video/x11/edid-parse.c", "Red Hat, Inc.", "src/video/x11/edid"),
        ("XSETTINGS client of Red Hat", "HPND-sell-variant", "Linux", "src/video/x11/xsettings-client.c", "Red Hat, Inc.", "src/video/x11/xsettings-client."),
    ];

    /// <summary>
    /// Files that are not in the native files of the package: other systems, and a driver that is off.
    /// </summary>
    private static readonly string[] UnusedFolders = ["src/video/openvr/", "src/video/android/", "src/video/haiku/", "src/video/qnx/", "src/main/psp/"];

    /// <summary>
    /// What a license says that has to go with a native file. The other files have the license of SDL, or are in the public domain.
    /// </summary>
    private static readonly string[] SignsOfNotices = ["Permission is hereby granted", "Permission to use, copy", "Redistribution and use"];

    private async Task UpdateNotices()
    {
        var release = Descriptor.Release!;
        var source = release.SourceArchive!;
        var files = await ReadSource(await source.Download(release.GetCacheFolder(LibName)));

        var known = Parts.SelectMany(x => new[] { x.File, x.Folder ?? x.File }).Concat(UnusedFolders).ToArray();
        var unknown = files.Where(x => x.Key.StartsWith("src/", StringComparison.Ordinal) && SignsOfNotices.Any(sign => x.Value.Contains(sign, StringComparison.OrdinalIgnoreCase)) && !known.Any(x.Key.StartsWith)).Select(x => x.Key).ToList();
        if (unknown.Count > 0)
        {
            throw new InvalidOperationException($"SDL has files with a license of their own that are not in the list of {nameof(Parts)}: {string.Join(", ", unknown)}");
        }

        var parts = Parts.Select(x => new ThirdPartyPart(x.Name, x.License, x.Systems, $"{(x.Folder?.EndsWith('/') == true ? x.Folder : x.File)} in the source of SDL", x.Text is null ? files[x.File] : ThirdPartyNotices.GetComment(files[x.File], x.Text)));
        // The code for these protocols is generated from their files, with their copyright
        var protocols = files.Where(x => x.Key.StartsWith(WaylandProtocols, StringComparison.Ordinal) && x.Value.Contains("<copyright>", StringComparison.Ordinal)).OrderBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => new ThirdPartyPart($"Wayland protocol {Path.GetFileNameWithoutExtension(x.Key)}", "MIT", "Linux", $"{x.Key} in the source of SDL", ThirdPartyNotices.GetComment(x.Value, "Permission")));

        await new ThirdPartyNotices(ProjectFolder, $"SDL {release.Version}", $"  source  {source.Url}\n  SHA-256 {source.Sha256}").Save(parts.Concat(protocols));
    }

    private static async Task<Dictionary<string, string>> ReadSource(string archive)
    {
        var files = new Dictionary<string, string>();
        await using var stream = new GZipStream(File.OpenRead(archive), CompressionMode.Decompress);
        await using var reader = new TarReader(stream);
        while (await reader.GetNextEntryAsync() is { } entry)
        {
            // Without the folder of the release
            var name = entry.Name[(entry.Name.IndexOf('/') + 1)..];
            if (entry.DataStream is { } data && (name.StartsWith("src/", StringComparison.Ordinal) || name.StartsWith("include/", StringComparison.Ordinal) || name.StartsWith(WaylandProtocols, StringComparison.Ordinal)))
            {
                files.Add(name, await new StreamReader(data).ReadToEndAsync());
            }
        }
        return files;
    }
}

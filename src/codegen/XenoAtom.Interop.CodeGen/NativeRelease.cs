// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen;

/// <summary>
/// An official release of a native library, for a library that Alpine Linux doesn't have. It is a zip file with the headers and the native binaries.
/// </summary>
/// <param name="Version">The version of the native library.</param>
/// <param name="Url">The address of the zip file.</param>
/// <param name="Sha256">The SHA-256 of the zip file, in lower case. A file with another one is refused.</param>
/// <param name="PageUrl">The page of the release, for the readme.</param>
public record NativeRelease(string Version, string Url, string Sha256, string PageUrl)
{
    /// <summary>
    /// Downloads the release, or takes it from the cache, and extracts it.
    /// </summary>
    /// <returns>The folder with the files of the release.</returns>
    public async Task<string> Extract(string libName)
    {
        var cacheFolder = Path.Combine(AppContext.BaseDirectory, "ReleaseCache", libName, Version);
        Directory.CreateDirectory(cacheFolder);

        var zipFile = Path.Combine(cacheFolder, "release.zip");
        if (!File.Exists(zipFile) || await GetSha256(zipFile) != Sha256)
        {
            Console.WriteLine($"Downloading {Url}");
            using var client = new HttpClient();
            await using (var input = await client.GetStreamAsync(Url))
            await using (var output = File.Create(zipFile))
            {
                await input.CopyToAsync(output);
            }

            var sha256 = await GetSha256(zipFile);
            if (sha256 != Sha256)
            {
                File.Delete(zipFile);
                throw new InvalidOperationException($"The SHA-256 of {Url} is {sha256} instead of {Sha256}");
            }
        }

        // Always from the zip file that was just checked
        var contentFolder = Path.Combine(cacheFolder, "content");
        if (Directory.Exists(contentFolder))
        {
            Directory.Delete(contentFolder, true);
        }
        ZipFile.ExtractToDirectory(zipFile, contentFolder);

        // The files are in a folder with the name of the release
        return Directory.GetFileSystemEntries(contentFolder) is [var folder] && Directory.Exists(folder) ? folder : contentFolder;
    }

    public static async Task<string> GetSha256(string file)
    {
        await using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream));
    }
}

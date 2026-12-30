// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
/// <param name="SourceUrl">The git repository with the source, which has a tag with the name of the version.</param>
/// <param name="SourceCommit">The commit of this tag. A tag on another commit is refused.</param>
public record NativeRelease(string Version, string Url, string Sha256, string PageUrl, string SourceUrl, string SourceCommit)
{
    /// <summary>
    /// Downloads the release, or takes it from the cache, and extracts it.
    /// </summary>
    /// <returns>The folder with the files of the release.</returns>
    public async Task<string> Extract(string libName)
    {
        var cacheFolder = GetCacheFolder(libName);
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

    /// <summary>
    /// Downloads the source of the tag of this version.
    /// </summary>
    /// <returns>A tar file with the source.</returns>
    public async Task<string> DownloadSource(string libName)
    {
        // The folder of git is always given: without it, git would find the repository of this project
        var gitFolder = Path.Combine(GetCacheFolder(libName), "source.git");
        var archive = Path.Combine(GetCacheFolder(libName), "source.tar");

        Console.WriteLine($"Downloading the source of {SourceUrl}, tag {Version}");
        await RunGit("init", "--quiet", "--bare", gitFolder);
        await RunGit("--git-dir", gitFolder, "fetch", "--quiet", "--depth", "1", SourceUrl, $"refs/tags/{Version}");

        var commit = await RunGit("--git-dir", gitFolder, "rev-parse", "FETCH_HEAD^{commit}");
        if (commit != SourceCommit)
        {
            throw new InvalidOperationException($"The tag {Version} of {SourceUrl} is the commit {commit} instead of {SourceCommit}");
        }

        // The files as they are in the repository, also on Windows
        await RunGit("--git-dir", gitFolder, "-c", "core.autocrlf=false", "archive", "--format=tar", "--output", archive, commit);
        return archive;
    }

    private string GetCacheFolder(string libName) => Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "ReleaseCache", libName, Version)).FullName;

    private static async Task<string> RunGit(params IEnumerable<string> arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("git", arguments) { RedirectStandardOutput = true })!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return process.ExitCode == 0 ? output.Trim() : throw new InvalidOperationException($"git failed with the exit code {process.ExitCode}");
    }

    public static async Task<string> GetSha256(string file)
    {
        await using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream));
    }
}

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
/// An official release of a native library, for a library that Alpine Linux doesn't have, or that has more systems than Alpine Linux.
/// With packages of Alpine Linux in <see cref="LibDescriptor.ApkDeps"/>, the headers come from them, and the native binaries are built from the release.
/// </summary>
/// <param name="Version">The version of the native library.</param>
/// <param name="Archive">The archive of the release.</param>
/// <param name="PageUrl">The page of the release, for the readme.</param>
public record NativeRelease(string Version, NativeArchive Archive, string PageUrl)
{
    /// <summary>
    /// Gets the source, for the native binaries that the release doesn't have.
    /// </summary>
    public NativeSource? Source { get; init; }

    /// <summary>
    /// Gets the end of the sentence of the main readme about the native binaries that the release doesn't have.
    /// </summary>
    public string OtherBinaries { get; init; } = "are built from its source";

    /// <summary>
    /// Gets the source as a file of the release, for the native binaries that it doesn't have.
    /// </summary>
    public NativeArchive? SourceArchive { get; init; }

    /// <summary>
    /// Gets the packages of Alpine Linux with the same version, for the native binaries for musl that the release doesn't have.
    /// Alpine Linux deletes a package when it has a newer one.
    /// </summary>
    public (string RuntimeIdentifier, NativeArchive Package)[] AlpinePackages { get; init; } = [];

    /// <summary>
    /// Gets the disk image with the native binaries for macOS, if they are not in <see cref="Archive"/>.
    /// </summary>
    public NativeArchive? MacDiskImage { get; init; }

    /// <summary>
    /// Downloads the release, or takes it from the cache, and extracts it.
    /// </summary>
    /// <returns>The folder with the files of the release.</returns>
    public async Task<string> Extract(string libName)
    {
        var cacheFolder = GetCacheFolder(libName);
        var archive = await Archive.Download(cacheFolder);

        // Always from the archive that was just checked
        var contentFolder = Path.Combine(cacheFolder, "content");
        if (Directory.Exists(contentFolder))
        {
            Directory.Delete(contentFolder, true);
        }
        if (archive.EndsWith(".zip", StringComparison.Ordinal))
        {
            ZipFile.ExtractToDirectory(archive, contentFolder);
        }
        else
        {
            // .NET can't read .tar.xz. The path is relative: some versions of tar take C: for the name of a computer.
            Directory.CreateDirectory(contentFolder);
            using var process = Process.Start(new ProcessStartInfo("tar", ["-xf", $"../{Path.GetFileName(archive)}"]) { WorkingDirectory = contentFolder })!;
            await process.WaitForExitAsync();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"tar failed with the exit code {process.ExitCode}");
            }
        }

        // The files are in a folder with the name of the release
        return Directory.GetFileSystemEntries(contentFolder) is [var folder] && Directory.Exists(folder) ? folder : contentFolder;
    }

    /// <summary>
    /// Gets the folder with the downloaded files of this version.
    /// </summary>
    public string GetCacheFolder(string libName) => Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "ReleaseCache", libName, Version)).FullName;
}

/// <summary>
/// A file to download.
/// </summary>
/// <param name="Url">The address of the file.</param>
/// <param name="Sha256">The SHA-256 of the file, in lower case. A file with another one is refused.</param>
public record NativeArchive(string Url, string Sha256)
{
    /// <summary>
    /// Gets the name of the file.
    /// </summary>
    public string FileName => Path.GetFileName(new Uri(Url).LocalPath);

    /// <summary>
    /// Downloads the file, or takes it from the folder.
    /// </summary>
    /// <returns>The path of the file.</returns>
    public async Task<string> Download(string folder)
    {
        var file = Path.Combine(folder, FileName);
        if (File.Exists(file) && await NativeFiles.GetSha256(file) == Sha256)
        {
            return file;
        }

        Console.WriteLine($"Downloading {Url}");
        using var client = new HttpClient();
        await using (var input = await client.GetStreamAsync(Url))
        await using (var output = File.Create(file))
        {
            await input.CopyToAsync(output);
        }

        var sha256 = await NativeFiles.GetSha256(file);
        if (sha256 != Sha256)
        {
            File.Delete(file);
            throw new InvalidOperationException($"The SHA-256 of {Url} is {sha256} instead of {Sha256}");
        }
        return file;
    }
}

/// <summary>
/// The source of a native library, in a git repository.
/// </summary>
/// <param name="Url">The git repository.</param>
/// <param name="Tag">The tag of the version.</param>
/// <param name="Commit">The commit of this tag. A tag on another commit is refused.</param>
public record NativeSource(string Url, string Tag, string Commit)
{
    /// <summary>
    /// Downloads the source of the tag.
    /// </summary>
    /// <returns>A tar file with the source.</returns>
    public async Task<string> Download(string folder)
    {
        // The folder of git is always given: without it, git would find the repository of this project
        var gitFolder = Path.Combine(folder, "source.git");
        var archive = Path.Combine(folder, "source.tar");

        Console.WriteLine($"Downloading the source of {Url}, tag {Tag}");
        await RunGit("init", "--quiet", "--bare", gitFolder);
        await RunGit("--git-dir", gitFolder, "fetch", "--quiet", "--depth", "1", Url, $"refs/tags/{Tag}");

        var commit = await RunGit("--git-dir", gitFolder, "rev-parse", "FETCH_HEAD^{commit}");
        if (commit != Commit)
        {
            throw new InvalidOperationException($"The tag {Tag} of {Url} is the commit {commit} instead of {Commit}");
        }

        // The files as they are in the repository, also on Windows
        await RunGit("--git-dir", gitFolder, "-c", "core.autocrlf=false", "archive", "--format=tar", "--output", archive, commit);
        return archive;
    }

    private static async Task<string> RunGit(params IEnumerable<string> arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("git", arguments) { RedirectStandardOutput = true })!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return process.ExitCode == 0 ? output.Trim() : throw new InvalidOperationException($"git failed with the exit code {process.ExitCode}");
    }
}

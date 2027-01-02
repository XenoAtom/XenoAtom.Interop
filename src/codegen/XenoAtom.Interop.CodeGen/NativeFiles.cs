// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen;

/// <summary>
/// The native binaries in a package, and the file <see cref="ListFileName"/> with their hashes and how each one was made.
/// </summary>
internal class NativeFiles
{
    public const string ListFileName = "native-files.txt";

    private readonly string _projectFolder;
    private readonly string _previousList;
    private readonly List<StringBuilder> _list = [];

    /// <summary>
    /// Creates the list for a project.
    /// </summary>
    /// <param name="projectFolder">The folder of the project that makes the package.</param>
    /// <param name="title">The name of the native library, and its version.</param>
    /// <param name="archives">The files that the binaries come from.</param>
    public NativeFiles(string projectFolder, string title, params ReadOnlySpan<NativeArchive> archives)
    {
        _projectFolder = Directory.CreateDirectory(projectFolder).FullName;
        // On Windows, git can check the list out with other line endings
        _previousList = File.Exists(ListFile) ? File.ReadAllText(ListFile).ReplaceLineEndings("\n") : string.Empty;

        var header = AddEntry().Append($"The native files of {title}. The generator of XenoAtom.Interop writes this file.\n");
        foreach (var archive in archives)
        {
            header.Append($"\n{archive.Url}\nSHA-256 {archive.Sha256}\n");
        }
    }

    private string ListFile => Path.Combine(_projectFolder, ListFileName);

    /// <summary>
    /// Copies a file of the release.
    /// </summary>
    /// <param name="runtimeIdentifier">The system of the file.</param>
    /// <param name="releaseFolder">The folder of the release.</param>
    /// <param name="path">The path of the file in this folder.</param>
    public async Task Copy(string runtimeIdentifier, string releaseFolder, string path)
    {
        var source = Path.Combine(releaseFolder, path);
        var (destination, name) = GetDestination(runtimeIdentifier, Path.GetFileName(path));
        File.Copy(source, destination, true);
        AddEntry().Append($"\n{name}\n  from    {path}\n  release {await GetSha256(source)}\n  package the same\n");
    }

    /// <summary>
    /// Makes a file. It is only made again when something of its entry in the list has changed: this can take long, or need Docker.
    /// Several files can be made at the same time: the list has them in the order of the calls.
    /// </summary>
    /// <param name="runtimeIdentifier">The system of the file.</param>
    /// <param name="fileName">The name of the file.</param>
    /// <param name="origin">The lines of the list that say where the file comes from.</param>
    /// <param name="change">What was done to the file, after its hash. It can be empty.</param>
    /// <param name="make">Writes the file to the path that it receives.</param>
    public async Task Make(string runtimeIdentifier, string fileName, string origin, string change, Func<string, Task> make)
    {
        var (destination, name) = GetDestination(runtimeIdentifier, fileName);
        var entry = AddEntry();
        if (!await IsCurrent(destination, name, origin, change))
        {
            await make(destination);
        }
        entry.Append(await GetEntry(destination, name, origin, change));
    }

    /// <summary>
    /// Makes several files at once, as <see cref="Make"/> does for one: all of them again when one is missing or has changed.
    /// </summary>
    /// <param name="paths">The paths of the files, as <c>linux-x64/native/libname.so</c>.</param>
    /// <param name="origin">The lines of the list that say where the files come from.</param>
    /// <param name="make">Writes the files to the folder that it receives, with these paths.</param>
    public async Task MakeAll(IEnumerable<string> paths, string origin, Func<string, Task> make)
    {
        var files = paths.Select(path => (Path: path, Destination: Path.Combine(_projectFolder, "runtimes", path), Name: $"runtimes/{path}", Entry: AddEntry())).ToList();
        var areCurrent = await Task.WhenAll(files.Select(file => IsCurrent(file.Destination, file.Name, origin, string.Empty)));
        if (areCurrent.Contains(false))
        {
            var folder = Directory.CreateTempSubdirectory("xenoatom-interop-");
            try
            {
                await make(folder.FullName);
                foreach (var file in files)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file.Destination)!);
                    File.Copy(Path.Combine(folder.FullName, file.Path), file.Destination, true);
                }
            }
            finally
            {
                folder.Delete(true);
            }
        }

        foreach (var file in files)
        {
            file.Entry.Append(await GetEntry(file.Destination, file.Name, origin, string.Empty));
        }
    }

    private async Task<bool> IsCurrent(string file, string name, string origin, string change)
        => File.Exists(file) && _previousList.Contains(await GetEntry(file, name, origin, change), StringComparison.Ordinal);

    private static async Task<string> GetEntry(string file, string name, string origin, string change) => $"\n{name}\n{origin}  package {await GetSha256(file)}{change}\n";

    /// <summary>
    /// Copies the licenses of the native library to the folder <c>licenses</c> of the package.
    /// </summary>
    public void CopyLicenses(string releaseFolder, params IEnumerable<string> fileNames)
    {
        var licensesFolder = Directory.CreateDirectory(Path.Combine(_projectFolder, "licenses")).FullName;
        foreach (var fileName in fileNames)
        {
            File.Copy(Path.Combine(releaseFolder, fileName), Path.Combine(licensesFolder, fileName), true);
        }
    }

    /// <summary>
    /// Writes the list.
    /// </summary>
    public Task Save() => File.WriteAllTextAsync(ListFile, string.Concat(_list));

    public static async Task<string> GetSha256(string file)
    {
        await using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream));
    }

    public static string GetSha256OfText(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private StringBuilder AddEntry()
    {
        var entry = new StringBuilder();
        _list.Add(entry);
        return entry;
    }

    private (string Destination, string Name) GetDestination(string runtimeIdentifier, string fileName)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_projectFolder, "runtimes", runtimeIdentifier, "native")).FullName;
        return (Path.Combine(folder, fileName), $"runtimes/{runtimeIdentifier}/native/{fileName}");
    }
}

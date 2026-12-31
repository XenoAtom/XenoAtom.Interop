// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen.accesskit;

/// <summary>
/// Writes the notices of the crates that Rust compiles into AccessKit, from the lock file of its source.
/// </summary>
partial class AccesskitGenerator
{
    private const string CratesScript = "list-crates.sh";

    /// <summary>
    /// The targets of the native files, with the systems for a reader.
    /// </summary>
    private static readonly (string Target, string System)[] CrateTargets =
    [
        ("x86_64-pc-windows-msvc", "Windows"),
        ("i686-pc-windows-msvc", "Windows"),
        ("aarch64-pc-windows-msvc", "Windows"),
        ("x86_64-apple-darwin", "macOS"),
        ("aarch64-apple-darwin", "macOS"),
        ("x86_64-unknown-linux-gnu", "Linux"),
        ("aarch64-unknown-linux-gnu", "Linux"),
        ("x86_64-unknown-linux-musl", "Linux"),
        ("aarch64-unknown-linux-musl", "Linux"),
    ];

    /// <summary>
    /// The names of a license file in a repository, for a crate that has none itself.
    /// </summary>
    private static readonly string[] RepositoryLicenses = ["LICENSE-MIT", "LICENSE-APACHE", "LICENSE.chromium", "LICENSE.txt", "LICENSE", "LICENSE.md"];

    private async Task UpdateNotices()
    {
        var release = Descriptor.Release!;
        var source = release.Source!;
        var script = (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, LibName, CratesScript))).ReplaceLineEndings("\n");
        var targets = string.Join(' ', CrateTargets.Select(x => x.Target));
        var notices = new ThirdPartyNotices(ProjectFolder, $"AccessKit {release.Version}",
            $"  source  {source.Url}, tag {source.Tag}, commit {source.Commit}\n  image   {MuslImage}\n  script  {CratesScript}, SHA-256 {NativeFiles.GetSha256OfText(script)}\n  targets {targets}\n\nThese are the crates that Cargo links. The linker can have removed some of them.");
        if (notices.IsCurrent)
        {
            return;
        }

        Console.WriteLine("Listing the crates of AccessKit with Docker");
        var cacheFolder = release.GetCacheFolder(LibName);
        var archive = Path.Combine(cacheFolder, "crates.tar");
        await Docker.Run("linux/arm64", MuslImage, $"TARGETS='{targets}'\n{script}", await source.Download(cacheFolder), archive);

        var files = new Dictionary<string, string>();
        await using (var reader = new TarReader(File.OpenRead(archive)))
        {
            while (await reader.GetNextEntryAsync() is { } entry)
            {
                if (entry.DataStream is { } stream)
                {
                    files.Add(entry.Name.TrimStart('.', '/'), await new StreamReader(stream).ReadToEndAsync());
                }
            }
        }

        // A crate of a folder is AccessKit itself, or belongs to the standard library
        var crates = (files["crates.txt"] + files["std-crates.txt"]).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('|')).Where(x => !x[1].Contains('(')).ToList();
        foreach (var (target, _) in CrateTargets)
        {
            if (!crates.Any(x => x[0] == target))
            {
                throw new InvalidOperationException($"There are no crates for {target}");
            }
        }

        var parts = new List<ThirdPartyPart>
        {
            new($"The standard library of Rust {Regex.Match(MuslImage, @"\d+\.\d+\.\d+").Value}", "(MIT OR Apache-2.0) AND Unicode-3.0 AND Apache-2.0 WITH LLVM-exception", GetSystems(CrateTargets.Select(x => x.Target)),
                "https://github.com/rust-lang/rust", [GetOwnNotice(files["std/COPYRIGHT-library.html"]), .. files.Where(x => x.Key.StartsWith("std/", StringComparison.Ordinal) && x.Key.EndsWith(".txt", StringComparison.Ordinal)).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Value)])
        };
        foreach (var crate in crates.GroupBy(x => x[1]).OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            var (license, repository) = (crate.First()[2], crate.First()[3]);
            var folder = $"crates/{crate.Key.Replace(" v", "-")}/";
            var texts = files.Where(x => x.Key.StartsWith(folder, StringComparison.Ordinal) && !x.Key.EndsWith(".json", StringComparison.Ordinal)).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Value).ToList();
            if (texts.Count == 0)
            {
                texts = await DownloadLicenses(repository, files[$"{folder}.cargo_vcs_info.json"]);
            }
            parts.Add(new(crate.Key, license, GetSystems(crate.Select(x => x[0])), repository, texts));
        }
        await notices.Save(parts);
    }

    private static string GetSystems(IEnumerable<string> targets) => string.Join(", ", CrateTargets.Where(x => targets.Contains(x.Target)).Select(x => x.System).Distinct());

    /// <summary>
    /// Gets the part of the notices of the standard library that is about its own files. The rest is about all crates that Rust needs to build and to test it.
    /// </summary>
    private static string GetOwnNotice(string html)
    {
        var start = html.IndexOf("<h2 id=\"in-tree-files\">", StringComparison.Ordinal);
        var end = html.IndexOf("<h2 id=\"out-of-tree-dependencies\">", StringComparison.Ordinal);
        if (start < 0 || end < start)
        {
            throw new InvalidOperationException("The notices of the standard library of Rust have another form");
        }
        var text = WebUtility.HtmlDecode(Regex.Replace(html[start..end], "<[^>]+>", string.Empty));
        return string.Join('\n', text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Downloads the licenses from the repository of a crate, at the commit of the crate.
    /// </summary>
    private static async Task<List<string>> DownloadLicenses(string repository, string versionInfo)
    {
        const string GitHub = "https://github.com/";
        if (!repository.StartsWith(GitHub, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"A crate of {repository} has no license file");
        }

        var commit = JsonDocument.Parse(versionInfo).RootElement.GetProperty("git").GetProperty("sha1").GetString();
        var texts = new List<string>();
        foreach (var name in RepositoryLicenses)
        {
            if (await ThirdPartyNotices.Download($"https://raw.githubusercontent.com/{repository[GitHub.Length..].TrimEnd('/')}/{commit}/{name}") is { } text)
            {
                texts.Add(text);
            }
        }
        return texts;
    }
}

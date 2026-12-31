// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen;

/// <summary>
/// The work of others that is compiled into a native library, beside the library itself.
/// </summary>
/// <param name="Name">The name, with the version if it is known.</param>
/// <param name="License">The license, as an SPDX expression.</param>
/// <param name="Systems">The systems whose files have it.</param>
/// <param name="Url">Where it comes from.</param>
/// <param name="Texts">Its notices: the copyright, and the text of the license.</param>
internal sealed record ThirdPartyPart(string Name, string License, string Systems, string Url, params IReadOnlyList<string> Texts);

/// <summary>
/// The file <see cref="FileName"/> in the folder <c>licenses</c> of a package: what is compiled into its native binaries, with the notices.
/// </summary>
internal sealed class ThirdPartyNotices
{
    public const string FileName = "THIRD-PARTY-NOTICES.txt";

    private const string Line = "====================================================================================================";

    private readonly string _file;
    private readonly string _header;

    /// <summary>
    /// Creates the file for a project.
    /// </summary>
    /// <param name="projectFolder">The folder of the project that makes the package.</param>
    /// <param name="title">The name of the native library, and its version.</param>
    /// <param name="origin">The lines that say how the parts were found.</param>
    public ThirdPartyNotices(string projectFolder, string title, string origin)
    {
        _file = Path.Combine(Directory.CreateDirectory(Path.Combine(projectFolder, "licenses")).FullName, FileName);
        _header = $"The work of others in the native files of {title}. The generator of XenoAtom.Interop writes this file.\n\n{origin}\n";
    }

    /// <summary>
    /// Gets whether the file was made from the same origin. Then it doesn't have to be made again.
    /// </summary>
    // On Windows, git can check the file out with other line endings
    public bool IsCurrent => File.Exists(_file) && File.ReadAllText(_file).ReplaceLineEndings("\n").StartsWith(_header, StringComparison.Ordinal);

    /// <summary>
    /// Writes the file: a list of the parts, and then each notice once, with the parts that have it.
    /// </summary>
    public Task Save(IEnumerable<ThirdPartyPart> parts)
    {
        var builder = new StringBuilder(_header);
        var partsOfText = new Dictionary<string, List<string>>();
        var texts = new List<string>();
        foreach (var part in parts)
        {
            builder.Append($"\n{part.Name}\n  license {part.License}\n  systems {part.Systems}\n  from    {part.Url}\n");
            if (part.Texts.Count == 0)
            {
                throw new InvalidOperationException($"{part.Name} has no notice");
            }

            foreach (var text in part.Texts.Select(Clean).Distinct())
            {
                if (!partsOfText.TryGetValue(text, out var names))
                {
                    partsOfText.Add(text, names = []);
                    texts.Add(text);
                }
                names.Add(part.Name);
            }
        }

        foreach (var text in texts)
        {
            builder.Append($"\n{Line}\n{string.Join('\n', partsOfText[text])}\n{Line}\n\n{text}\n");
        }
        return File.WriteAllTextAsync(_file, builder.ToString());
    }

    /// <summary>
    /// Gets the comment of a source file, or the element <c>copyright</c> of a protocol, that has a text.
    /// </summary>
    /// <param name="source">The source file.</param>
    /// <param name="part">A text in this comment.</param>
    public static string GetComment(string source, string part)
    {
        var index = source.IndexOf(part, StringComparison.Ordinal);
        foreach (var (start, end) in new[] { ("<copyright>", "</copyright>"), ("/*", "*/") })
        {
            var from = index < 0 ? -1 : source.LastIndexOf(start, index, StringComparison.Ordinal);
            var to = from < 0 ? -1 : source.IndexOf(end, from, StringComparison.Ordinal);
            if (to > index)
            {
                // Without the frame of the comment
                var lines = source[(from + start.Length)..to].ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim()).Select(line => line is ['*', ..] ? line.TrimStart('*').TrimStart() : line);
                return string.Join('\n', lines);
            }
        }
        throw new InvalidOperationException($"There is no comment with the text: {part}");
    }

    /// <summary>
    /// Downloads a text file.
    /// </summary>
    /// <returns>The text, or <c>null</c> if there is no such file.</returns>
    public static async Task<string?> Download(string url)
    {
        using var client = new HttpClient();
        using var response = await client.GetAsync(url);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
        return await response.EnsureSuccessStatusCode().Content.ReadAsStringAsync();
    }

    private static string Clean(string text) => string.Join('\n', text.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n').Select(line => line.TrimEnd())).Trim('\n');
}

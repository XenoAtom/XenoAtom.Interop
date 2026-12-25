// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace XenoAtom.Interop.CodeGen.harfbuzz;

/// <summary>
/// Converts the gtk-doc markup of the HarfBuzz documentation to the XML documentation of C#.
/// </summary>
/// <param name="generatedSymbols">The names of the generated types, functions and constants, which can be the target of a <c>see</c>.</param>
internal sealed partial class HarfbuzzDocMarkup(IReadOnlySet<string> generatedSymbols)
{
    /// <summary>
    /// Converts a text to a list of XML blocks. The first one is the short description if the text starts with a paragraph.
    /// </summary>
    /// <param name="text">The text to convert.</param>
    /// <param name="parameterNames">The names of the parameters that the text can refer to.</param>
    public List<string> ToBlocks(string text, IReadOnlyCollection<string> parameterNames)
    {
        var blocks = new List<string>();
        var paragraph = new List<string>();
        var items = new List<List<string>>();

        void Flush()
        {
            if (paragraph.Count > 0)
            {
                blocks.Add($"<para>{Inline(string.Join('\n', paragraph), parameterNames)}</para>");
                paragraph.Clear();
            }

            if (items.Count > 0)
            {
                blocks.Add($"<list type=\"bullet\">\n{string.Join('\n', items.Select(x => $"<item><description>{Inline(string.Join('\n', x), parameterNames)}</description></item>"))}\n</list>");
                items.Clear();
            }
        }

        text = RegexTable().Replace(text, match => $"\n\n|[\n{FormatTable(match.Value)}]|\n\n");

        foreach (var part in RegexCodeBlock().Split(text).Select((x, i) => (Text: x, IsCode: i % 2 == 1)))
        {
            if (part.IsCode)
            {
                Flush();
                blocks.Add($"<code>\n{Escape(part.Text.Trim('\n', '\r'))}\n</code>");
                continue;
            }

            foreach (var rawLine in part.Text.Split('\n'))
            {
                var line = RegexNote().Replace(rawLine, string.Empty).Trim();
                if (line.Length == 0)
                {
                    Flush();
                }
                else if (line.StartsWith("## ", StringComparison.Ordinal))
                {
                    Flush();
                    blocks.Add($"<para><b>{Inline(line[3..], parameterNames)}</b></para>");
                }
                else if (RegexListItem().Match(line) is { Success: true } item)
                {
                    if (paragraph.Count > 0)
                    {
                        Flush();
                    }
                    items.Add([line[item.Length..]]);
                }
                else if (items.Count > 0)
                {
                    items[^1].Add(line);
                }
                else
                {
                    paragraph.Add(line);
                }
            }

            Flush();
        }

        return blocks;
    }

    /// <summary>
    /// Converts a text to the content of a single XML element.
    /// </summary>
    public string ToSingleBlock(string text, IReadOnlyCollection<string> parameterNames)
    {
        var blocks = ToBlocks(text, parameterNames);
        return blocks.Count == 1 ? RemoveParagraph(blocks[0]) : string.Join('\n', blocks);
    }

    public static string RemoveParagraph(string block) => block.StartsWith("<para>", StringComparison.Ordinal) ? block["<para>".Length..^"</para>".Length] : block;

    public static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private string Inline(string text, IReadOnlyCollection<string> parameterNames)
    {
        var builder = new StringBuilder();
        var position = 0;
        foreach (Match match in RegexInline().Matches(text))
        {
            builder.Append(Escape(text[position..match.Index]));
            position = match.Index + match.Length;

            if (match.Groups["code"] is { Success: true } code)
            {
                builder.Append(Code(code.Value));
            }
            else if (match.Groups["url"] is { Success: true } url)
            {
                builder.Append($"<see href=\"{Escape(url.Value)}\">{Escape(match.Groups["title"].Value)}</see>");
            }
            else if (match.Groups["function"] is { Success: true } function)
            {
                builder.Append(See(function.Value) ?? Code($"{function.Value}()"));
            }
            else if (match.Groups["symbol"] is { Success: true } symbol)
            {
                // A plural (#hb_position_t's) is not part of the name, a field can follow it (#hb_feature_t.start)
                builder.Append(See(symbol.Value) ?? Code(symbol.Value));
            }
            else
            {
                var name = match.Groups["parameter"].Value;
                builder.Append(parameterNames.Contains(name) ? $"<paramref name=\"{name}\"/>" : See(name) ?? Code(name));
            }
        }

        builder.Append(Escape(text[position..]));
        return builder.ToString();
    }

    private string? See(string name)
    {
        var typeName = name.Split('.')[0];
        return generatedSymbols.Contains(typeName) ? $"<see cref=\"{name}\"/>" : null;
    }

    private static string Code(string text) => $"<c>{Escape(text)}</c>";

    private static string FormatTable(string table)
    {
        var rows = RegexRow().Matches(table)
            .Select(row => RegexEntry().Matches(row.Value).Select(x => WebUtility.HtmlDecode(x.Groups[1].Value).Trim()).ToArray())
            .ToArray();
        var widths = Enumerable.Range(0, rows.Max(x => x.Length)).Select(i => rows.Max(x => i < x.Length ? x[i].Length : 0)).ToArray();

        var builder = new StringBuilder();
        foreach (var row in rows)
        {
            builder.Append(string.Join("  ", row.Select((x, i) => x.PadRight(widths[i]))).TrimEnd()).Append('\n');
        }
        return builder.ToString();
    }

    [GeneratedRegex(@"\|\[(?:<!--[^>]*-->)?((?s:.*?))\]\|")]
    private static partial Regex RegexCodeBlock();

    [GeneratedRegex(@"(?s)<informaltable.*?</informaltable>")]
    private static partial Regex RegexTable();

    [GeneratedRegex(@"(?s)<row>.*?</row>")]
    private static partial Regex RegexRow();

    [GeneratedRegex(@"(?s)<entry>(.*?)</entry>")]
    private static partial Regex RegexEntry();

    [GeneratedRegex(@"</?note>")]
    private static partial Regex RegexNote();

    [GeneratedRegex(@"^(-|\d+\.)\s+")]
    private static partial Regex RegexListItem();

    [GeneratedRegex(
        """
        `(?<code>[^`]+)`
        |<code>(?<code>[^<]+)</code>
        |\[(?<title>[^\]]+)\]\((?<url>https?://[^)\s]+)\)
        |<(?<url>(?<title>https?://[^>\s]+))>
        |(?<![\w])[\#%@]?(?<function>(hb|HB)_\w+)\s?\(\)
        |[\#%](?<symbol>[A-Za-z_]\w+(\.[a-z]\w*)?)
        |@(?<parameter>[A-Za-z_]\w*)
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.ExplicitCapture)]
    private static partial Regex RegexInline();
}

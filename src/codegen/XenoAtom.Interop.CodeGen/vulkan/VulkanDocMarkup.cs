// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CppAst.CodeGen.CSharp;

namespace XenoAtom.Interop.CodeGen.vulkan;

/// <summary>
/// Converts the AsciiDoc of the Vulkan specification: <see cref="Preprocess"/> resolves the directives, the attributes and the blocks
/// of a document, <see cref="ToComment"/> converts the inline markup of a description.
/// </summary>
/// <param name="definedNames">The names of the versions and extensions of Vulkan used to evaluate the conditional directives.</param>
/// <param name="include">Gets the lines of an included file from its path and its tag, empty for the whole file.</param>
internal sealed partial class VulkanDocMarkup(IReadOnlySet<string> definedNames, Func<string, string, IEnumerable<string>> include)
{
    // Private characters delimiting a text without markup (e.g. a block of code) and starting an item of a list
    private const char LiteralStart = '\uE000';
    private const char LiteralEnd = '\uE001';
    private const char ItemStart = '\uE002';

    private readonly Dictionary<string, string> _attributes = new();
    private readonly Dictionary<string, string> _titles = new();

    /// <summary>
    /// Loads the attributes shared by all documents (e.g. `:times: ×`).
    /// </summary>
    public void LoadAttributes(IEnumerable<string> lines) => Preprocess(lines, _attributes);

    /// <summary>
    /// Loads the titles of the anchors of a document, used by the references without a text.
    /// </summary>
    public void LoadTitles(IEnumerable<string> lines)
    {
        var anchors = new List<string>();
        foreach (var line in lines)
        {
            var anchor = RegexAnchor().Match(line);
            if (anchor.Success)
            {
                // The anchor of an item (e.g. `  * [[features-geometryShader]] pname:geometryShader`) is named by the item
                var name = RegexAnchorName().Match(line, anchor.Index + anchor.Length);
                if (name.Success)
                {
                    _titles.TryAdd(anchor.Groups["id"].Value, name.Value);
                }
                else
                {
                    anchors.Add(anchor.Groups["id"].Value);
                }
                continue;
            }

            if (anchors.Count == 0 || IsBlockAttribute(line))
            {
                continue;
            }

            var title = RegexTitle().Match(line);
            if (!title.Success)
            {
                title = RegexAnchorName().Match(line);
            }

            if (title.Success)
            {
                foreach (var id in anchors)
                {
                    _titles.TryAdd(id, title.Groups["title"].Success ? title.Groups["title"].Value : title.Value);
                }
            }
            anchors.Clear();
        }
    }

    /// <summary>
    /// Gets the lines of a document without its directives, comments, attributes and delimiters of blocks.
    /// </summary>
    public List<string> Preprocess(IEnumerable<string> lines) => Preprocess(lines, new Dictionary<string, string>(_attributes));

    private List<string> Preprocess(IEnumerable<string> lines, Dictionary<string, string> attributes)
    {
        var result = new List<string>();
        var conditions = new Stack<bool>();
        string? literalDelimiter = null;
        var literalLines = new List<string>();
        var isInComment = false;
        var isInTable = false;

        foreach (var originalLine in lines)
        {
            var line = originalLine.TrimEnd();

            var directive = RegexConditional().Match(line);
            if (directive.Success)
            {
                var kind = directive.Groups["kind"].Value;
                if (kind == "endif")
                {
                    conditions.TryPop(out _);
                    continue;
                }

                var condition = kind != "ifeval" && IsConditionTrue(kind, directive.Groups["names"].Value, attributes);
                if (directive.Groups["text"].Length == 0 || kind == "ifeval")
                {
                    conditions.Push(condition);
                    continue;
                }

                // The text is in the directive, without an endif
                if (!condition)
                {
                    continue;
                }
                line = directive.Groups["text"].Value;
            }

            if (conditions.Contains(false))
            {
                continue;
            }

            if (literalDelimiter != null)
            {
                if (line == literalDelimiter)
                {
                    result.Add($"    {LiteralStart}{string.Join(' ', literalLines)}{LiteralEnd}");
                    literalDelimiter = null;
                    literalLines.Clear();
                }
                else if (line.Length > 0)
                {
                    literalLines.Add(line.Trim());
                }
                continue;
            }

            if (line.StartsWith("//", StringComparison.Ordinal))
            {
                isInComment ^= line == "////";
                continue;
            }

            if (isInComment)
            {
                continue;
            }

            var attribute = RegexAttributeDefinition().Match(line);
            if (attribute.Success)
            {
                attributes[attribute.Groups["name"].Value] = RegexPassthroughMacro().Replace(attribute.Groups["value"].Value, "${text}").Trim();
                continue;
            }

            line = RegexAttribute().Replace(line, m => attributes.GetValueOrDefault(m.Groups["name"].Value, m.Value));

            var includeDirective = RegexInclude().Match(line);
            if (includeDirective.Success)
            {
                // The included text uses the attributes of the document (e.g. `pname:{maxMemoryAllocationSize}`)
                result.AddRange(Preprocess(include(includeDirective.Groups["path"].Value, includeDirective.Groups["tag"].Value), attributes));
                continue;
            }

            if (RegexLiteralDelimiter().IsMatch(line))
            {
                literalDelimiter = line;
                continue;
            }

            if (RegexTableDelimiter().IsMatch(line))
            {
                isInTable = !isInTable;
                continue;
            }

            if (isInTable && line.TrimStart().StartsWith('|'))
            {
                // A row is an item of a list
                result.Add($"  ** {string.Join(": ", line.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))}");
                continue;
            }

            if (IsBlockAttribute(line) || RegexBlockDelimiterOrTitle().IsMatch(line))
            {
                continue;
            }

            result.Add(line);
        }

        return result;
    }

    private bool IsConditionTrue(string kind, string names, Dictionary<string, string> attributes)
    {
        // The names are separated by `,` (any of them) or `+` (all of them)
        var isDefined = names.Contains('+')
            ? names.Split('+').All(IsDefined)
            : names.Split(',').Any(IsDefined);
        return kind == "ifdef" ? isDefined : !isDefined;

        bool IsDefined(string name) => definedNames.Contains(name) || attributes.ContainsKey(name);
    }

    // The attributes of a block (e.g. `[NOTE]`) or its anchor. The `[open` blocks contain the documentation of an element.
    private static bool IsBlockAttribute(string line) => line.StartsWith('[') && line.EndsWith(']') && !line.StartsWith("[open,", StringComparison.Ordinal);

    /// <summary>
    /// Appends a line to a description that can be converted by <see cref="ToComment"/>.
    /// </summary>
    public static void AppendLine(StringBuilder description, string line)
    {
        var item = RegexListItem().Match(line);
        description.Append(item.Success ? ItemStart : ' ');
        description.Append(item.Success ? item.Groups["text"].Value : line.Trim());
    }

    /// <summary>
    /// Appends a sentence to a description, before its list if it has one.
    /// </summary>
    public static string AppendSentence(string description, string sentence)
    {
        var index = description.IndexOf(ItemStart);
        return index < 0 ? $"{description} {sentence}" : $"{description[..index].TrimEnd()} {sentence}{description[index..]}";
    }

    /// <summary>
    /// Converts a description to a comment.
    /// </summary>
    public CSharpComment ToComment(string description, bool isInFunction)
    {
        // `<<anchor,text>>` is replaced by its text and `<<anchor>>` by the title of the anchor
        var text = RegexReference().Replace(description, m => m.Groups["text"].Success ? m.Groups["text"].Value.Trim() : GetTitle(m.Groups["id"].Value.Trim()));

        var parts = text.Split(ItemStart);
        var group = new CSharpGroupComment();
        AddInline(group, parts[0].TrimEnd(), isInFunction);
        Capitalize(group);

        if (parts.Length > 1)
        {
            var list = new CSharpXmlComment("list") { IsInline = true, Attributes = { new CSharpXmlAttribute("type", "bullet") } };
            foreach (var part in parts.Skip(1))
            {
                var item = new CSharpXmlComment("description") { IsInline = true };
                AddInline(item, part.Trim(), isInFunction);
                list.Children.Add(new CSharpXmlComment("item") { IsInline = true, Children = { item } });
            }
            group.Children.Add(list);
        }

        return group;
    }

    private string GetTitle(string id) => _titles.TryGetValue(id, out var title) ? title : id.Replace('-', ' ').Replace('_', ' ');

    private static void AddInline(CSharpComment parent, string text, bool isInFunction, bool isInEquation = false)
    {
        var index = 0;
        foreach (Match match in RegexInline().Matches(text))
        {
            AddText(parent, text[index..match.Index]);
            index = match.Index + match.Length;

            if (match.Groups["literal"] is { Success: true } literal)
            {
                AddCode(parent, literal.Value);
            }
            else if (match.Groups["math"] is { Success: true } math)
            {
                AddCode(parent, math.Value.Replace(@"\]", "]"));
            }
            else if (match.Groups["code"] is { Success: true } code)
            {
                var content = new CSharpGroupComment();
                AddInline(content, code.Value, isInFunction);
                AddCode(parent, GetPlainText(content));
            }
            else if (match.Groups["equation"] is { Success: true } equation)
            {
                AddInline(parent, equation.Value, isInFunction, isInEquation: true);
            }
            else if (match.Groups["quote"] is { Success: true } quote)
            {
                AddText(parent, match.Groups["mark"].Value);
                AddInline(parent, quote.Value, isInFunction, isInEquation);
                AddText(parent, match.Groups["mark"].Value);
            }
            else if (match.Groups["content"] is { Success: true } content)
            {
                AddInline(parent, content.Value, isInFunction, isInEquation);
            }
            else if (match.Groups["superscript"] is { Success: true } superscript)
            {
                AddText(parent, "^");
                AddInline(parent, superscript.Value, isInFunction, isInEquation);
            }
            else if (match.Groups["subscript"] is { Success: true } subscript)
            {
                // Y′C~B~C~R~ is written Y′CBCR in a text, but QP~Y~ is QP_Y in an equation
                AddText(parent, isInEquation ? "_" : "");
                AddInline(parent, subscript.Value, isInFunction, isInEquation);
            }
            else if (match.Groups["normative"] is { Success: true } normative)
            {
                AddText(parent, normative.Value);
            }
            else if (match.Groups["macro"] is { Success: true } macro)
            {
                AddMacro(parent, macro.Value, match.Groups["target"].Value, match.Groups["member"].Value, isInFunction);
            }
        }

        AddText(parent, text[index..]);
    }

    private static void AddMacro(CSharpComment parent, string macro, string target, string member, bool isInFunction)
    {
        switch (macro)
        {
            // Names without a declaration, or patterns (e.g. `stext:VkDrawIndirect*`)
            case "code":
            case "tag":
            case "attr":
            case "apiext":
            case "reflink":
            case not null when macro.EndsWith("text", StringComparison.Ordinal):
                AddCode(parent, target);
                break;
            case "pname" when isInFunction:
                parent.Children.Add(new CSharpXmlComment("paramref") { IsInline = true, IsSelfClosing = true, Attributes = { new CSharpXmlAttribute("name", target) } });
                break;
            case "pname":
            case "fname":
            case "flink":
                AddSee($"M:{target}");
                break;
            default:
                AddSee(member.Length > 0 ? $"T:{target}.{member}" : $"T:{target}");
                break;
        }

        void AddSee(string cref) => parent.Children.Add(new CSharpXmlComment("see") { IsInline = true, IsSelfClosing = true, Attributes = { new CSharpXmlAttribute("cref", cref) } });
    }

    private static void AddCode(CSharpComment parent, string code)
        => parent.Children.Add(new CSharpXmlComment("c") { IsInline = true, Children = { new CSharpTextComment(code) } });

    private static void AddText(CSharpComment parent, string text)
    {
        if (text.Length == 0)
        {
            return;
        }

        if (parent.Children.LastOrDefault() is CSharpTextComment previousText)
        {
            previousText.Text += text;
        }
        else
        {
            parent.Children.Add(new CSharpTextComment(text));
        }
    }

    private static string GetPlainText(CSharpComment comment) => comment switch
    {
        CSharpTextComment text => text.Text,
        CSharpXmlComment { IsSelfClosing: true } link => link.Attributes[0].Value[(link.Attributes[0].Value.IndexOf(':') + 1)..],
        _ => string.Concat(comment.Children.Select(GetPlainText))
    };

    private static void Capitalize(CSharpGroupComment group)
    {
        if (group.Children.FirstOrDefault() is not CSharpTextComment first)
        {
            return;
        }

        if (first.Text.StartsWith("is ", StringComparison.Ordinal))
        {
            first.Text = first.Text[3..];
        }

        if (first.Text.Length > 0)
        {
            first.Text = char.ToUpper(first.Text[0]) + first.Text[1..];
        }
        else
        {
            group.Children.RemoveAt(0);
        }
    }

    [GeneratedRegex(@"^(?<kind>ifdef|ifndef|ifeval|endif)::(?<names>[^\[]*)\[(?<text>.*)\]$")]
    private static partial Regex RegexConditional();

    [GeneratedRegex(@"^include::(?<path>[^\[]+)\[(tag=(?<tag>[\w-]+))?.*\]$")]
    private static partial Regex RegexInclude();

    [GeneratedRegex(@"^:(?<name>[\w-]+):(\s+(?<value>.*))?$")]
    private static partial Regex RegexAttributeDefinition();

    [GeneratedRegex(@"\{(?<name>[\w-]+)\}")]
    private static partial Regex RegexAttribute();

    [GeneratedRegex(@"pass:\w*\[(?<text>[^\]]*)\]")]
    private static partial Regex RegexPassthroughMacro();

    // Blocks without markup: `++++` (e.g. latexmath), `----` and `~~~~` (code)
    [GeneratedRegex(@"^(\+{4,}|-{4,}|~{4,})$")]
    private static partial Regex RegexLiteralDelimiter();

    [GeneratedRegex(@"^\|={3,}$")]
    private static partial Regex RegexTableDelimiter();

    // `====`, `****`, `____`, `....`, the continuation of a list `+` and the title of a block `.Title`
    [GeneratedRegex(@"^(={4,}|\*{4,}|_{4,}|\.{4,}|\+|\.[^\s.].*)$")]
    private static partial Regex RegexBlockDelimiterOrTitle();

    [GeneratedRegex(@"^\s*(\*+|\.+|-)\s+(?<text>.+)$")]
    private static partial Regex RegexListItem();

    [GeneratedRegex(@"\[\[(?<id>[^\],]+)[^\]]*\]\]")]
    private static partial Regex RegexAnchor();

    [GeneratedRegex(@"\G\s*(?:pname|ename|sname|slink|elink):\w+")]
    private static partial Regex RegexAnchorName();

    [GeneratedRegex(@"^(=+\s+|\.(?=[^\s.]))(?<title>.+)$")]
    private static partial Regex RegexTitle();

    [GeneratedRegex(@"<<(?<id>[^,<>]+)(,(?<text>.*?))?>>")]
    private static partial Regex RegexReference();

    // The macros are defined by config/spec-macros/extension.rb in the specification
    [GeneratedRegex("""
        \uE000(?<literal>[^\uE001]*)\uE001
        | \b(latexmath|stem):\[(?<math>(\\\]|[^\]])*)\]
        | \[eq\]\#\#(?<equation>.+?)\#\#
        | \[eq\]\#(?<equation>[^\#]+)\#
        | \[[\w.]+\]\#(?<content>[^\#]+)\#
        | (\blink:|(?=\bhttps?://))[^\s\[\]]+\[(?<content>[^\]^]*)\^?\]
        | (?<mark>["'])`(?<quote>.+?)`\k<mark>
        | `(?<code>[^`]+)`
        | \[\[[^\]]+\]\]
        | \b(?<normative>can|cannot|may|must|optional|optionally|required|should|undefined):
        | \b(?<macro>code|[a-z]text|tag|attr):(?<target>[\w*]+(\.[\w*]+)*)
        | \b(?<macro>[a-z]+name|[a-z]+link|basetype|apiext):(?<target>\w+)(::pname:(?<member>\w+))?
        | \b(?<macro>[a-z]+):(?<target>(VK_|Vk|vk)\w+)
        | \*\*(?<content>.+?)\*\*
        | __(?<content>.+?)__
        | (?<![\w:;}*])\*(?<content>[^\s*]([^*]*[^\s*])?)\*(?![\w*])
        | (?<![\w:;}_])_(?<content>[^\s_](.*?\S)??)_(?!\w)
        | \^(?<superscript>[^\s^]+)\^
        | ~(?<subscript>[^\s~]+)~
        | \+\+(?<content>\S.*?)\+\+
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.ExplicitCapture)]
    private static partial Regex RegexInline();
}

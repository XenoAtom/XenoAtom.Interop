// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace XenoAtom.Interop.CodeGen.harfbuzz;

/// <summary>
/// The description of the HarfBuzz API that is not in its headers: the documentation, the version that introduced each item,
/// and how the parameters are used (output, optional, array and its length).
/// </summary>
/// <remarks>
/// It is read from the GObject introspection file (GIR) that HarfBuzz generates from its sources. The macros that the GIR file does
/// not contain are read from the comments of the headers.
/// </remarks>
internal sealed partial class HarfbuzzGir
{
    private static readonly XNamespace Core = "http://www.gtk.org/introspection/core/1.0";
    private static readonly XNamespace C = "http://www.gtk.org/introspection/c/1.0";

    /// <summary>
    /// The functions of hb-version.h: HarfBuzz leaves this header out of the introspection file.
    /// </summary>
    private static readonly GirFunction[] VersionFunctions =
    [
        new("hb_version")
        {
            Doc = "Returns the version of the native library as three integer components.",
            Version = "0.9.2",
            Parameters =
            [
                new("major") { Doc = "Library major version component", Direction = GirDirection.Out },
                new("minor") { Doc = "Library minor version component", Direction = GirDirection.Out },
                new("micro") { Doc = "Library micro version component", Direction = GirDirection.Out },
            ],
        },
        new("hb_version_string")
        {
            Doc = "Returns the version of the native library as a string with three components.",
            Version = "0.9.2",
            ReturnDoc = "Library version string",
            Parameters = [],
        },
        new("hb_version_atleast")
        {
            Doc = "Tests the version of the native library against a minimum value, as three integer components.",
            Version = "0.9.30",
            ReturnDoc = "`true` if the library is equal to or greater than the test value, `false` otherwise",
            Parameters =
            [
                new("major") { Doc = "Library major version component" },
                new("minor") { Doc = "Library minor version component" },
                new("micro") { Doc = "Library micro version component" },
            ],
        },
    ];

    /// <summary>
    /// The types without a documentation in HarfBuzz.
    /// </summary>
    private static readonly Dictionary<string, string> MissingDocs = new()
    {
        ["hb_var_int_t"] = "Four bytes that are read as integers of different sizes. HarfBuzz uses them for its own data in #hb_glyph_info_t and #hb_glyph_position_t.",
        ["hb_var_num_t"] = "Four bytes that are read as a float or as integers of different sizes.",
    };

    private readonly Dictionary<string, GirFunction> _functions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GirItem> _items = new(StringComparer.Ordinal);

    public HarfbuzzGir(string girFilePath, string includeFolder)
    {
        var ns = XDocument.Load(girFilePath).Root!.Element(Core + "namespace")!;

        foreach (var function in VersionFunctions)
        {
            _functions.Add(function.Name, function);
        }

        // The functions of a type are also listed as methods of this type: the plain function is the complete one
        foreach (var element in ns.Elements(Core + "function").Concat(ns.Descendants(Core + "constructor")).Concat(ns.Descendants(Core + "method")))
        {
            var function = ReadFunction(element, (string)element.Attribute(C + "identifier")!);
            _functions.TryAdd(function.Name, function);
        }

        foreach (var element in ns.Elements())
        {
            if ((string?)element.Attribute(C + "type") is not { } name || element.Name == Core + "function")
            {
                continue;
            }

            var members = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var member in element.Elements(Core + "member").Concat(element.Elements(Core + "field")))
            {
                if (GetDoc(member) is { } memberDoc)
                {
                    members[(string?)member.Attribute(C + "identifier") ?? (string)member.Attribute("name")!] = memberDoc;
                }
            }

            _items[name] = new GirItem(
                GetDoc(element) ?? MissingDocs.GetValueOrDefault(name),
                (string?)element.Attribute("version"),
                members,
                element.Name == Core + "callback" ? ReadFunction(element, name) : null,
                element.Name == Core + "bitfield");
        }

        foreach (var header in Directory.EnumerateFiles(includeFolder, "*.h"))
        {
            foreach (Match match in RegexMacroComment().Matches(File.ReadAllText(header)))
            {
                var name = match.Groups["name"].Value;
                if (_items.TryGetValue(name, out var item) && item.Doc != null)
                {
                    continue;
                }

                var doc = RegexCommentLine().Replace(match.Groups["doc"].Value, string.Empty);
                string? version = null;
                doc = RegexSince().Replace(doc, since =>
                {
                    version = since.Groups["version"].Value;
                    return string.Empty;
                });
                _items[name] = new GirItem(doc.Trim(), version, new Dictionary<string, string>(), null, false);
            }
        }
    }

    public bool TryGetFunction(string name, [NotNullWhen(true)] out GirFunction? function) => _functions.TryGetValue(name, out function);

    public bool TryGetItem(string name, [NotNullWhen(true)] out GirItem? item) => _items.TryGetValue(name, out item);

    private static GirFunction ReadFunction(XElement element, string name)
    {
        var returnValue = element.Element(Core + "return-value")!;
        var parameters = new List<GirParameter>();
        foreach (var parameter in element.Element(Core + "parameters")?.Elements() ?? [])
        {
            parameters.Add(new GirParameter((string)parameter.Attribute("name")!)
            {
                Doc = GetDoc(parameter),
                Direction = (string?)parameter.Attribute("direction") switch
                {
                    "out" => GirDirection.Out,
                    "inout" => GirDirection.InOut,
                    _ => GirDirection.In
                },
                IsNullable = (string?)parameter.Attribute("nullable") == "1",
                LengthIndex = GetLengthIndex(parameter),
            });
        }

        return new GirFunction(name)
        {
            Doc = GetDoc(element),
            Version = (string?)element.Attribute("version"),
            IsDeprecated = (string?)element.Attribute("deprecated") == "1",
            ReturnDoc = GetDoc(returnValue),
            ReturnLengthIndex = GetLengthIndex(returnValue),
            Parameters = parameters,
        };
    }

    private static int GetLengthIndex(XElement element) => (int?)element.Element(Core + "array")?.Attribute("length") ?? -1;

    private static string? GetDoc(XElement element) => element.Element(Core + "doc")?.Value;

    [GeneratedRegex(@"/\*\*\n \* (?<name>HB_\w+):[ ]*\n(?<doc>( \*[^/\n]*[^\n]*\n)+?) \*+/")]
    private static partial Regex RegexMacroComment();

    [GeneratedRegex(@"^ \*[ ]?", RegexOptions.Multiline)]
    private static partial Regex RegexCommentLine();

    [GeneratedRegex(@"^Since:[ ]*(?<version>[\d.]+)[ ]*\n?", RegexOptions.Multiline)]
    private static partial Regex RegexSince();
}

internal enum GirDirection
{
    In,
    Out,
    InOut,
}

/// <summary>A type, a constant or a callback.</summary>
/// <param name="Members">The documentation of the fields of a structure or of the items of an enum.</param>
/// <param name="Callback">The signature if the item is a callback.</param>
internal sealed record GirItem(string? Doc, string? Version, Dictionary<string, string> Members, GirFunction? Callback, bool IsFlags);

internal sealed record GirFunction(string Name)
{
    public string? Doc { get; init; }

    public string? Version { get; init; }

    public bool IsDeprecated { get; init; }

    public string? ReturnDoc { get; init; }

    /// <summary>The index of the parameter that receives the length of the returned array, or -1.</summary>
    public int ReturnLengthIndex { get; init; } = -1;

    public required List<GirParameter> Parameters { get; init; }
}

internal sealed record GirParameter(string Name)
{
    public string? Doc { get; init; }

    public GirDirection Direction { get; init; }

    public bool IsNullable { get; init; }

    /// <summary>The index of the parameter that has the length of this array, or -1 if the parameter is not such an array.</summary>
    public int LengthIndex { get; init; } = -1;
}

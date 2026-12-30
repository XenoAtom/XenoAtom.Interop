// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CppAst;

namespace XenoAtom.Interop.CodeGen.sdl3;

/// <summary>
/// What a C compiler makes of the headers of SDL on the systems of the package: sizes, offsets, signatures and constants.
/// The tests compare the binding with it.
/// </summary>
internal partial class Sdl3Abi
{
    private const string ValuePrefix = "sdl3_abi_";
    private const string CallPrefix = "sdl3_abi_call__";

    private static readonly (CppTargetCpu Cpu, string Vendor, string System)[] Targets64 =
    [
        (CppTargetCpu.X86_64, "pc", "windows"),
        (CppTargetCpu.ARM64, "pc", "windows"),
        (CppTargetCpu.X86_64, "apple", "macos11"),
        (CppTargetCpu.ARM64, "apple", "macos11"),
        (CppTargetCpu.X86_64, "linux", "gnu"),
        (CppTargetCpu.ARM64, "linux", "gnu"),
    ];

    private readonly List<string> _headers;
    private readonly Action<CppParserOptions> _configure;
    private readonly CppCompilation _windowsX86;
    private readonly List<CppCompilation> _all64;
    private readonly HashSet<string> _functionsForAllSystems;

    /// <summary>
    /// Compiles the headers for each system, and once for all systems together as the binding is.
    /// </summary>
    /// <param name="headers">The headers.</param>
    /// <param name="configure">Sets the defines and the folders.</param>
    /// <param name="allSystemsDefines">The defines to have the functions and the constants of all systems.</param>
    /// <param name="macros">The macros that are constants, with their type in C. A text is a <c>char*</c>.</param>
    /// <param name="isIgnored">Says that a macro is not in the binding. Any other one that is not a constant is an error.</param>
    public Sdl3Abi(List<string> headers, Action<CppParserOptions> configure, IEnumerable<string> allSystemsDefines, IReadOnlyList<(Regex Name, string Type)> macros, Func<CppMacro, bool> isIgnored)
    {
        _headers = headers;
        _configure = configure;

        var values = GetValues(Compile(CppTargetCpu.X86_64, "pc", "windows", null), macros, isIgnored);
        _windowsX86 = Compile(CppTargetCpu.X86, "pc", "windows", values);
        _all64 = Targets64.Select(x => Compile(x.Cpu, x.Vendor, x.System, values)).ToList();
        _functionsForAllSystems = _all64.Select(x => x.Functions.Select(f => f.Name)).Aggregate((x, y) => x.Intersect(y)).ToHashSet();

        var allSystemsValues = GetValues(Compile(CppTargetCpu.X86_64, "linux", "gnu", null, allSystemsDefines), macros, isIgnored);
        _all64.Add(Compile(CppTargetCpu.X86_64, "linux", "gnu", allSystemsValues, allSystemsDefines));
    }

    /// <summary>
    /// The headers can have a function for some systems only.
    /// </summary>
    public bool IsForAllSystems(string functionName) => _functionsForAllSystems.Contains(functionName);

    /// <summary>
    /// SDL aligns its structures to 4 bytes on Windows x86, where .NET aligns a number of 64 bits to 8 bytes.
    /// </summary>
    /// <returns><c>true</c> if .NET would give another offset to this field.</returns>
    public bool IsPackedOnWindowsX86(string structName, string fieldName)
        => _windowsX86.Classes.FirstOrDefault(x => x.Name == structName)?.Fields.FirstOrDefault(x => x.Name == fieldName) is { } field
           && field.Offset % 8 != 0
           && field.Type.GetCanonicalType() is CppPrimitiveType { SizeOf: 8 };

    /// <summary>
    /// Writes the file for the tests.
    /// </summary>
    /// <param name="file">The path of the file.</param>
    /// <param name="names">The names of the C declarations in the binding.</param>
    public void Save(string file, HashSet<string> names)
    {
        // Each compilation can have functions and constants that the ones before don't have, but not other values
        var lines = new Dictionary<string, string>();
        foreach (var line in _all64.SelectMany(x => GetLines(x, names)))
        {
            if (!lines.TryAdd(GetKey(line), line) && lines[GetKey(line)] != line)
            {
                throw new InvalidOperationException($"The systems with 64 bits are not the same: `{lines[GetKey(line)]}` and `{line}`");
            }
        }

        var linesX86 = GetLines(_windowsX86, names).ToDictionary(GetKey);
        var text = new StringBuilder();
        text.Append("# The headers of SDL, compiled by clang. The generator of XenoAtom.Interop writes this file for the tests.\n");
        text.Append("# all: the same on all systems. 64: on the systems with 64 bits. x86: on Windows x86, where SDL aligns its structures to 4 bytes.\n");
        text.Append("# In a function: the size of the result, then of the parameters. p is the size of a pointer.\n");
        text.Append("# In a call: a macro, the enum of its parameter, and the results for all values of the enum.\n");
        foreach (var (key, line) in lines)
        {
            linesX86.Remove(key, out var lineX86);
            text.Append(lineX86 == null || lineX86 == line ? $"all {line}\n" : $"64 {line}\nx86 {lineX86}\n");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text.ToString());

        // The kind and the name
        static string GetKey(string line) => string.Join(' ', line.Split(' ').Take(2));
    }

    private CppCompilation Compile(CppTargetCpu cpu, string vendor, string system, string? values, params IEnumerable<string> defines)
    {
        var options = new CppParserOptions
        {
            ParseMacros = values == null,
            ParseComments = false,
            PostHeaderText = values,
        };

        if (system == "windows")
        {
            options.ConfigureForWindowsMsvc(cpu);
        }
        else
        {
            options.TargetCpu = cpu;
            options.TargetVendor = vendor;
            options.TargetSystem = system;
        }
        _configure(options);
        options.Defines.AddRange(defines);

        var compilation = CppParser.ParseFiles(_headers, options);
        return compilation.HasErrors ? throw new InvalidOperationException($"The headers have errors for {cpu} {vendor} {system}:\n{compilation.Diagnostics}") : compilation;
    }

    /// <summary>
    /// Creates a variable for each constant, so the compiler calculates its value.
    /// </summary>
    private static string GetValues(CppCompilation compilation, IReadOnlyList<(Regex Name, string Type)> macros, Func<CppMacro, bool> isIgnored)
    {
        var values = new StringBuilder();
        var unknown = new List<string>();
        foreach (var macro in compilation.Macros.Where(x => x.Parameters == null && x.Tokens.Count > 0 && MacroNameRegex().IsMatch(x.Name)))
        {
            var type = macros.FirstOrDefault(x => x.Name.IsMatch(macro.Name)).Type;
            if (type != null)
            {
                values.Append(type switch
                {
                    "char*" => $"const char {ValuePrefix}{macro.Name}[] = {macro.Name};\n",
                    "float" => $"const float {ValuePrefix}{macro.Name} = (float)({macro.Name});\n",
                    _ => $"const long long {ValuePrefix}{macro.Name} = (long long)({macro.Name});\n",
                });
            }
            else if (!isIgnored(macro))
            {
                unknown.Add(macro.Name);
            }
        }

        foreach (var macro in compilation.Macros)
        {
            if (GetParameterType(macro) is not { } type)
            {
                continue;
            }

            foreach (var item in compilation.Enums.First(x => x.Name == type).Items)
            {
                values.Append($"const long long {CallPrefix}{macro.Name}__{type}__{item.Name} = (long long)({macro.Name}({item.Name}));\n");
            }
        }

        return unknown.Count == 0 ? values.ToString() : throw new InvalidOperationException($"These macros are neither constants nor ignored: {string.Join(' ', unknown)}");
    }

    /// <summary>
    /// The macros with one parameter that is an enum are written by hand in the binding: the tests call them with all values of the enum.
    /// </summary>
    private static string? GetParameterType(CppMacro macro) => macro.Parameters switch
    {
        ["format"] => "SDL_PixelFormat",
        ["cspace"] => "SDL_Colorspace",
        ["x"] when macro.Name.StartsWith("SDL_AUDIO_", StringComparison.Ordinal) && macro.Name != "SDL_AUDIO_FRAMESIZE" => "SDL_AudioFormat",
        ["X"] when macro.Name == "SDL_SCANCODE_TO_KEYCODE" => "SDL_Scancode",
        _ => null
    };

    private static List<string> GetLines(CppCompilation compilation, HashSet<string> names)
    {
        var lines = new List<string>();

        var calls = compilation.Fields.Where(x => x.Name.StartsWith(CallPrefix, StringComparison.Ordinal)).ToList();
        foreach (var call in calls.GroupBy(x => x.Name[CallPrefix.Length..x.Name.LastIndexOf("__", StringComparison.Ordinal)]))
        {
            lines.Add($"call {call.Key.Replace("__", " ")} {string.Join(' ', call.Select(GetValue))}");
        }

        foreach (var field in compilation.Fields.Except(calls).Where(x => x.Name.StartsWith(ValuePrefix, StringComparison.Ordinal)))
        {
            var name = field.Name[ValuePrefix.Length..];
            var value = GetValue(field);
            lines.Add(value is string text ? $"text {name} {text}" : $"value {name} {Convert.ToString(value, CultureInfo.InvariantCulture)}");
        }

        foreach (var item in compilation.Enums.Where(x => names.Contains(x.Name)).SelectMany(x => x.Items))
        {
            lines.Add($"value {item.Name} {item.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        foreach (var type in compilation.Enums.Cast<CppType>().Concat(compilation.Typedefs.Where(x => x.GetCanonicalType() is CppPrimitiveType)))
        {
            if (names.Contains(((ICppMember)type).Name))
            {
                lines.Add($"type {((ICppMember)type).Name} {GetSize(type)}");
            }
        }

        foreach (var cppClass in compilation.Classes.Where(x => x.IsDefinition && names.Contains(x.Name)))
        {
            lines.Add($"struct {cppClass.Name} {cppClass.SizeOf}");
            AddFields(cppClass, cppClass.Name, 0);
        }

        foreach (var function in compilation.Functions.Where(x => names.Contains(x.Name)))
        {
            lines.Add($"function {function.Name} {string.Join(' ', function.Parameters.Select(x => x.Type).Prepend(function.ReturnType).Select(GetSize))}");
        }

        return lines;

        static object GetValue(CppField field) => field.InitValue?.Value ?? throw new InvalidOperationException($"{field.Name} has no value");

        void AddFields(CppClass cppClass, string path, long offset)
        {
            foreach (var field in cppClass.Fields)
            {
                var fieldPath = $"{path}.{field.Name}";
                lines.Add($"field {fieldPath} {offset + field.Offset}");
                if (field.Type is CppClass { IsEmbeded: true } inner)
                {
                    AddFields(inner, fieldPath, offset + field.Offset);
                }
            }
        }
    }

    private static string GetSize(CppType type)
    {
        type = type.GetCanonicalType();
        return type switch
        {
            CppPointerType or CppReferenceType or CppArrayType or CppFunctionType => "p",
            // CppAst always has the size of Windows for a long: size_t is one on the other systems, and they all have 64 bits here
            CppPrimitiveType { Kind: CppPrimitiveKind.Long or CppPrimitiveKind.UnsignedLong } => "8",
            _ => type.SizeOf.ToString(CultureInfo.InvariantCulture)
        };
    }

    [GeneratedRegex("^SDLK?_")]
    private static partial Regex MacroNameRegex();
}

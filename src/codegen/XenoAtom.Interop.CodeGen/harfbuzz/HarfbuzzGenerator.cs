// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using CppAst;
using CppAst.CodeGen.CSharp;

namespace XenoAtom.Interop.CodeGen.harfbuzz;

/// <summary>
/// Generator for the HarfBuzz API.
/// </summary>
/// <remarks>
/// The types and the functions come from the headers. The documentation, the versions and the overloads with spans come from
/// the introspection file of HarfBuzz, see <see cref="HarfbuzzGir"/>.
/// </remarks>
internal partial class HarfbuzzGenerator(LibDescriptor descriptor) : GeneratorBase(descriptor)
{
    /// <summary>
    /// The oldest version of the native library that the tests of the binding run with.
    /// </summary>
    private static readonly Version OldestNativeVersion = new(15, 0, 0);

    /// <summary>
    /// Functions that are macros in C, because they only read a value. They have a body instead of a call to the native library.
    /// </summary>
    private static readonly Dictionary<string, string> InlineFunctions = new()
    {
        ["hb_color_get_alpha"] = "(byte)color.Value",
        ["hb_color_get_red"] = "(byte)(color.Value >> 8)",
        ["hb_color_get_green"] = "(byte)(color.Value >> 16)",
        ["hb_color_get_blue"] = "(byte)(color.Value >> 24)",
        ["hb_glyph_info_get_glyph_flags"] = "(hb_glyph_flags_t)info->mask & hb_glyph_flags_t.HB_GLYPH_FLAG_DEFINED",
    };

    private readonly List<CppFunction> _inlineFunctions = new();
    private HarfbuzzGir _gir = null!;
    private HarfbuzzDocMarkup _markup = null!;

    protected override async Task<CSharpCompilation?> Generate()
    {
        await UpdateNativeFiles();

        var package = Descriptor.ApkDeps[0];
        await Apk.ExtractFolders(package, "gir", "usr/share/gir-1.0/");
        var repository = Apk.GetPackages(ApkManager.DefaultArch)[package].Repository;
        var includeFolder = Path.Combine(Apk.GetPackageIncludeDirectory(package), "harfbuzz");
        _gir = new HarfbuzzGir(Path.Combine(Apk.GetSubCacheDirectory("gir", repository), "HarfBuzz-0.0.gir"), includeFolder);

        var csOptions = new CSharpConverterOptions()
        {
            DefaultClassLib = "harfbuzz",
            DefaultNamespace = "XenoAtom.Interop",
            DefaultOutputFilePath = "/harfbuzz_library.generated.cs",
            DefaultDllImportNameAndArguments = "LibraryName",
            TargetVendor = "linux",
            TargetSystem = "gnu",
            DefaultCallingConvention = CallingConvention.Cdecl,
            Defines =
            {
                // Defines for musl to override _Addr, _Int64, _Reg in bits/alltypes.h
                // See ApkIncludeHelper.ExtractFiles
                "XENO_ATOM_INTEROP",
                "HB_DISABLE_DEPRECATED",
            },

            DispatchOutputPerInclude = true,
            DisableRuntimeMarshalling = true,
            AllowMarshalForString = false,
            EnableAutoByRef = false,
            // size_t is an unsigned long in the headers of musl: a CULong would have only 32 bits on Windows
            MapCLongToIntPtr = true,

            // These types are plain numbers to compute with. The others are the name of a structure that has a private name in C.
            TypedefNoWrapForceList = { "hb_codepoint_t", "hb_position_t", "hb_mask_t", "hb_language_t", "hb_var_int_t", "hb_var_num_t" },

            MappingRules =
            {
                e => e.MapMacroToConst("HB_VERSION_(MAJOR|MINOR|MICRO)", "int"),
                e => e.MapMacroToConst("HB_VERSION_STRING", "char*"),
                e => e.MapMacroToConst("HB_BUDGET_(DEFAULT|UNLIMITED)", "long long"),
                e => e.MapMacroToConst("HB_(CODEPOINT|MAP_VALUE|SET_VALUE)_INVALID", "unsigned int"),
                e => e.MapMacroToConst("HB_TAG_(NONE|MAX|MAX_SIGNED)", "unsigned int"),
                e => e.MapMacroToConst("HB_FEATURE_GLOBAL_(START|END)", "unsigned int"),
                e => e.MapMacroToConst("HB_BUFFER_REPLACEMENT_CODEPOINT_DEFAULT", "unsigned int"),
                e => e.MapMacroToConst("HB_FONT_NO_VAR_NAMED_INSTANCE", "unsigned int"),
                e => e.MapMacroToConst("HB_UNICODE_MAX", "unsigned int"),
                e => e.MapMacroToConst("HB_PAINT_IMAGE_FORMAT_.*", "unsigned int"),
                e => e.MapMacroToConst("HB_OT_TAG_.*", "unsigned int"),
                e => e.MapMacroToConst("HB_OT_MAX_TAGS_PER_.*", "unsigned int"),
                e => e.MapMacroToConst("HB_OT_LAYOUT_(NO|DEFAULT)_.*_INDEX", "unsigned int"),
                e => e.MapMacroToConst("HB_OT_SHAPE_BUFFER_FORMAT_SERIAL", "unsigned int"),

                e => e.Map<CppEnum>("hb_ot_name_id_predefined_t").Name("hb_ot_name_id_t"),

                e => e.Map<CppClass>("__va_list_tag").Discard(),
            },
        };

        csOptions.Plugins.Add(new TypedefConverterPlugin());

        csOptions.SystemIncludeFolders.Add(Apk.GetPackageIncludeDirectory("musl-dev"));
        csOptions.AdditionalArguments.Add("-nostdinc");
        csOptions.IncludeFolders.Add(includeFolder);

        var files = new List<string>()
        {
            Path.Combine(includeFolder, "hb.h"),
            Path.Combine(includeFolder, "hb-ot.h"),
        };

        var csCompilation = CSharpConverter.Convert(files, csOptions)!;

        foreach (var message in csCompilation.Diagnostics.Messages)
        {
            Console.Error.WriteLine(message);
        }

        if (csCompilation.HasErrors)
        {
            Console.Error.WriteLine("Unexpected parsing errors");
            Environment.Exit(1);
        }

        var csClasses = csCompilation.Members.OfType<CSharpGeneratedFile>().Select(x => x.GetLibClassFromGeneratedFile()).ToList();
        RemovePrivateEnumItems(csClasses);

        _markup = new HarfbuzzDocMarkup(csClasses.SelectMany(x => x.Members).Select(GetName).OfType<string>().ToHashSet(StringComparer.Ordinal));

        foreach (var csElement in csClasses.SelectMany(x => x.Members).ToList())
        {
            switch (csElement)
            {
                case CSharpMethod csFunction:
                    ProcessFunction(csFunction);
                    break;
                case CSharpEnum or CSharpStruct or CSharpField:
                    ApplyDocumentation(csElement);
                    break;
            }
        }

        return csCompilation;
    }

    protected override string GetUrlDocumentationForCppFunction(CppFunction cppFunction)
    {
        // The website has one page for each header, with a few functions on the page of another one
        var page = cppFunction.Name switch
        {
            _ when cppFunction.Name.StartsWith("hb_color_get_", StringComparison.Ordinal) => "hb-ot-color",
            "hb_ot_shape_plan_collect_lookups" or "hb_ot_shape_plan_get_feature_tags" => "hb-ot-layout",
            _ => Path.GetFileNameWithoutExtension(cppFunction.SourceFile)
        };
        return $"https://harfbuzz.github.io/harfbuzz-{page}.html#{cppFunction.Name.Replace('_', '-')}";
    }

    protected override IEnumerable<CppFunction> GetAdditionalExportedCppFunctions() => _inlineFunctions;

    protected override string? GetNoteForCppFunction(CppFunction cppFunction)
        => _gir.TryGetFunction(cppFunction.Name, out var function) && IsNewerThanOldestVersion(function.Version) ? $"since {function.Version}" : null;

    protected override string GetNativeVersionMarkdown() =>
        $$"""
         This package has HarfBuzz for all these systems: a shared library, and a static one for NativeAOT. Both are built by XenoAtom.Interop from the source of the [official release]({{Descriptor.Release!.PageUrl}}). The file [`native-files.txt`](https://github.com/XenoAtom/XenoAtom.Interop/blob/main/src/harfbuzz/XenoAtom.Interop.harfbuzz/native-files.txt) has their hashes, and how each one was built.

         | System | Needs |
         | ------ | ----- |
         | `win-x64`, `win-x86`, `win-arm64` | |
         | `osx-x64` | macOS 10.15 |
         | `osx-arm64` | macOS 11.0 |
         | `linux-x64` | glibc 2.14 |
         | `linux-arm64` | glibc 2.17 |
         | `linux-musl-x64`, `linux-musl-arm64` | musl |

         - An application that is published for one runtime identifier only gets the shared library of this one, of 1.4 MB.
         - The files have all the functions of the [Supported API](#-supported-api) below, and no other library is needed: no C++ runtime, and no GLib, FreeType, ICU or Graphite.
         - It is the same compiler on all systems, Clang, which makes the fastest code for HarfBuzz. On Windows, a text takes 27% less time than with Visual C++.
         - The name of the library is `{{NativeName}}`. An application can also have the one of its system, as GTK does, or the one of HarfBuzzSharp: this binding always uses its own.
         - The license of HarfBuzz is in the folder `licenses` of the package. Its file `THIRD-PARTY-NOTICES.txt` has those of the work of others in HarfBuzz: an application has to ship them too.

         ### NativeAOT

         When an application is published with `PublishAot`, HarfBuzz is linked into its executable. There is no file of HarfBuzz to ship, and the executable is about 1 MB larger. This needs nothing in the project, also when the package comes through another one.

         To ship the shared library instead, turn this off in the project that is published:

         ```xml
         <PropertyGroup>
           <XenoAtomInteropHarfbuzzStaticLinking>false</XenoAtomInteropHarfbuzzStaticLinking>
         </PropertyGroup>
         ```

         ### Another library

         On a system that is not in the table, the library is loaded by the first of these names that is found:

         1. `libHarfBuzzSharp`, if the application references a package `HarfBuzzSharp.NativeAssets.*`.
         2. `libharfbuzz.so.0` on Linux, `libharfbuzz.0.dylib` on macOS, `harfbuzz.dll` or `libharfbuzz-0.dll` on Windows.
         3. `harfbuzz`, with the prefix and the extension of the platform.

         To load another library on any system, set `harfbuzz.HarfbuzzDllImporterResolver` before the first call. With NativeAOT, also turn off the static linking: the function is not called for a library that is a part of the executable.

         ```csharp
         var library = NativeLibrary.Load("/opt/homebrew/lib/libharfbuzz.0.dylib");
         harfbuzz.HarfbuzzDllImporterResolver = (libraryName, assembly, searchPath) => library;
         ```

         The oldest version that this package is tested with is `{{OldestNativeVersion}}`. A function that came later has its version in the [Supported API](#-supported-api) below: with an older library, calling it throws an `EntryPointNotFoundException`. HarfBuzz 15.0 also never ends with some broken fonts.
         """;

    private static bool IsNewerThanOldestVersion(string? version) => version != null && Version.Parse(version) > OldestNativeVersion;

    /// <summary>
    /// Removes the items that are only there to give the enum its size (<c>_HB_SCRIPT_MAX_VALUE</c>).
    /// </summary>
    private static void RemovePrivateEnumItems(List<CSharpClass> csClasses)
    {
        foreach (var csClass in csClasses)
        {
            foreach (var csField in csClass.Members.OfType<CSharpField>().Where(x => x.Name.StartsWith('_')).ToList())
            {
                csClass.Members.Remove(csField);
            }

            foreach (var csEnum in csClass.Members.OfType<CSharpEnum>())
            {
                foreach (var csItem in csEnum.Members.OfType<CSharpEnumItem>().Where(x => x.Name.StartsWith('_')).ToList())
                {
                    csEnum.Members.Remove(csItem);
                }
            }
        }
    }

    private void ProcessFunction(CSharpMethod csFunction)
    {
        var cppFunction = (CppFunction)csFunction.CppElement!;
        if (!_gir.TryGetFunction(cppFunction.Name, out var function) || function.Parameters.Count != csFunction.Parameters.Count)
        {
            throw new InvalidOperationException($"The introspection file doesn't describe the function {cppFunction.Name} of the headers");
        }

        if (function.IsDeprecated)
        {
            throw new InvalidOperationException($"The function {cppFunction.Name} is deprecated: it should not be in the headers with HB_DISABLE_DEPRECATED");
        }

        csFunction.Comment = CreateFunctionComment(function, csFunction, null);

        if (InlineFunctions.TryGetValue(cppFunction.Name, out var body))
        {
            csFunction.Attributes.Clear();
            csFunction.Modifiers = CSharpModifiers.Static;
            csFunction.BodyInline = (writer, _) => writer.Write(body);
            _inlineFunctions.Add(cppFunction);
        }

        CreateOverloads(csFunction, function);
    }

    private static string? GetName(CSharpElement element) => element switch
    {
        CSharpNamedType csType => csType.Name,
        CSharpMethod csMethod => csMethod.Name,
        CSharpField csField => csField.Name,
        _ => null
    };

    private void ApplyDocumentation(CSharpElement csElement)
    {
        var name = csElement is CSharpEnum { Name: "hb_ot_name_id_t" } ? "hb_ot_name_id_predefined_t" : GetName(csElement)!;

        // The constant of an item of an enum receives its documentation with the enum
        if (csElement is CSharpField { FieldType: CSharpEnum })
        {
            return;
        }

        if (!_gir.TryGetItem(name, out var item) || item.Doc == null)
        {
            throw new InvalidOperationException($"No documentation for {name}");
        }

        var blocks = _markup.ToBlocks(item.Doc, []);

        if (item.Callback is { } callback)
        {
            AddCallbackSignature(blocks, (CSharpStruct)csElement, callback);
        }

        ((ICSharpWithComment)csElement).Comment = CreateComment(blocks, string.Empty, item.Version);

        switch (csElement)
        {
            case CSharpEnum csEnum:
                csEnum.IsFlags = item.IsFlags;
                foreach (var csItem in csEnum.Members.OfType<CSharpEnumItem>())
                {
                    csItem.Comment = CreateMemberComment(csItem.Name);
                }

                foreach (var csField in ((CSharpClass)csEnum.Parent!).Members.OfType<CSharpField>().Where(x => x.FieldType == csEnum))
                {
                    csField.Comment = CreateMemberComment(csField.Name);
                }
                break;

            case CSharpStruct csStruct:
                foreach (var csField in csStruct.Members.OfType<CSharpField>())
                {
                    csField.Comment = CreateMemberComment(csField.Name) ?? CreateComment([GetUndocumentedField(csStruct)], string.Empty, null);

                    // CppAst has one kind for char and signed char: a fixed array of them is an array of bytes
                    if (csField is { Name: "i8", FieldType: CSharpFixedArrayType csArray })
                    {
                        csField.FieldType = new CSharpFixedArrayType(CSharpPrimitiveType.SByte(), csArray.Size);
                    }
                }
                break;
        }

        static string GetUndocumentedField(CSharpStruct csStruct)
            => csStruct.Name is "hb_var_int_t" or "hb_var_num_t" ? "<para>The four bytes with this type.</para>" : "<para>Private to HarfBuzz.</para>";

        CSharpFullComment? CreateMemberComment(string memberName)
            => item.Members.TryGetValue(memberName, out var memberDoc) ? CreateComment([$"<para>{_markup.ToSingleBlock(memberDoc, [])}</para>"], string.Empty, null) : null;
    }

    /// <summary>
    /// Function pointers have no names for their parameters: the documentation of the type gives the signature.
    /// </summary>
    private void AddCallbackSignature(List<string> blocks, CSharpStruct csStruct, GirFunction callback)
    {
        var csFunctionPointer = (CSharpFunctionPointer)csStruct.Members.OfType<CSharpProperty>().First(x => x.Name == "Value").ReturnType!;
        var parameterNames = callback.Parameters.Select(x => x.Name).ToList();
        if (csFunctionPointer.Parameters.Count != parameterNames.Count)
        {
            throw new InvalidOperationException($"The introspection file doesn't describe the callback {callback.Name} of the headers");
        }

        var parameters = csFunctionPointer.Parameters.Select((x, i) => $"{GetTypeName(x.ParameterType!)} {parameterNames[i]}");
        blocks.Add($"<code>\n{HarfbuzzDocMarkup.Escape($"{GetTypeName(csFunctionPointer.ReturnType)} {callback.Name}({string.Join(", ", parameters)})")}\n</code>");

        var items = callback.Parameters
            .Where(x => x.Doc != null)
            .Select(x => (x.Name, x.Doc))
            .Append((Name: "Returns", Doc: callback.ReturnDoc))
            .Where(x => x.Doc != null)
            .Select(x => $"<item><term>{x.Name}</term><description>{_markup.ToSingleBlock(x.Doc!, [])}</description></item>");
        blocks.Add($"<list type=\"bullet\">\n{string.Join('\n', items)}\n</list>");
    }

    private CSharpFullComment CreateFunctionComment(GirFunction function, CSharpMethod csFunction, Dictionary<string, string>? parameterDocs)
    {
        var parameterNames = csFunction.Parameters.Select(x => x.Name.TrimStart('@')).ToList();
        var blocks = _markup.ToBlocks(function.Doc!, parameterNames);

        var builder = new StringBuilder();
        foreach (var parameterName in parameterNames)
        {
            string? parameterDoc = null;
            if (parameterDocs?.TryGetValue(parameterName, out parameterDoc) != true && function.Parameters.Find(x => x.Name == parameterName)?.Doc is { } girDoc)
            {
                parameterDoc = _markup.ToSingleBlock(girDoc, parameterNames);
            }

            if (parameterDoc != null)
            {
                builder.Append($"<param name=\"{parameterName}\">{parameterDoc}</param>\n");
            }
        }

        if (function.ReturnDoc != null)
        {
            builder.Append($"<returns>{_markup.ToSingleBlock(function.ReturnDoc, parameterNames)}</returns>\n");
        }

        return CreateComment(blocks, builder.ToString(), function.Version, true);
    }

    /// <summary>
    /// Creates a comment with the first block as the summary, and the others as the remarks.
    /// </summary>
    private static CSharpFullComment CreateComment(List<string> blocks, string parameters, string? version, bool isFunction = false)
    {
        var builder = new StringBuilder();
        if (blocks.Count > 0)
        {
            builder.Append($"<summary>\n{HarfbuzzDocMarkup.RemoveParagraph(blocks[0])}\n</summary>\n");
        }

        builder.Append(parameters);

        var remarks = blocks.Skip(1).ToList();
        if (version != null)
        {
            remarks.Add(isFunction && IsNewerThanOldestVersion(version)
                ? $"<para>Since HarfBuzz {version}. With an older native library, the call throws an <see cref=\"EntryPointNotFoundException\"/>.</para>"
                : $"<para>Since HarfBuzz {version}.</para>");
        }

        if (remarks.Count > 0)
        {
            builder.Append($"<remarks>\n{string.Join('\n', remarks)}\n</remarks>\n");
        }

        return new CSharpFullComment { Children = { new CSharpTextComment(builder.ToString()) { IsHtmlText = true } } };
    }

    private static string GetTypeName(CSharpType csType)
    {
        var writer = new CppAst.CodeGen.Common.CodeWriter(new CppAst.CodeGen.Common.CodeWriterOptions(new Zio.FileSystems.MemoryFileSystem()));
        using var text = new StringWriter();
        writer.PushOutput(text, false);
        csType.DumpReferenceTo(writer);
        return text.ToString().Replace("harfbuzz.", string.Empty);
    }

    private class TypedefConverterPlugin : ICSharpConverterPlugin
    {
        public void Register(CSharpConverter converter, CSharpConverterPipeline pipeline) => pipeline.TypedefConverters.Add(ProcessTypedef);

        private static CSharpElement? ProcessTypedef(CSharpConverter converter, CppTypedef cppTypedef, CSharpElement context)
        {
            // The same callback under another name (hb_font_get_glyph_h_advance_func_t): use the type of the callback
            if (cppTypedef.ElementType is CppTypedef aliasOf && aliasOf.Name.EndsWith("_func_t", StringComparison.Ordinal))
            {
                return converter.GetCSharpType(aliasOf, context);
            }

            // An unsigned int in C, with an enum for the predefined values: an enum can hold them all.
            // The mapping rule renames the enum when it is converted, before or after this typedef.
            if (cppTypedef.Name == "hb_ot_name_id_t")
            {
                return converter.GetCSharpType(converter.CurrentCppCompilation!.Enums.First(x => x.Name is "hb_ot_name_id_predefined_t" or "hb_ot_name_id_t"), context);
            }

            return null;
        }
    }
}

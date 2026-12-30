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
using CppAst.CodeGen.Common;
using CppAst.CodeGen.CSharp;

namespace XenoAtom.Interop.CodeGen.accesskit;

/// <summary>
/// Generator for the C API of AccessKit.
/// </summary>
/// <remarks>
/// Alpine Linux doesn't have AccessKit: the header and the native binaries come from its official release, see <see cref="NativeRelease"/>.
/// The binaries that the release doesn't have are built from its source.
/// </remarks>
internal partial class AccesskitGenerator(LibDescriptor descriptor) : GeneratorBase(descriptor)
{
    /// <summary>
    /// The start of the names of the functions that only one system has, with the name of this system.
    /// </summary>
    private static readonly (string Prefix, string System)[] SystemPrefixes =
    [
        ("accesskit_windows_", "Windows"),
        ("accesskit_macos_", "macOS"),
        ("accesskit_unix_", "Linux"),
    ];

    protected override async Task<CSharpCompilation?> Generate()
    {
        var releaseFolder = await ExtractRelease();
        await UpdateNativeFiles(releaseFolder);

        var includeFolder = Path.Combine(releaseFolder, "include");
        var csOptions = new CSharpConverterOptions()
        {
            DefaultClassLib = "accesskit",
            DefaultNamespace = "XenoAtom.Interop",
            DefaultOutputFilePath = "/accesskit_library.generated.cs",
            DefaultDllImportNameAndArguments = "LibraryName",
            TargetVendor = "linux",
            TargetSystem = "gnu",
            DefaultCallingConvention = CallingConvention.Cdecl,
            Defines =
            {
                // Defines for musl to override _Addr, _Int64, _Reg in bits/alltypes.h
                // See ApkIncludeHelper.ExtractFiles
                "XENO_ATOM_INTEROP",

                // The functions of all systems: __linux__ is there already
                "_WIN32",
                "ACCESSKIT_MACOS",
            },

            DispatchOutputPerInclude = true,
            DisableRuntimeMarshalling = true,
            AllowMarshalForString = false,
            EnableAutoByRef = false,
            // size_t is an unsigned long in the headers of musl: a CULong would have only 32 bits on Windows
            MapCLongToIntPtr = true,

            // Plain numbers and pointers, as in C
            TypedefNoWrapForceList = { "accesskit_node_id", "accesskit_tree_update_factory_userdata", "HWND", "WPARAM", "LPARAM", "LRESULT" },

            MappingRules =
            {
                // A variable of the native library. It is written by hand in accesskit.extensions.cs.
                e => e.Map<CppField>("ACCESSKIT_TREE_ID_ROOT").Discard(),
                e => e.Map<CppClass>("__va_list_tag").Discard(),
            },
        };

        csOptions.SystemIncludeFolders.Add(Apk.GetPackageIncludeDirectory("musl-dev"));
        csOptions.SystemIncludeFolders.Add(Path.Combine(AppContext.BaseDirectory, "accesskit", "sys_includes"));
        csOptions.AdditionalArguments.Add("-nostdinc");
        csOptions.IncludeFolders.Add(includeFolder);

        var csCompilation = CSharpConverter.Convert([Path.Combine(includeFolder, "accesskit.h")], csOptions)!;

        foreach (var message in csCompilation.Diagnostics.Messages)
        {
            Console.Error.WriteLine(message);
        }

        if (csCompilation.HasErrors)
        {
            Console.Error.WriteLine("Unexpected parsing errors");
            Environment.Exit(1);
        }

        foreach (var csFunction in csCompilation.AllFunctions.ToList())
        {
            ProcessBoolArgumentsFunction(csFunction);
            CreateOverloads(csFunction);
        }

        // A function that returns a text can return null, and generated code has no annotations without this directive
        foreach (var csFile in csCompilation.Members.OfType<CSharpGeneratedFile>())
        {
            var firstUsing = csFile.Members.ToList().FindIndex(x => x is CSharpUsingDeclaration);
            csFile.Members.Insert(Math.Max(0, firstUsing), new CSharpLineElement("#nullable enable"));
            AnnotateEquals(csFile);
        }

        return csCompilation;
    }

    /// <summary>
    /// The structs for the callbacks override Equals without the annotation of the base method.
    /// </summary>
    private static void AnnotateEquals(ICSharpContainer csContainer)
    {
        foreach (var csMember in csContainer.Members)
        {
            if (csMember is CSharpLineElement csLine)
            {
                var text = csLine.Text;
                csLine.Text = () => text().Replace("Equals(object obj)", "Equals(object? obj)");
            }
            else if (csMember is ICSharpContainer csInner)
            {
                AnnotateEquals(csInner);
            }
        }
    }

    protected override string? GetNoteForCppFunction(CppFunction cppFunction) => GetSystem(cppFunction);

    protected override string? GetRemarksForCppFunction(CppFunction cppFunction)
        => GetSystem(cppFunction) is { } system ? $"Only the library for {system} has this function. On another system, the call throws an EntryPointNotFoundException." : null;

    protected override string GetNativeVersionMarkdown() =>
        $"""
         This package has the native binaries of AccessKit, because no other package has them for .NET. The file [`{NativeFiles.ListFileName}`](https://github.com/XenoAtom/XenoAtom.Interop/blob/main/src/accesskit/{ManagedPackageName}/{NativeFiles.ListFileName}) has their hashes, and how each one was made.

         | System | Origin | Needs |
         | ------ | ------ | ----- |
         | {string.Join(", ", ReleaseFiles.Where(x => !x.RuntimeIdentifier.StartsWith("linux", StringComparison.Ordinal)).Select(x => $"`{x.RuntimeIdentifier}`"))} | [official release]({Descriptor.Release!.PageUrl}) | |
         | `linux-x64` | [official release]({Descriptor.Release.PageUrl}), without its debug information | glibc 2.34 |
         | `linux-arm64` | built by XenoAtom.Interop | glibc 2.18 |
         | `linux-musl-x64`, `linux-musl-arm64` | built by XenoAtom.Interop | musl, `libgcc` |

         - An application that is published for one runtime identifier only gets the file of this one: about 0.8 MB on macOS, 0.4 MB on Windows and up to 2 MB on Linux.
         - The file for `linux-x64` has 23 MB in the release, because of its debug information. It is removed here with `{StripCommand}`, and nothing else is changed.
         - The release has no file for Linux on Arm, and none for Alpine Linux. These files are built from the source of the same version, without a change, and have the same functions.
         - `linux-x64` works from Debian 12 and Ubuntu 22.04 on. On these two, `ldd` says ``weak version `GLIBC_2.39' not found`` about it: it does no harm, and .NET loads it without a message. Debian 11 and Ubuntu 20.04 have an older glibc, and can't load the library.
         - Check with `accesskit.TryLoad()` before the first call: it returns `false` when there is no library for the system, or when the system can't load it.
         - The native binaries have the licenses of AccessKit: MIT or Apache 2.0, and BSD-3-Clause for the parts that come from Chromium. They are in the folder `licenses` of the package.

         To load another library, set `accesskit.AccesskitDllImporterResolver` before the first call.
         """;

    protected override string GetUrlDocumentationForCppFunction(CppFunction cppFunction)
        => $"https://github.com/AccessKit/accesskit-c/blob/{Descriptor.Release!.Version}/include/accesskit.h#L{cppFunction.Span.Start.Line}";

    private static string? GetSystem(CppFunction cppFunction)
        => SystemPrefixes.FirstOrDefault(x => cppFunction.Name.StartsWith(x.Prefix, StringComparison.Ordinal)).System;

    /// <summary>
    /// Creates the overloads that make a function easier to call:
    /// an array and its length are a span, a text is a span of characters or of UTF-8 bytes, and a returned text is a string that is freed.
    /// </summary>
    private static void CreateOverloads(CSharpMethod csFunction)
    {
        var name = csFunction.Name;
        var parameters = csFunction.Parameters;

        if (GetPointedKind(csFunction.ReturnType!) == CppPrimitiveKind.Char)
        {
            // As the other libraries: the function with the name of the native one returns a string, the raw one ends with _
            var csString = CreateOverload(csFunction, name, csFunction);
            csString.ReturnType = new CSharpFreeType("string?");
            csFunction.Name = $"{name}_";
            var argument = parameters[0].Name;
            csString.Body = (writer, _) =>
            {
                writer.WriteLine($"var text = {csFunction.Name}({argument});");
                writer.WriteLine("var result = Utf8CustomMarshaller.ConvertToManaged(text);");
                writer.WriteLine("if (text != null) accesskit_string_free(text);");
                writer.WriteLine("return result;");
            };
            return;
        }

        var lengthIndex = parameters.FindIndex(x => x.Name == "length");
        if (lengthIndex < 0)
        {
            return;
        }

        // accesskit_node_set_children(node, length, values), but accesskit_node_set_label_with_length(node, value, length)
        var isLengthFirst = lengthIndex + 1 < parameters.Count;
        var index = isLengthFirst ? lengthIndex : lengthIndex - 1;
        var pointer = parameters[isLengthFirst ? lengthIndex + 1 : index];
        if (pointer.ParameterType is not CSharpPointerType { ElementType: var elementType })
        {
            throw new InvalidOperationException($"The parameter {pointer.Name} of {name} was expected to be an array");
        }

        const string withLength = "_with_length";
        var overloadName = name.EndsWith(withLength, StringComparison.Ordinal) ? name[..^withLength.Length] : name;
        var before = parameters.Take(index).Select(x => x.Name).ToList();

        var csSpan = CreateOverload(csFunction, overloadName, csFunction);
        ReplaceArray(csSpan, index, pointer, elementType);
        csSpan.Body = (writer, _) =>
        {
            // An empty span is a null pointer here, and AccessKit doesn't accept one
            var typeName = GetTypeName(elementType);
            writer.WriteLine($"{typeName} none = default;");
            writer.WriteLine($"fixed ({typeName}* {pointer.Name}__ = {pointer.Name})");
            writer.OpenBraceBlock();
            var address = $"{pointer.Name}.IsEmpty ? &none : {pointer.Name}__";
            var array = isLengthFirst ? $"(nuint){pointer.Name}.Length, {address}" : $"{address}, (nuint){pointer.Name}.Length";
            writer.WriteLine($"{name}({string.Join(", ", before.Append(array))});");
            writer.CloseBraceBlock();
        };

        if (GetPointedKind(pointer.ParameterType) == CppPrimitiveKind.Char)
        {
            var csText = CreateOverload(csFunction, overloadName, csSpan);
            ReplaceArray(csText, index, pointer, CSharpPrimitiveType.Char());
            csText.Body = (writer, _) =>
            {
                writer.WriteLine("scoped Utf8CustomMarshaller.ManagedToUnmanagedIn marshaller = new();");
                writer.WriteLine("try");
                writer.OpenBraceBlock();
                writer.WriteLine($"marshaller.FromManaged({pointer.Name}.IsEmpty ? \"\" : {pointer.Name}, stackalloc byte[Utf8CustomMarshaller.ManagedToUnmanagedIn.BufferSize]);");
                writer.WriteLine($"{name}({string.Join(", ", before.Append("marshaller.ToUnmanaged(), (nuint)marshaller.Length"))});");
                writer.CloseBraceBlock();
                writer.WriteLine("finally");
                writer.OpenBraceBlock();
                writer.WriteLine("marshaller.Free();");
                writer.CloseBraceBlock();
            };
        }
    }

    private static CSharpMethod CreateOverload(CSharpMethod csFunction, string name, CSharpMethod csPrevious)
    {
        var csOverload = csFunction.Clone();
        csOverload.Name = name;
        csOverload.IsManaged = true;
        csOverload.Attributes.Clear();
        csOverload.Modifiers = CSharpModifiers.Static;

        // The notes in the header about the memory are for the pointers
        csOverload.Comment = null;

        var members = ((ICSharpContainer)csPrevious.Parent!).Members;
        members.Insert(members.IndexOf(csPrevious) + 1, csOverload);
        return csOverload;
    }

    private static void ReplaceArray(CSharpMethod csOverload, int index, CSharpParameter pointer, CSharpType elementType)
    {
        csOverload.Parameters.RemoveAt(index);
        csOverload.Parameters[index] = new CSharpParameter(pointer.Name) { ParameterType = new CSharpGenericTypeReference("ReadOnlySpan", [elementType]) };
    }

    private static CppPrimitiveKind? GetPointedKind(CSharpType csType)
        => csType.CppElement is CppType cppType && cppType.TryGetElementTypeFromPointer(out _, out var elementType) && elementType is CppPrimitiveType primitive ? primitive.Kind : null;

    private static string GetTypeName(CSharpType csType)
    {
        var writer = new CodeWriter(new CodeWriterOptions(new Zio.FileSystems.MemoryFileSystem()));
        using var text = new StringWriter();
        writer.PushOutput(text, false);
        csType.DumpReferenceTo(writer);
        return text.ToString();
    }
}

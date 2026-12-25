// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Linq;
using CppAst;
using CppAst.CodeGen.Common;
using CppAst.CodeGen.CSharp;

namespace XenoAtom.Interop.CodeGen.harfbuzz;

/// <summary>
/// Creates the overloads that replace the pointers of a function: an array and its length by a span, a text by a span of
/// <see cref="byte"/> or <see cref="char"/>, a single value by an <c>out</c>, <c>ref</c> or <c>in</c> parameter.
/// </summary>
partial class HarfbuzzGenerator
{
    /// <summary>
    /// Functions without generated overloads: they keep the pointer they receive, or return a pointer into the text.
    /// Their overloads are written by hand in harfbuzz.extensions.cs.
    /// </summary>
    private static readonly HashSet<string> FunctionsWithoutOverload =
    [
        "hb_blob_create",
        "hb_blob_create_or_fail",
        "hb_buffer_deserialize_glyphs",
        "hb_buffer_deserialize_unicode",
    ];

    /// <summary>
    /// Pointers to a single value that stay pointers: callbacks receive them as pointers, and pass them on.
    /// A user data key is identified by its address, which must not move.
    /// </summary>
    private static readonly HashSet<string> TypesPassedByPointer = ["hb_draw_state_t", "hb_color_line_t", "hb_user_data_key_t"];

    /// <summary>
    /// The arrays that the introspection file describes as pointers to a single value, with the parameter that has their length.
    /// </summary>
    private static readonly Dictionary<string, (string Array, string Length)[]> MissingArrays = new()
    {
        ["hb_ot_layout_lookup_would_substitute"] = [("glyphs", "glyphs_length")],
        ["hb_ot_layout_script_select_language"] = [("language_tags", "language_count")],
        ["hb_ot_layout_script_select_language2"] = [("language_tags", "language_count")],
        ["hb_ot_layout_table_find_feature_variations"] = [("coords", "num_coords")],
        ["hb_ot_layout_table_select_script"] = [("script_tags", "script_count")],
        ["hb_ot_tags_from_script_and_language"] = [("script_tags", "script_count"), ("language_tags", "language_count")],
        ["hb_ot_var_normalize_coords"] = [("design_coords", "coords_length"), ("normalized_coords", "coords_length")],
        ["hb_ot_var_normalize_variations"] = [("variations", "variations_length")],
    };

    /// <summary>
    /// The functions that return an array that the introspection file describes as a pointer to a single value.
    /// </summary>
    private static readonly HashSet<string> MissingReturnArrays = ["hb_font_get_var_coords_design", "hb_font_get_var_coords_normalized"];

    private enum OverloadKind
    {
        /// <summary>The same parameter.</summary>
        None,
        /// <summary>A span instead of a pointer to an array.</summary>
        Span,
        /// <summary>A span of UTF-8 bytes, or of characters that are converted to UTF-8.</summary>
        Text,
        /// <summary>A text without a length: the overload adds the null terminator.</summary>
        ZeroTerminatedText,
        /// <summary>The length of an array, removed because the span has it.</summary>
        Length,
        /// <summary>The capacity of an array on input, and the number of elements written on output.</summary>
        WrittenLength,
        /// <summary>The number of bytes between two elements of an array, removed because the elements of a span are contiguous.</summary>
        Stride,
        Out,
        Ref,
        In,
    }

    private class OverloadParameter(CSharpParameter source)
    {
        public CSharpParameter Source { get; } = source;

        /// <summary>The name of the parameter in the overload.</summary>
        public string Name { get; set; } = source.Name;

        public string LocalName => $"{Source.Name.TrimStart('@')}__";

        public OverloadKind Kind { get; set; }

        /// <summary>The type of the elements in C, for a parameter that is a pointer.</summary>
        public CSharpType? ElementType { get; init; }

        /// <summary>The array of this length or stride. If several arrays have the same length, the first one.</summary>
        public OverloadParameter? Array { get; set; }

        /// <summary>The length of this array.</summary>
        public OverloadParameter? Length { get; set; }

        public bool IsConst { get; init; }

        public bool IsNullable { get; init; }
    }

    private void CreateOverloads(CSharpMethod csFunction, GirFunction function)
    {
        var hasReturnedArray = function.ReturnLengthIndex >= 0 || MissingReturnArrays.Contains(function.Name);
        var returnLengthIndex = function.ReturnLengthIndex >= 0 ? function.ReturnLengthIndex : csFunction.Parameters.Count - 1;

        if (!hasReturnedArray && csFunction.ReturnType is CSharpPointerType { ElementType: CSharpPrimitiveType { Kind: CSharpPrimitiveKind.Byte } })
        {
            // As the other libraries: the function with the name of the native one returns a string, the raw one ends with _
            var csStringFunction = csFunction.Clone();
            csFunction.Name = $"{csFunction.Name}_";
            csStringFunction.IsManaged = true;
            csStringFunction.ReturnType = new CSharpTypeWithAttributes(CSharpPrimitiveType.String())
            {
                Attributes = { new CSharpMarshalUsingAttribute("typeof(Utf8CustomMarshaller)") { Scope = CSharpAttributeScope.Return } }
            };
            InsertOverload(csFunction, csStringFunction);
            return;
        }

        if (FunctionsWithoutOverload.Contains(function.Name))
        {
            return;
        }

        var parameters = GetOverloadParameters(csFunction, function);
        if (hasReturnedArray)
        {
            parameters[returnLengthIndex].Kind = OverloadKind.WrittenLength;
        }

        if (parameters.All(x => x.Kind == OverloadKind.None))
        {
            return;
        }

        var csPrevious = CreateOverload(csFunction, function, parameters, hasReturnedArray, false, csFunction);

        // The clusters of hb_buffer_add_utf8 are indices of bytes: use hb_buffer_add_utf16 with characters
        if (parameters.Any(x => x.Kind is OverloadKind.Text or OverloadKind.ZeroTerminatedText) && function.Name != "hb_buffer_add_utf8")
        {
            CreateOverload(csFunction, function, parameters, hasReturnedArray, true, csPrevious);
        }
    }

    private static List<OverloadParameter> GetOverloadParameters(CSharpMethod csFunction, GirFunction function)
    {
        var parameters = new List<OverloadParameter>();
        foreach (var csParameter in csFunction.Parameters)
        {
            var cppType = (CppType)csParameter.ParameterType!.CppElement!;
            cppType.TryGetElementTypeFromPointer(out var isConst, out _);
            parameters.Add(new OverloadParameter(csParameter)
            {
                ElementType = (csParameter.ParameterType as CSharpPointerType)?.ElementType,
                IsConst = isConst,
                IsNullable = function.Parameters[parameters.Count].IsNullable,
            });
        }

        // Arrays with their length
        MissingArrays.TryGetValue(function.Name, out var missingArrays);
        for (var i = 0; i < parameters.Count; i++)
        {
            var parameter = parameters[i];
            var lengthIndex = function.Parameters[i].LengthIndex;
            if (missingArrays?.FirstOrDefault(x => x.Array == parameter.Name) is { Length: { } lengthName })
            {
                lengthIndex = parameters.FindIndex(x => x.Name == lengthName);
                if (lengthIndex < 0)
                {
                    throw new InvalidOperationException($"The function {function.Name} doesn't have a parameter {lengthName}");
                }
            }

            if (lengthIndex >= 0)
            {
                SetArray(parameter, parameters[lengthIndex]);
            }
            else if (parameter.Name.StartsWith("first_", StringComparison.Ordinal) && i + 1 < parameters.Count && parameters[i + 1].Name.EndsWith("_stride", StringComparison.Ordinal))
            {
                // (unsigned count, const hb_codepoint_t *first_glyph, unsigned glyph_stride)
                SetArray(parameter, parameters.Single(x => x.Name == "count"));
                parameter.Name = $"{parameter.Name["first_".Length..]}s";
                parameters[i + 1].Kind = OverloadKind.Stride;
                parameters[i + 1].Array = parameter;
            }
        }

        // Single values
        for (var i = 0; i < parameters.Count; i++)
        {
            var parameter = parameters[i];
            if (parameter.Kind != OverloadKind.None || parameter.ElementType is null or CSharpPrimitiveType { Kind: CSharpPrimitiveKind.Void })
            {
                continue;
            }

            if (parameter.IsConst)
            {
                if (IsChar(parameter))
                {
                    parameter.Kind = OverloadKind.ZeroTerminatedText;
                }
                else if (parameter is { ElementType: CSharpStruct csStruct, IsNullable: false } && csStruct.Members.OfType<CSharpField>().Any())
                {
                    parameter.Kind = OverloadKind.In;
                }
            }
            else if (!IsChar(parameter) && !TypesPassedByPointer.Contains(GetTypeName(parameter.ElementType)))
            {
                // Not for a char*, which is a buffer: hb_tag_to_string writes four characters
                parameter.Kind = function.Parameters[i].Direction switch
                {
                    GirDirection.Out => OverloadKind.Out,
                    GirDirection.InOut => OverloadKind.Ref,
                    // hb_feature_to_string and hb_variation_to_string only read the value
                    _ when function.Name.EndsWith("_to_string", StringComparison.Ordinal) && parameter.ElementType is CSharpStruct => OverloadKind.In,
                    _ when function.Name == "hb_segment_properties_overlay" => OverloadKind.Ref,
                    _ => OverloadKind.None
                };
            }
        }

        return parameters;

        static void SetArray(OverloadParameter array, OverloadParameter length)
        {
            array.Kind = array.IsConst && IsChar(array) ? OverloadKind.Text : OverloadKind.Span;
            array.Length = length;
            length.Array ??= array;
            length.Kind = length.ElementType != null ? OverloadKind.WrittenLength : OverloadKind.Length;
        }

        static bool IsChar(OverloadParameter parameter)
            => parameter.Source.ParameterType!.CppElement is CppPointerType { ElementType: var elementType }
               && (elementType is CppQualifiedType qualifiedType ? qualifiedType.ElementType : elementType) is CppPrimitiveType { Kind: CppPrimitiveKind.Char };
    }

    private CSharpMethod CreateOverload(CSharpMethod csFunction, GirFunction function, List<OverloadParameter> parameters, bool returnsArray, bool convertsText, CSharpMethod csPrevious)
    {
        var csOverload = csFunction.Clone();
        csOverload.IsManaged = true;
        csOverload.Attributes.Clear();
        csOverload.Modifiers = CSharpModifiers.Static;
        csOverload.Parameters.Clear();

        // The names in HarfBuzz are hb_buffer_add_utf16 and hb_ot_name_get_utf16
        var isUtf16 = function.Name.EndsWith("_utf16", StringComparison.Ordinal);
        var parameterDocs = new Dictionary<string, string>();

        foreach (var parameter in parameters)
        {
            var csParameter = parameter.Source.Clone();
            csParameter.Name = parameter.Name;

            switch (parameter.Kind)
            {
                case OverloadKind.Length or OverloadKind.Stride:
                    continue;

                case OverloadKind.WrittenLength:
                    if (parameter.Array is null)
                    {
                        // The length of the returned array
                        continue;
                    }
                    csParameter.ParameterType = new CSharpRefType(CSharpRefKind.Out, parameter.ElementType!);
                    parameterDocs[parameter.Name] = $"The number of elements written to <paramref name=\"{parameter.Array.Name}\"/>.";
                    break;

                case OverloadKind.Span:
                    csParameter.ParameterType = CreateSpan(parameter.IsConst, isUtf16 ? CSharpPrimitiveType.Char() : parameter.ElementType!);
                    if (parameter.Name != parameter.Source.Name)
                    {
                        parameterDocs[parameter.Name] = parameter.IsConst
                            ? "The values to query."
                            : $"The span that receives one value for each element of <paramref name=\"{parameters.First(x => x.Kind == OverloadKind.Span).Name}\"/>.";
                    }
                    break;

                case OverloadKind.Text or OverloadKind.ZeroTerminatedText:
                    csParameter.ParameterType = CreateSpan(true, convertsText ? CSharpPrimitiveType.Char() : CSharpPrimitiveType.Byte());
                    break;

                case OverloadKind.Out:
                    csParameter.ParameterType = new CSharpRefType(CSharpRefKind.Out, parameter.ElementType!);
                    break;

                case OverloadKind.Ref:
                    csParameter.ParameterType = new CSharpRefType(CSharpRefKind.Ref, parameter.ElementType!);
                    break;

                case OverloadKind.In:
                    csParameter.ParameterType = new CSharpRefType(CSharpRefKind.In, parameter.ElementType!);
                    break;
            }

            csOverload.Parameters.Add(csParameter);
        }

        // hb_buffer_add_*: the whole text by default
        var addsItem = csOverload.Parameters.Count > 2 && csOverload.Parameters[^2].Name == "item_offset" && csOverload.Parameters[^1].Name == "item_length";
        if (addsItem)
        {
            csOverload.Parameters[^2].DefaultValue = "0";
            csOverload.Parameters[^1].DefaultValue = "-1";
        }

        if (returnsArray)
        {
            var isConst = ((CppType)csFunction.ReturnType!.CppElement!).TryGetElementTypeFromPointer(out var isConstElement, out _) && isConstElement;
            csOverload.ReturnType = CreateSpan(isConst, ((CSharpPointerType)csFunction.ReturnType!).ElementType);

            // Document the lifetime and empty value of a borrowed span, not the native pointer.
            function = function with
            {
                Doc = function.Doc!
                    .Replace("Returned pointer", "Returned span")
                    .Replace("return pointer to data", "return a span over the data")
                    .Replace("`NULL` is returned", "an empty span is returned")
                    .Replace("return %NULL", "return an empty span"),
                ReturnDoc = function.Name switch
                {
                    "hb_blob_get_data" => "The data of @blob, valid until the blob is destroyed or its data is replaced by hb_blob_get_data_writable().",
                    "hb_blob_get_data_writable" => "Writable data of @blob, or an empty span on failure. Do not write after the blob becomes immutable or use the span after destroying the blob.",
                    _ => function.ReturnDoc
                }
            };
        }
        else if (function.Name == "hb_ot_var_normalize_coords")
        {
            function = function with { Doc = function.Doc!.Replace("@coords_length", "`design_coords.Length`") };
        }
        else if (convertsText && function.Name is "hb_buffer_deserialize_glyphs2" or "hb_buffer_deserialize_unicode2")
        {
            parameterDocs["buf_consumed"] = "The number of UTF-16 code units read from <paramref name=\"buf\"/> on success or failure.";
            function = function with { Doc = function.Doc!.Replace("as a byte", "as a UTF-16") };
        }

        csOverload.Comment = CreateFunctionComment(function, csOverload, parameterDocs);

        if (InlineFunctions.TryGetValue(function.Name, out var inlineBody))
        {
            csOverload.BodyInline = (writer, _) => writer.Write(inlineBody.Replace("->", "."));
        }
        else
        {
            csOverload.Body = (writer, _) => WriteOverloadBody(writer, csFunction, csOverload, parameters, returnsArray, convertsText, addsItem, isUtf16);
        }

        InsertOverload(csPrevious, csOverload);
        return csOverload;
    }

    private static CSharpGenericTypeReference CreateSpan(bool isReadOnly, CSharpType elementType) => new(isReadOnly ? "ReadOnlySpan" : "Span", [elementType]);

    private static void InsertOverload(CSharpMethod csPrevious, CSharpMethod csOverload)
    {
        var members = ((ICSharpContainer)csPrevious.Parent!).Members;
        members.Insert(members.IndexOf(csPrevious) + 1, csOverload);
    }

    private static void WriteOverloadBody(CodeWriter writer, CSharpMethod csFunction, CSharpMethod csOverload, List<OverloadParameter> parameters, bool returnsArray, bool convertsText, bool addsItem, bool isUtf16)
    {
        if (addsItem)
        {
            writer.WriteLine($"CheckItem({parameters.First(x => x.Kind is OverloadKind.Span or OverloadKind.Text).Name}.Length, item_offset, item_length);");
        }

        // Arrays with the same length: the first one gives it
        foreach (var array in parameters.Where(x => x.Length != null && x.Length.Array != x))
        {
            writer.WriteLine($"CheckLength({array.Name}.Length, {array.Length!.Array!.Name}.Length, nameof({array.Name}));");
        }

        bool NeedsMarshaller(OverloadParameter x) => x.Kind == OverloadKind.ZeroTerminatedText || (x.Kind == OverloadKind.Text && convertsText);

        var marshalled = parameters.Where(NeedsMarshaller).ToList();
        foreach (var parameter in marshalled)
        {
            writer.WriteLine($"scoped Utf8CustomMarshaller.ManagedToUnmanagedIn {parameter.LocalName}marshaller = new();");
        }

        if (marshalled.Count > 0)
        {
            writer.WriteLine("try");
            writer.OpenBraceBlock();
            foreach (var parameter in marshalled)
            {
                // A pointer is required, even for an empty text, if the parameter is not optional
                var method = convertsText ? "FromManaged" : "FromUtf8";
                var text = parameter is { Kind: OverloadKind.ZeroTerminatedText, IsNullable: false } ? $"{parameter.Name}.IsEmpty ? {(convertsText ? "\"\"" : "\"\"u8")} : {parameter.Name}" : parameter.Name;
                writer.WriteLine($"{parameter.LocalName}marshaller.{method}({text}, stackalloc byte[Utf8CustomMarshaller.ManagedToUnmanagedIn.BufferSize]);");
            }
        }

        var pinned = parameters.Where(x => x.Kind is OverloadKind.Span or OverloadKind.In || (x.Kind == OverloadKind.Text && !convertsText)).ToList();
        foreach (var parameter in pinned)
        {
            writer.WriteLine($"fixed ({(isUtf16 && parameter.Kind == OverloadKind.Span ? "char" : GetTypeName(parameter.ElementType!))}* {parameter.LocalName} = {(parameter.Kind == OverloadKind.In ? "&" : "")}{parameter.Name})");
        }

        if (pinned.Count > 0)
        {
            writer.OpenBraceBlock();
        }

        foreach (var parameter in parameters)
        {
            var initialValue = parameter.Kind switch
            {
                OverloadKind.Out => "default",
                OverloadKind.Ref => parameter.Name,
                OverloadKind.WrittenLength => parameter.Array != null ? $"({GetTypeName(parameter.ElementType!)}){parameter.Array.Name}.Length" : "0",
                _ => null
            };
            if (initialValue != null)
            {
                writer.WriteLine($"{GetTypeName(parameter.ElementType!)} {parameter.LocalName} = {initialValue};");
            }
        }

        var arguments = parameters.Select(x => x.Kind switch
        {
            OverloadKind.Span => isUtf16 ? $"(ushort*){x.LocalName}" : x.LocalName,
            OverloadKind.Text or OverloadKind.ZeroTerminatedText => NeedsMarshaller(x) ? $"{x.LocalName}marshaller.ToUnmanaged()" : x.LocalName,
            OverloadKind.Length => $"{GetLengthCast(x)}{(NeedsMarshaller(x.Array!) ? $"{x.Array!.LocalName}marshaller" : x.Array!.Name)}.Length",
            OverloadKind.Stride => $"(uint)sizeof({GetTypeName(x.Array!.ElementType!)})",
            OverloadKind.Out or OverloadKind.Ref or OverloadKind.WrittenLength => $"&{x.LocalName}",
            OverloadKind.In => x.LocalName,
            _ => x.Name
        });
        var call = $"{csFunction.Name}({string.Join(", ", arguments)})";

        var returnsVoid = csFunction.ReturnType is CSharpPrimitiveType { Kind: CSharpPrimitiveKind.Void };
        var outputs = parameters.Where(x => x.Kind is OverloadKind.Out or OverloadKind.Ref || (x.Kind == OverloadKind.WrittenLength && x.Array != null)).ToList();

        if (outputs.Count == 0 && !returnsArray)
        {
            writer.WriteLine($"{(returnsVoid ? "" : "return ")}{call};");
        }
        else
        {
            writer.WriteLine($"{(returnsVoid ? "" : "var result__ = ")}{call};");
            foreach (var parameter in outputs)
            {
                // The number of bytes read from a text: the caller knows its characters
                var value = convertsText && parameter.Name == "buf_consumed" && marshalled.Count == 1
                    ? $"GetCharCount({marshalled[0].LocalName}marshaller.ToUnmanaged(), {parameter.LocalName})"
                    : parameter.LocalName;
                writer.WriteLine($"{parameter.Name} = {value};");
            }

            if (returnsArray)
            {
                // The length can be set without an array: hb_buffer_get_glyph_positions does it inside of a message callback
                writer.WriteLine($"return result__ == null ? default : new(result__, (int){parameters.First(x => x.Kind == OverloadKind.WrittenLength).LocalName});");
            }
            else if (!returnsVoid)
            {
                writer.WriteLine("return result__;");
            }
        }

        if (pinned.Count > 0)
        {
            writer.CloseBraceBlock();
        }

        if (marshalled.Count > 0)
        {
            writer.CloseBraceBlock();
            writer.WriteLine("finally");
            writer.OpenBraceBlock();
            foreach (var parameter in marshalled)
            {
                writer.WriteLine($"{parameter.LocalName}marshaller.Free();");
            }
            writer.CloseBraceBlock();
        }

        string GetLengthCast(OverloadParameter length) => GetTypeName(length.Source.ParameterType!) is "int" ? "" : $"({GetTypeName(length.Source.ParameterType!)})";
    }
}

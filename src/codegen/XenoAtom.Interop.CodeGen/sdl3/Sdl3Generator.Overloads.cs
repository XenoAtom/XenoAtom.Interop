// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CppAst;
using CppAst.CodeGen.Common;
using CppAst.CodeGen.CSharp;

namespace XenoAtom.Interop.CodeGen.sdl3;

/// <summary>
/// Creates the overloads that replace the pointers of a function: a single value by an <c>out</c>, <c>ref</c> or <c>in</c> parameter, an array and
/// its count by a span, and an array that SDL allocates for the caller by an array of .NET.
/// </summary>
partial class Sdl3Generator
{
    private enum PointerKind
    {
        /// <summary>It stays a pointer.</summary>
        None,
        In,
        Ref,
        Out,
        /// <summary>An array, with its count in another parameter.</summary>
        Array,
    }

    /// <summary>
    /// The parameters that the documentation doesn't describe, or describes with other words.
    /// </summary>
    private static readonly (Regex Parameter, PointerKind Kind)[] PointerParameters =
    [
        (new("^SDL_GetMasksForPixelFormat::bpp$"), PointerKind.Out),
        (new("^SDL_GetScancodeFromKey::modstate$"), PointerKind.Out),
        (new("^SDL_GetTextInputArea::cursor$"), PointerKind.Out),
        (new("^SDL_GetWindowICCProfile::size$"), PointerKind.Out),
        (new("^SDL_LockTextureToSurface::surface$"), PointerKind.Out),
        (new("^SDL_PushEvent::event$"), PointerKind.Ref),

        // SDL keeps the pointer after the call
        (new("^SDL_ReportAssertion::data$"), PointerKind.None),
        (new("^SDL_Show(Open|Save)FileDialog::filters$"), PointerKind.None),
        // SDL returns a pointer to these details, to pass it on
        (new("^SDL_(Map|Get)RGBA?::format$"), PointerKind.None),
        // Arrays with a number of bytes between two elements, with the count of another array, and of texts
        (new("^SDL_RenderGeometryRaw::color$"), PointerKind.None),
        (new("^SDL_MixAudio::dst$"), PointerKind.None),
        (new("^SDL_SetClipboardData::mime_types$"), PointerKind.None),
    ];

    /// <summary>
    /// The words for a value that SDL writes, and never reads.
    /// </summary>
    private static readonly Regex OutDocumentation = new(@"\b(filled|stores?|storing|stored here|written here|supplied here|set to|receives?|initialized by this function|should be copied|to hold the returned|to obtain|resulting|output)\b");

    /// <summary>
    /// The words for a value that SDL reads and writes.
    /// </summary>
    private static readonly Regex RefDocumentation = new(@"\b(modified|modify|adjusted|variable|a pointer to a pointer|current random number state|initialization state|thread local storage ID|coordinate of the line)\b");

    /// <summary>
    /// The names of the count after an array.
    /// </summary>
    private static readonly Regex CountName = new("^(count|length|num_?[a-z_]+|[a-z_]+_(count|size))$");

    /// <summary>
    /// Creates the overloads of a function without pointers.
    /// </summary>
    /// <param name="csFunction">The function with the pointers.</param>
    /// <param name="csOverloads">The function itself, or its overloads for the texts.</param>
    /// <param name="objects">The structures that SDL creates: they are only used with their pointer.</param>
    private static void CreatePointerOverloads(CSharpMethod csFunction, List<CSharpMethod> csOverloads, HashSet<string> objects)
    {
        var cppFunction = (CppFunction)csFunction.CppElement!;
        var kinds = new PointerKind[csFunction.Parameters.Count];
        var counts = new Dictionary<int, int>();
        var nullables = new HashSet<int>();
        for (var i = 0; i < kinds.Length; i++)
        {
            var documentation = GetDocumentation(csFunction, csFunction.Parameters[i].Name);
            var countIndex = GetCountIndex(csFunction, i);
            kinds[i] = GetPointerKind(cppFunction, csFunction, i, documentation, countIndex, objects);
            if (kinds[i] == PointerKind.Array)
            {
                counts.Add(i, countIndex);
            }
            else if (kinds[i] == PointerKind.In && documentation.Contains("NULL", StringComparison.Ordinal))
            {
                nullables.Add(i);
            }
        }

        var csReturnedElement = GetReturnedElement(cppFunction, csFunction, out var conversion);
        var returnedCountIndex = csReturnedElement == null ? -1 : Array.FindIndex(kinds, x => x == PointerKind.Out);
        var values = Enumerable.Range(0, kinds.Length).Where(i => kinds[i] is PointerKind.In or PointerKind.Ref or PointerKind.Out).ToList();
        var members = ((ICSharpContainer)csFunction.Parent!).Members;

        foreach (var csSource in csOverloads)
        {
            var index = members.IndexOf(csSource) + 1;
            var csTargets = new List<CSharpMethod>();

            // A null pointer often has a meaning for a structure that SDL reads: it must not require pointers for the other parameters
            if (nullables.Count > 0 && nullables.Count < values.Count + counts.Count)
            {
                AddValueOverload(values.Except(nullables).ToList());
            }
            AddValueOverload(values);

            if (counts.Count > 0)
            {
                foreach (var csTarget in csTargets)
                {
                    members.Insert(index++, CreateSpanOverload(csTarget, counts));
                }
            }

            if (returnedCountIndex >= 0)
            {
                members.Insert(index++, CreateArrayOverload(csTargets[^1], returnedCountIndex, csReturnedElement!, conversion!));
            }

            void AddValueOverload(List<int> indices)
            {
                if (indices.Count == 0)
                {
                    csTargets.Add(csSource);
                    return;
                }

                var csOverload = csSource.Clone();
                csOverload.IsManaged = true;
                foreach (var i in indices)
                {
                    csOverload.Parameters[i].ParameterType = CreateRefType(kinds[i], GetElementType(csSource.Parameters[i])!);
                }
                csTargets.Add(csOverload);
                members.Insert(index++, csOverload);
            }
        }
    }

    private static PointerKind GetPointerKind(CppFunction cppFunction, CSharpMethod csFunction, int index, string documentation, int countIndex, HashSet<string> objects)
    {
        var name = $"{cppFunction.Name}::{cppFunction.Parameters[index].Name}";
        var known = PointerParameters.FirstOrDefault(x => x.Parameter.IsMatch(name));
        if (known.Parameter != null)
        {
            return known.Kind;
        }

        // The types of Windows and of the variable arguments are not in the headers: they have no element
        var csElementType = GetElementType(csFunction.Parameters[index]);
        if (csElementType is null or CSharpPrimitiveType { Kind: CSharpPrimitiveKind.Void }
            || IsText(cppFunction.Parameters[index].Type, out _)
            || !cppFunction.Parameters[index].Type.TryGetElementTypeFromPointer(out var isConst, out var cppElementType))
        {
            return PointerKind.None;
        }

        var isStruct = cppElementType.GetCanonicalType() is CppClass;
        if (isStruct && objects.Contains(csElementType.CppElement is CppClass cppClass ? cppClass.Name : string.Empty))
        {
            return PointerKind.None;
        }

        if (countIndex >= 0 && csElementType is not CSharpPointerType)
        {
            return PointerKind.Array;
        }

        if (isConst)
        {
            return isStruct ? PointerKind.In : PointerKind.None;
        }

        return OutDocumentation.IsMatch(documentation) ? PointerKind.Out
            : RefDocumentation.IsMatch(documentation) ? PointerKind.Ref
            : throw new InvalidOperationException($"The documentation doesn't say if SDL reads or writes {name}: add it to {nameof(PointerParameters)}. It is: {documentation}");
    }

    /// <summary>
    /// Gets the structures that SDL creates and returns, such as a surface.
    /// </summary>
    private static HashSet<string> GetObjects(IEnumerable<CSharpMethod> csFunctions)
        => csFunctions.Select(x => ((CppFunction)x.CppElement!).ReturnType)
            .Select(x => x.TryGetElementTypeFromPointer(out var isConst, out var cppElementType) && !isConst ? cppElementType.GetCanonicalType() as CppClass : null)
            .OfType<CppClass>().Select(x => x.Name).ToHashSet();

    private static CSharpType? GetElementType(CSharpParameter csParameter) => (csParameter.ParameterType as CSharpPointerType)?.ElementType;

    /// <summary>
    /// Gets the parameter with the count of an array: the next one, or the one with the name of the array.
    /// </summary>
    private static int GetCountIndex(CSharpMethod csFunction, int index)
    {
        for (var i = index + 1; i < csFunction.Parameters.Count; i++)
        {
            var csParameter = csFunction.Parameters[i];
            if (csParameter.ParameterType is CSharpPrimitiveType { Kind: CSharpPrimitiveKind.Int or CSharpPrimitiveKind.UInt or CSharpPrimitiveKind.UIntPtr }
                && ((i == index + 1 && CountName.IsMatch(csParameter.Name)) || csParameter.Name == $"n{csFunction.Parameters[index].Name}"))
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>
    /// Gets the type of the elements if a function returns an array that the caller must free, and the method that converts it.
    /// </summary>
    private static CSharpType? GetReturnedElement(CppFunction cppFunction, CSharpMethod csFunction, out string? conversion)
    {
        conversion = null;
        if (csFunction.ReturnType is not CSharpPointerType { ElementType: var csElementType }
            || IsText(cppFunction.ReturnType, out _)
            || cppFunction.Comment?.ToString() is not { } comment
            || !comment.Contains("SDL_free()", StringComparison.Ordinal))
        {
            return null;
        }

        conversion = "ToArrayAndFree";
        if (csElementType is CSharpPrimitiveType { Kind: CSharpPrimitiveKind.Void })
        {
            return CSharpPrimitiveType.Byte();
        }

        if (csElementType is not CSharpPointerType { ElementType: var csValueType })
        {
            return csElementType;
        }

        cppFunction.ReturnType.TryGetElementTypeFromPointer(out _, out var cppElementType);
        if (IsText(cppElementType!, out _))
        {
            conversion = "ToStringsAndFree";
            return new CSharpFreeType("string");
        }

        // An array of pointers to objects of SDL: they stay valid
        if (!Regex.IsMatch(comment, @"\bsingle\s+allocation\b"))
        {
            return csElementType;
        }

        // The structures are in the memory of the array, and also the texts of a structure: a copy can't have them
        cppElementType!.TryGetElementTypeFromPointer(out _, out var cppValueType);
        if (cppValueType!.GetCanonicalType() is CppClass cppClass && cppClass.Fields.Any(x => IsText(x.Type, out _)))
        {
            return null;
        }
        conversion = "ToValuesAndFree";
        return csValueType;
    }

    private static CSharpType CreateRefType(PointerKind kind, CSharpType csElementType)
    {
        var csRefType = new CSharpRefType(kind switch
        {
            PointerKind.In => CSharpRefKind.In,
            PointerKind.Ref => CSharpRefKind.Ref,
            _ => CSharpRefKind.Out
        }, csElementType);

        return csElementType is CSharpPrimitiveType { Kind: CSharpPrimitiveKind.Bool }
            ? new CSharpTypeWithAttributes(csRefType) { Attributes = { new CSharpMarshalAsAttribute(System.Runtime.InteropServices.UnmanagedType.U1) } }
            : csRefType;
    }

    /// <summary>
    /// Creates a method that calls another overload.
    /// </summary>
    private static CSharpMethod CreateWrapper(CSharpMethod csTarget)
    {
        var csWrapper = csTarget.Clone();
        csWrapper.IsManaged = true;
        csWrapper.Attributes.Clear();
        csWrapper.Modifiers = CSharpModifiers.Static;
        csWrapper.Comment = csTarget.Comment?.Clone();
        csWrapper.ReturnType = WithoutAttributes(csTarget.ReturnType!);
        foreach (var csParameter in csWrapper.Parameters)
        {
            csParameter.ParameterType = WithoutAttributes(csParameter.ParameterType!);
        }
        return csWrapper;

        static CSharpType WithoutAttributes(CSharpType csType) => csType is CSharpTypeWithAttributes csTypeWithAttributes ? csTypeWithAttributes.ElementType : csType;
    }

    private static CSharpMethod CreateSpanOverload(CSharpMethod csTarget, Dictionary<int, int> counts)
    {
        var cppFunction = (CppFunction)csTarget.CppElement!;
        var csOverload = CreateWrapper(csTarget);
        foreach (var i in counts.Keys)
        {
            cppFunction.Parameters[i].Type.TryGetElementTypeFromPointer(out var isConst, out _);
            csOverload.Parameters[i].ParameterType = new CSharpGenericTypeReference(isConst ? "ReadOnlySpan" : "Span", GetElementType(csTarget.Parameters[i])!);
        }
        RemoveParameters(csOverload, counts.Values);

        csOverload.Body = (writer, _) =>
        {
            foreach (var i in counts.Keys)
            {
                writer.Write("fixed (");
                csTarget.Parameters[i].ParameterType!.DumpReferenceTo(writer);
                writer.WriteLine($" {csTarget.Parameters[i].Name}_ = {csTarget.Parameters[i].Name})");
            }
            writer.OpenBraceBlock();
            var isVoid = csTarget.ReturnType is CSharpPrimitiveType { Kind: CSharpPrimitiveKind.Void };
            WriteCall(writer, isVoid ? string.Empty : "return ", csTarget, i =>
            {
                if (counts.ContainsKey(i))
                {
                    return $"{csTarget.Parameters[i].Name}_";
                }

                var array = counts.Where(x => x.Value == i).Select(x => csTarget.Parameters[x.Key].Name).FirstOrDefault();
                return array == null ? null : ((CSharpPrimitiveType)csTarget.Parameters[i].ParameterType!).Kind switch
                {
                    CSharpPrimitiveKind.UInt => $"(uint){array}.Length",
                    CSharpPrimitiveKind.UIntPtr => $"(nuint){array}.Length",
                    _ => $"{array}.Length"
                };
            });
            writer.CloseBraceBlock();
        };
        return csOverload;
    }

    private static CSharpMethod CreateArrayOverload(CSharpMethod csTarget, int countIndex, CSharpType csElementType, string conversion)
    {
        var csOverload = CreateWrapper(csTarget);
        csOverload.ReturnType = new CSharpNullableArrayType(csElementType);
        RemoveParameters(csOverload, [countIndex]);
        foreach (var csText in GetTexts(csOverload.Comment!))
        {
            // The sentence about SDL_free, and the end of the array of C
            csText.Text = Regex.Replace(csText.Text, @"\s*[^.;]*\bSDL_free\(\)[^.]*\.", string.Empty);
            csText.Text = Regex.Replace(csText.Text, @"\ba\s+(0|NULL)[\s-]terminated\s+array\b", "an array");
        }

        csOverload.Body = (writer, _) =>
        {
            WriteCall(writer, "var items = ", csTarget, i => i == countIndex ? "out var items_count" : null);
            writer.WriteLine($"return {conversion}({(csElementType is CSharpPrimitiveType { Kind: CSharpPrimitiveKind.Byte } ? "(byte*)" : string.Empty)}items, (int)items_count);");
        };
        return csOverload;
    }

    /// <summary>
    /// Writes a call with the parameters of the caller, or with other arguments.
    /// </summary>
    private static void WriteCall(CodeWriter writer, string prefix, CSharpMethod csTarget, Func<int, string?> getArgument)
    {
        writer.Write($"{prefix}{csTarget.Name}(");
        for (var i = 0; i < csTarget.Parameters.Count; i++)
        {
            if (i > 0)
            {
                writer.Write(", ");
            }

            if (getArgument(i) is { } argument)
            {
                writer.Write(argument);
                continue;
            }

            var csType = csTarget.Parameters[i].ParameterType;
            csType = csType is CSharpTypeWithAttributes csTypeWithAttributes ? csTypeWithAttributes.ElementType : csType;
            writer.Write((csType as CSharpRefType)?.Kind switch
            {
                CSharpRefKind.In => "in ",
                CSharpRefKind.Ref => "ref ",
                CSharpRefKind.Out => "out ",
                _ => string.Empty
            });
            writer.Write(csTarget.Parameters[i].Name);
        }
        writer.WriteLine(");");
    }

    private static void RemoveParameters(CSharpMethod csMethod, IEnumerable<int> indices)
    {
        foreach (var i in indices.Distinct().OrderDescending())
        {
            var name = csMethod.Parameters[i].Name;
            csMethod.Parameters.RemoveAt(i);
            csMethod.Comment?.Children.RemoveAll(x => x is CSharpParamComment csParam && csParam.Name == name.TrimStart('@'));
        }
    }

    private static string GetDocumentation(CSharpMethod csFunction, string parameterName)
    {
        var csParam = csFunction.Comment?.Children.OfType<CSharpParamComment>().FirstOrDefault(x => x.Name == parameterName.TrimStart('@'));
        return csParam == null ? string.Empty : Regex.Replace(string.Concat(GetTexts(csParam).Select(x => x.Text)), @"\s+", " ");
    }

    private static IEnumerable<CSharpTextComment> GetTexts(CSharpComment csComment)
        => csComment.Children.SelectMany(GetTexts).Concat(csComment is CSharpTextComment csText ? [csText] : []);

    private class CSharpNullableArrayType(CSharpType elementType) : CSharpTypeWithElement(elementType)
    {
        public override void DumpTo(CodeWriter writer)
        {
            ElementType.DumpReferenceTo(writer);
            writer.Write("[]?");
        }
    }
}

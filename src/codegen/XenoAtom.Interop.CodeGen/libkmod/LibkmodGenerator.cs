// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using ClangSharp;
using CppAst;
using CppAst.CodeGen.CSharp;

namespace XenoAtom.Interop.CodeGen.libkmod
{
    /// <summary>
    /// Generator for Mesa libkmod API.
    /// </summary>
    internal partial class LibkmodGenerator(LibDescriptor descriptor) : GeneratorBase(descriptor)
    {
        protected override async Task<CSharpCompilation?> Generate()
        {
            //var sysIncludes = Apk.GetSysIncludeDirectory("main");
            //var mainInclude = Apk.GetIncludeDirectory("main");

            var sysFolders = Apk.GetPackageIncludeDirectoryAndDependencies(Descriptor.ApkDeps[0], out var libkmodIncludeFolder);

            var sysDirectory = Apk.GetPackageIncludeDirectory("musl-dev");
            sysFolders.Insert(0, sysDirectory);
            //var linuxHeaders = Apk.GetPackageIncludeDirectory("linux-headers");
            //sysFolders.Insert(1, linuxHeaders);

            var csOptions = new CSharpConverterOptions()
            {
                DefaultClassLib = "libkmod",
                DefaultNamespace = "XenoAtom.Interop",
                DefaultOutputFilePath = "/libkmod_library.generated.cs",
                DefaultDllImportNameAndArguments = "LibraryName",
                TargetVendor = "linux",
                TargetSystem = "gnu",
                DefaultCallingConvention = CallingConvention.Cdecl,
                Defines =
                {
                    // Defines for musl to override _Addr, _Int64, _Reg in bits/alltypes.h
                    // See ApkIncludeHelper.ExtractFiles
                    "XENO_ATOM_INTEROP",
                },
                AdditionalArguments =
                {
                    //"-nostdinc",
                    //"-std=c99"
                },
                SystemIncludeFolders =
                {
                },
                IncludeFolders =
                {
                    libkmodIncludeFolder,
                },

                PreHeaderText = @"",

                DispatchOutputPerInclude = true,
                DisableRuntimeMarshalling = true,
                AllowMarshalForString = false,
                EnableAutoByRef = false,
                MapCLongToIntPtr = true,

                MappingRules =
                {
                    e => e.Map<CppFunction>("kmod_validate_resources").Type("kmod_resources"),
                    e => e.Map<CppParameter>("kmod_module_remove_module::flags").Type("kmod_remove"),
                    e => e.Map<CppParameter>("kmod_module_insert_module::flags").Type("kmod_insert"),
                    e => e.Map<CppParameter>("kmod_module_probe_insert_module::flags").Type("kmod_probe"),
                    e => e.Map<CppEnum>("kmod_symbol_bind").Discard(), // Not used in public API but only internally
                    e => e.Map<CppEnumItem>("_KMOD_MODULE_PAD").Discard(),
                    e => e.Map<CppParameter>("kmod_set_log_fn::log_fn").Type("intptr_t"),
                    //e => e.Map<CppFunction>("kmod_set_log_fn").Discard(),
                    e => e.Map<CppFunction>("vsyslog").Discard(), // discard as it has a va_list
                    e => e.Map<CppTypedef>("va_list").Discard(), // discard va_list
                    e => e.Map<CppClass>("__va_list_tag").Discard(), // discard __va_list_tag
                }
            };

            foreach (var folder in sysFolders)
            {
                csOptions.SystemIncludeFolders.Add(folder);
            }
            var files = new List<string>()
            {
                Path.Combine(libkmodIncludeFolder, "libkmod.h"),
            };

            var csCompilation = CSharpConverter.Convert(files, csOptions);

            {
                foreach (var message in csCompilation.Diagnostics.Messages)
                {
                    Console.Error.WriteLine(message);
                }

                if (csCompilation.HasErrors)
                {
                    Console.Error.WriteLine("Unexpected parsing errors");
                    Environment.Exit(1);
                }
            }

            // Fix enums to flags
            foreach (var csEnum in csCompilation.AllEnums)
            {
                switch (csEnum.Name)
                {
                    case "kmod_remove":
                    case "kmod_insert":
                    case "kmod_probe":
                    case "kmod_filter":
                        csEnum.IsFlags = true;
                        break;
                    case "kmod_module_initstate":
                        csEnum.IsFlags = false;
                        break;
                }
            }
            
            foreach (var csMethod in csCompilation.AllFunctions)
            {
                ProcessBoolArgumentsFunction(csMethod);
                ProcessFunctionPointerBoolArguments(csMethod);
                ProcessConstStringArguments(csMethod);
            }

            // Wrap struct** output parameters so out variables are always zero-initialized before
            // entering native libkmod (which asserts *list == NULL or leaves *mod untouched on not-found,
            // whereas LibraryImport emits Unsafe.SkipInit on out parameters).
            // Note: ProcessConstStringArguments inserts cloned ReadOnlySpan<char> overloads into
            // parent.Members (not csCompilation.AllFunctions), so collect all methods from the AST.
            var allMethods = new List<CSharpMethod>();
            CollectAllCSharpMethods(csCompilation, allMethods);
            foreach (var csMethod in allMethods)
            {
                ProcessOutputParameter(csMethod);
            }

            return csCompilation;
        }

        private static void CollectAllCSharpMethods(ICSharpContainer container, List<CSharpMethod> methods)
        {
            foreach (var member in container.Members)
            {
                if (member is CSharpMethod method)
                {
                    methods.Add(method);
                }
                else if (member is ICSharpContainer childContainer)
                {
                    CollectAllCSharpMethods(childContainer, methods);
                }
            }
        }

        private static void ProcessFunctionPointerBoolArguments(CSharpMethod csFunction)
        {
            foreach (var csParameter in csFunction.Parameters)
            {
                if (csParameter.ParameterType is CSharpFunctionPointer fnPtr)
                {
                    if (fnPtr.ReturnType is CSharpPrimitiveType { Kind: CSharpPrimitiveKind.Bool })
                    {
                        fnPtr.ReturnType = CSharpPrimitiveType.Byte();
                    }

                    foreach (var fnParam in fnPtr.Parameters)
                    {
                        if (fnParam.ParameterType is CSharpPrimitiveType { Kind: CSharpPrimitiveKind.Bool })
                        {
                            fnParam.ParameterType = CSharpPrimitiveType.Byte();
                        }
                    }
                }
            }
        }

        private static void ProcessOutputParameter(CSharpMethod csFunction)
        {
            if (csFunction.Name == "kmod_new") return;

            List<int>? outputParamIndices = null;
            for (int i = 0; i < csFunction.Parameters.Count; i++)
            {
                if (csFunction.Parameters[i].ParameterType is CSharpPointerType { ElementType: CSharpStruct })
                {
                    outputParamIndices ??= new List<int>();
                    outputParamIndices.Add(i);
                }
            }

            if (outputParamIndices == null)
            {
                return;
            }

            var nativeMethod = csFunction.Clone();
            nativeMethod.Visibility = CSharpVisibility.Private;
            nativeMethod.Name = $"{csFunction.Name}_native";
            nativeMethod.Comment = null;
            nativeMethod.IsManaged = true;

            foreach (int idx in outputParamIndices)
            {
                var ptrType = (CSharpPointerType)nativeMethod.Parameters[idx].ParameterType!;
                nativeMethod.Parameters[idx].ParameterType = new CSharpRefType(CSharpRefKind.Ref, ptrType.ElementType!);
            }

            csFunction.Attributes.Clear();
            csFunction.Modifiers &= ~CSharpModifiers.Partial;
            for (int i = 0; i < csFunction.Parameters.Count; i++)
            {
                var param = csFunction.Parameters[i];
                param.Attributes.Clear();
                if (param.ParameterType is CSharpTypeWithAttributes typeWithAttrs)
                {
                    param.ParameterType = typeWithAttrs.ElementType;
                }
            }

            foreach (int idx in outputParamIndices)
            {
                var ptrType = (CSharpPointerType)csFunction.Parameters[idx].ParameterType!;
                csFunction.Parameters[idx].ParameterType = new CSharpRefType(CSharpRefKind.Out, ptrType.ElementType!);
            }

            if (csFunction.Name == "kmod_module_new_from_name_lookup" && csFunction.Comment != null)
            {
                PatchCommentText(
                    csFunction.Comment,
                    "module is not found, it still returns 0, but @mod is left untouched.",
                    "module is not found, it still returns 0; the native function leaves @mod untouched, and this managed wrapper initializes @mod to default (Handle == 0).");
            }

            var nativeName = nativeMethod.Name;
            csFunction.Body = (writer, _) =>
            {
                foreach (int idx in outputParamIndices)
                {
                    writer.WriteLine($"{csFunction.Parameters[idx].Name} = default;");
                }

                if (csFunction.ReturnType is not CSharpPrimitiveType { Kind: CSharpPrimitiveKind.Void })
                {
                    writer.Write("return ");
                }

                writer.Write($"{nativeName}(");
                for (int i = 0; i < csFunction.Parameters.Count; i++)
                {
                    if (i > 0)
                    {
                        writer.Write(", ");
                    }

                    if (outputParamIndices.Contains(i))
                    {
                        writer.Write("ref ");
                    }

                    writer.Write(csFunction.Parameters[i].Name);
                }
                writer.WriteLine(");");
            };

            var parent = (ICSharpContainer)csFunction.Parent!;
            var indexOf = parent.Members.IndexOf(csFunction);
            parent.Members.Insert(indexOf + 1, nativeMethod);
        }

        private static void PatchCommentText(CSharpComment comment, string oldText, string newText)
        {
            if (comment is CSharpTextComment textComment && textComment.Text != null)
            {
                textComment.Text = textComment.Text.Replace(oldText, newText);
            }

            foreach (var child in comment.Children)
            {
                PatchCommentText(child, oldText, newText);
            }
        }
    }
}
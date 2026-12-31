// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CppAst;
using CppAst.CodeGen.CSharp;

namespace XenoAtom.Interop.CodeGen.sdl3;

/// <summary>
/// Generator for SDL 3.
/// </summary>
/// <remarks>
/// The headers and the native binaries come from the official release of SDL, see <see cref="NativeRelease"/>: Alpine Linux has another version.
/// An unused function must cost nothing in a NativeAOT program: the binding has no static constructor, and no table of functions.
/// </remarks>
internal partial class Sdl3Generator(LibDescriptor descriptor) : GeneratorBase(descriptor)
{
    /// <summary>
    /// The integer types of SDL that have their values in macros, with these macros: they are enums in C#.
    /// </summary>
    private static readonly (string Type, string Macros, string IntegerType, bool IsFlags)[] MacroEnums =
    [
        ("SDL_BlendMode", "SDL_BLENDMODE_.*", "unsigned int", true),
        ("SDL_GlobFlags", "SDL_GLOB_.*", "unsigned int", true),
        ("SDL_GPUBufferUsageFlags", "SDL_GPU_BUFFERUSAGE_.*", "unsigned int", true),
        ("SDL_GPUColorComponentFlags", "SDL_GPU_COLORCOMPONENT_.*", "unsigned char", true),
        ("SDL_GPUShaderFormat", "SDL_GPU_SHADERFORMAT_.*", "unsigned int", true),
        ("SDL_GPUTextureUsageFlags", "SDL_GPU_TEXTUREUSAGE_.*", "unsigned int", true),
        ("SDL_HapticDirectionType", "SDL_HAPTIC_(POLAR|CARTESIAN|SPHERICAL|STEERING_AXIS)", "unsigned char", false),
        ("SDL_InitFlags", "SDL_INIT_.*", "unsigned int", true),
        ("SDL_Keycode", "SDLK_.*", "unsigned int", false),
        ("SDL_Keymod", "SDL_KMOD_.*", "unsigned short", true),
        ("SDL_MessageBoxButtonFlags", "SDL_MESSAGEBOX_BUTTON_.*", "unsigned int", true),
        ("SDL_MessageBoxFlags", "SDL_MESSAGEBOX_(ERROR|WARNING|INFORMATION|BUTTONS_.*)", "unsigned int", true),
        ("SDL_MouseButtonFlags", "SDL_BUTTON_.*MASK", "unsigned int", true),
        ("SDL_PenInputFlags", "SDL_PEN_INPUT_.*", "unsigned int", true),
        ("SDL_SurfaceFlags", "SDL_SURFACE_.*", "unsigned int", true),
        ("SDL_TrayEntryFlags", "SDL_TRAYENTRY_.*", "unsigned int", true),
        ("SDL_WindowFlags", "SDL_WINDOW_(?!SURFACE_).*", "unsigned long long", true),
    ];

    /// <summary>
    /// The macros that are constants in C#, with their type in C.
    /// </summary>
    private static readonly (string Macros, string Type)[] MacroConstants =
    [
        ("SDL_(HINT|PROP)_.*", "char*"),
        ("SDL_(SOFTWARE|GPU)_RENDERER", "char*"),
        ("SDL_(MAJOR_|MINOR_|MICRO_)?VERSION", "int"),
        ("SDL_WINDOWPOS_.*", "int"),
        ("SDL_(RENDERER|WINDOW_SURFACE)_VSYNC_.*", "int"),
        ("SDL_GL_CONTEXT_.*", "int"),
        ("SDL_BUTTON_(LEFT|MIDDLE|RIGHT|X1|X2)", "int"),
        ("SDL_HAT_.*", "int"),
        ("SDL_JOYSTICK_AXIS_(MIN|MAX)", "int"),
        ("SDL_ALPHA_(OPAQUE|TRANSPARENT)", "int"),
        ("SDL_ALPHA_(OPAQUE|TRANSPARENT)_FLOAT", "float"),
        ("SDL_STANDARD_GRAVITY", "float"),
        ("SDL_CACHELINE_SIZE", "int"),
        ("SDL_DEBUG_TEXT_FONT_CHARACTER_SIZE", "int"),
        ("SDL_(MS|US|NS)_PER_.*", "long long"),
        ("SDL_AUDIO_MASK_.*", "unsigned int"),
        ("SDL_AUDIO_DEVICE_DEFAULT_.*", "unsigned int"),
        ("SDL_(PEN|TOUCH)_MOUSEID", "unsigned int"),
        ("SDL_(PEN|MOUSE)_TOUCHID", "unsigned long long"),
        // The features of a haptic device are the types of its effects, and more
        ("SDL_HAPTIC_(?!POLAR|CARTESIAN|SPHERICAL|STEERING_AXIS).*", "unsigned int"),
        ("SDL_ANDROID_EXTERNAL_STORAGE_.*", "unsigned int"),
        ("SDL_INVALID_UNICODE_CODEPOINT", "unsigned int"),
    ];

    /// <summary>
    /// The headers with macros for a C compiler or for what .NET has.
    /// </summary>
    private static readonly string[] IgnoredMacroHeaders =
    [
        "SDL_assert.h", "SDL_begin_code.h", "SDL_dlopennote.h", "SDL_endian.h", "SDL_main.h", "SDL_platform_defines.h", "SDL_stdinc.h"
    ];

    /// <summary>
    /// The other macros that are not constants. A macro of a new version is an error until it is here or in one of the tables above.
    /// </summary>
    private static readonly Regex IgnoredMacros = new("^SDL_((Begin|End)ThreadFunction|SCOPED_CAPABILITY|NO_THREAD_SAFETY_ANALYSIS)$");

    /// <summary>
    /// The functions that only work on one system, with the name of this system.
    /// </summary>
    private static readonly (Regex Function, string System)[] SystemFunctions =
    [
        (new("^SDL_(SetWindowsMessageHook|GetDirect3D9AdapterIndex|GetDXGIOutputInfo|RegisterApp|UnregisterApp)$"), "Windows"),
        (new("^SDL_(GDK.*|GetGDK.*)$"), "Microsoft GDK"),
        (new("^SDL_(Metal_.*|GetRenderMetal.*)$"), "macOS and iOS"),
        (new("^SDL_(.*iOS.*|OnApplicationDidChangeStatusBarOrientation)$"), "iOS"),
        (new("^SDL_(.*Android.*|IsChromebook|IsDeXMode)$"), "Android"),
        (new("^SDL_SetX11EventHook$"), "X11"),
        (new("^SDL_SetLinuxThreadPriority.*$"), "Linux"),
    ];

    /// <summary>
    /// The functions with the names of the C library, except the ones for the memory, the environment and the random numbers. .NET has them all.
    /// </summary>
    private const string CLibraryFunctions = "SDL_(?!hid_|(malloc|calloc|realloc|free)$|aligned_|(getenv|setenv|unsetenv)(_unsafe)?$|s?rand)[a-z].*";

    /// <summary>
    /// The defines to have the functions of all systems, with a compiler for Linux.
    /// </summary>
    private static readonly string[] AllSystemsDefines =
    [
        "SDL_PLATFORM_WINDOWS",
        "SDL_PLATFORM_WIN32",
        "SDL_PLATFORM_ANDROID",
        "SDL_PLATFORM_IOS",
        "SDL_DECLSPEC=__attribute__((visibility(\"default\")))",
    ];

    private static readonly string[] HeaderNames = ["SDL.h", "SDL_main.h", "SDL_vulkan.h"];

    protected override async Task<CSharpCompilation?> Generate()
    {
        var releaseFolder = await ExtractRelease();
        await UpdateNativeFiles(releaseFolder);

        var includeFolder = Path.Combine(releaseFolder, "include");
        var headers = HeaderNames.Select(x => Path.Combine(includeFolder, "SDL3", x)).ToList();
        var macros = MacroConstants.Concat(MacroEnums.Select(x => (x.Macros, x.IntegerType))).Select(x => (new Regex($"^{x.Item1}$"), x.Item2)).ToList();
        var abi = new Sdl3Abi(headers, options => ConfigureParser(options, includeFolder), AllSystemsDefines, macros, IsIgnoredMacro);

        var csOptions = new CSharpConverterOptions()
        {
            DefaultClassLib = "sdl3",
            DefaultNamespace = "XenoAtom.Interop",
            DefaultOutputFilePath = "/sdl3_library.generated.cs",
            DefaultDllImportNameAndArguments = "LibraryName",
            TargetVendor = "linux",
            TargetSystem = "gnu",
            DefaultCallingConvention = CallingConvention.Cdecl,
            DispatchOutputPerInclude = true,
            DisableRuntimeMarshalling = true,
            AllowMarshalForString = false,
            EnableAutoByRef = false,
            MapCLongToIntPtr = true,

            // Plain numbers, as in C. The other integer types are the identifiers of something.
            TypedefNoWrapForceList = { "Sint8", "Uint8", "Sint16", "Uint16", "Sint32", "Uint32", "Sint64", "Uint64", "SDL_Time", "SDL_SpinLock", "SDL_HapticEffectType" },

            MappingRules =
            {
                e => e.Map<CppFunction>(CLibraryFunctions).Discard(),
                // Functions with a va_list
                e => e.Map<CppFunction>("SDL_(SetErrorV|LogMessageV|IOvprintf)").Discard(),
                // The application has this function, not SDL
                e => e.Map<CppFunction>("SDL_main").Discard(),
                e => e.Map<CppTypedef>("SDL_CompareCallback(_r)?").Discard(),
                e => e.Map<CppTypedef>("SDL_iconv_t").Discard(),
                e => e.Map<CppTypedef>("SDL_GL(Profile|ContextFlag|ContextReleaseFlag|ContextResetNotification)").Discard(),
                e => e.Map<CppClass>("SDL_iconv_data_t|SDL_alignment_test|__va_list_tag").Discard(),
                e => e.Map<CppEnum>("SDL_DUMMY_ENUM").Discard(),

                // The structures of a message of Windows and of an event of X11
                e => e.MapType("MSG", "void*"),
                e => e.MapType("XEvent", "void"),

                // The types of Vulkan have a binding of their own: here they are the numbers that all bindings accept
                e => e.MapType("VkInstance", "nint"),
                e => e.MapType("VkPhysicalDevice", "nint"),
                e => e.MapType("VkSurfaceKHR", "ulong"),
                e => e.Map<CppClass>("Vk.*").Discard(),
                e => e.Map<CppParameter>("SDL_Vulkan_.*::allocator").Type("void*"),

                // wchar_t has 2 bytes on Windows, and 4 on the other systems
                e => e.Map<CppField>("SDL_hid_device_info::(serial_number|manufacturer_string|product_string)").Type("void*"),
                e => e.Map<CppParameter>("SDL_hid_open::serial_number").Type("void*"),
                e => e.Map<CppParameter>("SDL_hid_get_.*_string::string").Type("void*"),

                // An integer in C, to have room for the events of the application: an enum of C# has it too
                e => e.Map<CppField>("SDL_(Event|CommonEvent|UserEvent)::type").Type("SDL_EventType"),
                e => e.Map<CppParameter>("SDL_(PeepEvents|HasEvents?|FlushEvents?|SetEventEnabled|EventEnabled)::(type|minType|maxType)").Type("SDL_EventType"),
            },
        };

        // A macro that is not in a header is one of the defines
        static bool IsIgnoredMacro(CppMacro macro)
            => Path.GetFileName(macro.SourceFile) is not { } file || !file.StartsWith("SDL", StringComparison.Ordinal) || IgnoredMacroHeaders.Contains(file) || IgnoredMacros.IsMatch(macro.Name);

        foreach (var (name, type) in MacroConstants)
        {
            csOptions.MappingRules.Add(e => e.MapMacroToConst(name, type, type != "char*"));
        }

        foreach (var (type, name, integerType, _) in MacroEnums)
        {
            // C doesn't accept the typedef and an enum with the same name
            csOptions.MappingRules.Add(e => e.MapMacroToEnum(name, $"{type}{EnumSuffix}", integerType: integerType, explicitCast: true));
            csOptions.MappingRules.Add(e => e.Map<CppEnum>($"{type}{EnumSuffix}").Name(type));
        }

        csOptions.Plugins.Add(new TypedefConverterPlugin());
        csOptions.Plugins.Add(new CommentConverterPlugin());
        ConfigureParser(csOptions, includeFolder);
        csOptions.Defines.AddRange(AllSystemsDefines);

        var csCompilation = CSharpConverter.Convert(headers, csOptions)!;

        foreach (var message in csCompilation.Diagnostics.Messages)
        {
            Console.Error.WriteLine(message);
        }

        if (csCompilation.HasErrors)
        {
            Console.Error.WriteLine("Unexpected parsing errors");
            Environment.Exit(1);
        }

        foreach (var csEnum in csCompilation.AllEnums)
        {
            csEnum.IsFlags = MacroEnums.Any(x => x.Type == csEnum.Name && x.IsFlags);
        }

        foreach (var csStruct in csCompilation.AllStructs)
        {
            ProcessStruct(csStruct, abi);
        }

        var csFunctions = csCompilation.AllFunctions.ToList();
        var objects = GetObjects(csFunctions);
        foreach (var csFunction in csFunctions)
        {
            CheckSystem(csFunction, abi);
            ProcessBoolArgumentsFunction(csFunction);
            CreatePointerOverloads(csFunction, CreateStringOverloads(csFunction), objects);
        }

        foreach (var csFile in csCompilation.Members.OfType<CSharpGeneratedFile>())
        {
            ProcessConstants(csFile);
        }
        EnableNullable(csCompilation);

        // The names of C, that some functions don't have any more
        var names = csCompilation.AllFunctions.Select(x => x.CppElement).OfType<CppFunction>().Select(x => x.Name)
            .Concat(csCompilation.AllStructs.Select(x => x.Name))
            .Concat(csCompilation.AllEnums.Select(x => x.Name));
        abi.Save(Path.Combine(LibraryFolder, $"{ManagedPackageName}.Tests", "sdl3_abi.txt"), names.ToHashSet());
        return csCompilation;
    }

    private const string EnumSuffix = "__enum";

    private static void ConfigureParser(CppParserOptions options, string includeFolder)
    {
        options.Defines.Add("SDL_MAIN_HANDLED");
        options.Defines.Add("SDL_DISABLE_ALLOCA");
        // Leaves out the names of SDL 2
        options.Defines.Add("SDL_oldnames_h_");
        options.SystemIncludeFolders.Add(Path.Combine(AppContext.BaseDirectory, "sdl3", "sys_includes"));
        options.AdditionalArguments.Add("-nostdinc");
        options.IncludeFolders.Add(includeFolder);
    }

    private static string? GetSystem(string functionName) => SystemFunctions.FirstOrDefault(x => x.Function.IsMatch(functionName)).System;

    /// <summary>
    /// A new version of SDL can have more functions for one system.
    /// </summary>
    private static void CheckSystem(CSharpMethod csFunction, Sdl3Abi abi)
    {
        if (!abi.IsForAllSystems(csFunction.Name) && GetSystem(csFunction.Name) == null)
        {
            throw new InvalidOperationException($"The headers only have {csFunction.Name} on some systems: add it to {nameof(SystemFunctions)}");
        }
    }

    protected override string? GetNoteForCppFunction(CppFunction cppFunction) => GetSystem(cppFunction.Name);

    protected override string? GetRemarksForCppFunction(CppFunction cppFunction)
    {
        if (GetSystem(cppFunction.Name) is { } system)
        {
            return $"This function only works with {system}. The library of the other systems has it too, but there it does nothing, or returns an error.";
        }

        return cppFunction.Flags.HasFlag(CppFunctionFlags.Variadic)
            ? "The arguments of the format cannot be passed: write each % of the text as %%."
            : null;
    }

    protected override string GetNativeVersionMarkdown() =>
        $"""
         This package has the native binaries of SDL for all these systems. The file [`{NativeFiles.ListFileName}`](https://github.com/XenoAtom/XenoAtom.Interop/blob/main/src/sdl3/{ManagedPackageName}/{NativeFiles.ListFileName}) has their hashes, and where each one comes from.

         | System | Origin | Needs |
         | ------ | ------ | ----- |
         | {FormatSystems(WindowsFiles.Select(x => x.RuntimeIdentifier))} | [official release]({Descriptor.Release!.PageUrl}) | |
         | {FormatSystems(MacFiles.Select(x => x.RuntimeIdentifier))} | [official release]({Descriptor.Release.PageUrl}), the part for this processor | |
         | {FormatSystems(BuiltFiles.Select(x => x.RuntimeIdentifier))} | built by XenoAtom.Interop from the source of the release, which has no file for Linux | glibc 2.27 |
         | {FormatSystems(Descriptor.Release.AlpinePackages.Select(x => x.RuntimeIdentifier))} | [package of Alpine Linux](https://pkgs.alpinelinux.org/packages?name=sdl3) | musl |

         - An application that is published for one runtime identifier only gets the file of this one, of 2 to 3 MB. The universal file for macOS is split for this: each part is as it was, with its own signature.
         - On Linux, SDL loads the libraries of the system when it uses them, and works without the ones that are missing: X11, Wayland with `libdecor`, KMSDRM, PipeWire, PulseAudio, ALSA, JACK and udev.
         - The files for glibc use Wayland from `libwayland` 1.20 on, as in Ubuntu 22.04. With an older one, SDL uses X11.
         - The files for musl are built without D-Bus. There, SDL doesn't know if the theme of the system is dark, has file dialogs only with `zenity`, and has input methods through X11 (XIM) and Wayland, but not directly with IBus or Fcitx.
         - The library comes from the default search of .NET. To load another one, use `NativeLibrary.SetDllImportResolver` with the assembly of the binding and the name `SDL3`.
         - The license of SDL is in the folder `licenses` of the package. Its file `THIRD-PARTY-NOTICES.txt` has those of the work of others in SDL: an application has to ship them too.
         """;

    private static string FormatSystems(IEnumerable<string> runtimeIdentifiers) => string.Join(", ", runtimeIdentifiers.Select(x => $"`{x}`"));

    protected override string GetUrlDocumentationForCppFunction(CppFunction cppFunction) => $"https://wiki.libsdl.org/SDL3/{cppFunction.Name}";

    /// <summary>
    /// Uses types with the same size and place as in C, for any program that uses the binding.
    /// </summary>
    private static void ProcessStruct(CSharpStruct csStruct, Sdl3Abi abi)
    {
        foreach (var csMember in csStruct.Members.ToList())
        {
            switch (csMember)
            {
                case CSharpProperty { ReturnType: CSharpFunctionPointer csFunctionPointer }:
                    ProcessFunctionPointer(csFunctionPointer);
                    break;

                case CSharpField { FieldType: CSharpFunctionPointer csFunctionPointer }:
                    ProcessFunctionPointer(csFunctionPointer);
                    break;

                case CSharpField csField when csField.CppElement is CppField cppField && abi.IsPackedOnWindowsX86(csStruct.Name, cppField.Name):
                    PackField(csStruct, csField);
                    break;
            }
        }
    }

    /// <summary>
    /// A bool is not blittable in an assembly without DisableRuntimeMarshalling: a method with UnmanagedCallersOnly can't have one there.
    /// </summary>
    private static void ProcessFunctionPointer(CSharpFunctionPointer csFunctionPointer)
    {
        if (IsBool(csFunctionPointer.ReturnType))
        {
            csFunctionPointer.ReturnType = CSharpPrimitiveType.Byte();
        }

        foreach (var csParameter in csFunctionPointer.Parameters.Where(x => IsBool(x.ParameterType)))
        {
            csParameter.ParameterType = CSharpPrimitiveType.Byte();
        }

        static bool IsBool(CSharpType? csType) => (csType is CSharpTypeWithAttributes csTypeWithAttributes ? csTypeWithAttributes.ElementType : csType) is CSharpPrimitiveType { Kind: CSharpPrimitiveKind.Bool };
    }

    /// <summary>
    /// On Windows x86, SDL aligns its structures to 4 bytes, but .NET aligns a number of 64 bits to 8 bytes: the field is a private one with
    /// the alignment of a pointer, and a property gives its value.
    /// </summary>
    private static void PackField(CSharpStruct csStruct, CSharpField csField)
    {
        var csType = csField.FieldType!;
        var name = csField.Name;
        var csProperty = new CSharpProperty(name)
        {
            Comment = csField.Comment,
            Visibility = CSharpVisibility.Public,
            ReturnType = csType,
            GetBody = (writer, _) =>
            {
                writer.Write("return Unsafe.BitCast<PackedInt64, ");
                csType.DumpReferenceTo(writer);
                writer.WriteLine($">(_{name});");
            },
            SetBody = (writer, _) =>
            {
                writer.Write($"_{name} = Unsafe.BitCast<");
                csType.DumpReferenceTo(writer);
                writer.WriteLine(", PackedInt64>(value);");
            },
        };
        csStruct.Members.Insert(csStruct.Members.IndexOf(csField) + 1, csProperty);

        csField.Name = $"_{name}";
        csField.Comment = null;
        csField.Visibility = CSharpVisibility.Private;
        csField.FieldType = new CSharpFreeType("PackedInt64");
    }

    /// <summary>
    /// Creates the overloads for the texts. A parameter is a pointer, a literal in UTF-8, or characters that are converted. A text that SDL returns is a string.
    /// </summary>
    /// <returns>The overloads, or the function itself if it has no text.</returns>
    private static List<CSharpMethod> CreateStringOverloads(CSharpMethod csFunction)
    {
        var cppFunction = (CppFunction)csFunction.CppElement!;
        var texts = new List<int>();
        for (var i = 0; i < cppFunction.Parameters.Count; i++)
        {
            if (IsText(cppFunction.Parameters[i].Type, out var isConst) && isConst)
            {
                texts.Add(i);
            }
        }

        var csTextReturnType = GetTextReturnType(cppFunction);
        if (csTextReturnType == null && texts.Count == 0)
        {
            return [csFunction];
        }

        var csOverloads = new List<CSharpMethod>();
        var members = ((ICSharpContainer)csFunction.Parent!).Members;
        var index = members.IndexOf(csFunction) + 1;

        if (csTextReturnType != null)
        {
            if (texts.Count == 0)
            {
                Add(_ => false);
            }

            // As the other libraries: the function with the name of the native one returns a string, the raw one ends with _
            csFunction.Name = $"{csFunction.Name}_";
        }

        if (texts.Count > 0)
        {
            Add(_ => true);
            Add(_ => false);

            // The name of a property or of a hint is often a constant, with a value that isn't
            if (texts.Count > 1 && cppFunction.Parameters[texts[0]].Name == "name")
            {
                Add(i => i == texts[0]);
            }
        }
        return csOverloads;

        void Add(Func<int, bool> isUtf8)
        {
            var csOverload = csFunction.Clone();
            csOverload.Name = cppFunction.Name;
            csOverload.IsManaged = true;
            foreach (var i in texts)
            {
                csOverload.Parameters[i].ParameterType = isUtf8(i)
                    ? new CSharpTypeWithAttributes(new CSharpFreeType("ReadOnlyMemoryUtf8")) { Attributes = { new CSharpMarshalUsingAttribute("typeof(ReadOnlyMemoryUtf8Marshaller)") } }
                    : new CSharpTypeWithAttributes(new CSharpFreeType("ReadOnlySpan<char>")) { Attributes = { new CSharpMarshalUsingAttribute("typeof(Utf8CustomMarshaller)") } };
            }

            if (csTextReturnType != null)
            {
                csOverload.ReturnType = csTextReturnType;
            }

            members.Insert(index++, csOverload);
            csOverloads.Add(csOverload);
        }
    }

    private static CSharpType? GetTextReturnType(CppFunction cppFunction)
    {
        if (!IsText(cppFunction.ReturnType, out var isConst))
        {
            return null;
        }

        var marshaller = "Utf8CustomMarshaller";
        if (!isConst)
        {
            // The others return a pointer in a buffer of the caller
            if (cppFunction.Comment?.ToString().Contains("SDL_free()", StringComparison.Ordinal) != true)
            {
                return null;
            }
            marshaller = "OwnedUtf8Marshaller";
        }

        return new CSharpTypeWithAttributes(new CSharpFreeType("string?"))
        {
            Attributes = { new CSharpMarshalUsingAttribute($"typeof({marshaller})") { Scope = CSharpAttributeScope.Return } }
        };
    }

    private static bool IsText(CppType cppType, out bool isConst)
        => cppType.TryGetElementTypeFromPointer(out isConst, out var elementType) && elementType is CppPrimitiveType { Kind: CppPrimitiveKind.Char };

    /// <summary>
    /// Writes the values as C# needs them. A constant with a text is a literal in UTF-8, that the functions accept without a conversion.
    /// </summary>
    private static void ProcessConstants(CSharpGeneratedFile csFile)
    {
        var members = csFile.GetLibClassFromGeneratedFile().Members;
        foreach (var csField in members.OfType<CSharpField>())
        {
            csField.InitValue = csField.FieldType switch
            {
                CSharpPrimitiveType { Kind: CSharpPrimitiveKind.Float } => $"{csField.InitValue}f",
                CSharpPrimitiveType { Kind: CSharpPrimitiveKind.ULong } when csField.InitValue!.StartsWith('-') => $"unchecked((ulong){csField.InitValue})",
                _ => csField.InitValue
            };
        }

        foreach (var csField in members.OfType<CSharpField>().Where(x => x.FieldType is CSharpPrimitiveType { Kind: CSharpPrimitiveKind.String }).ToList())
        {
            var index = members.IndexOf(csField);
            members.RemoveAt(index);
            members.Insert(index, new CSharpProperty(csField.Name)
            {
                CppElement = csField.CppElement,
                Comment = csField.Comment,
                Visibility = CSharpVisibility.Public,
                Modifiers = CSharpModifiers.Static,
                ReturnType = new CSharpFreeType("ReadOnlyMemoryUtf8"),
                GetBodyInlined = $"{csField.InitValue}u8",
            });
        }
    }

    private class TypedefConverterPlugin : ICSharpConverterPlugin
    {
        public void Register(CSharpConverter converter, CSharpConverterPipeline pipeline) => pipeline.TypedefConverters.Add(ConvertTypedef);

        private static CSharpElement? ConvertTypedef(CSharpConverter converter, CppTypedef cppTypedef, CSharpElement context)
        {
            if (MacroEnums.All(x => x.Type != cppTypedef.Name))
            {
                return null;
            }

            // The mapping rule renames the enum when it is converted, before or after this typedef
            var cppEnum = converter.CurrentCppCompilation!.Enums.First(x => x.Name == cppTypedef.Name || x.Name == $"{cppTypedef.Name}{EnumSuffix}");
            var csEnum = (CSharpEnum)converter.GetCSharpType(cppEnum, context)!;
            csEnum.Comment ??= converter.GetCSharpComment(cppTypedef, csEnum);
            return csEnum;
        }
    }

    /// <summary>
    /// The default converter joins the paragraphs, and keeps the name of a command in a text of several lines.
    /// </summary>
    private partial class CommentConverterPlugin : ICSharpConverterPlugin
    {
        public void Register(CSharpConverter converter, CSharpConverterPipeline pipeline) => pipeline.CommentConverters.Add(ConvertComment);

        private static CSharpComment? ConvertComment(CSharpConverter converter, CppElement element, CSharpElement context)
        {
            var csComment = DefaultCommentConverter.ConvertComment(converter, element, context);
            foreach (var csXmlComment in csComment?.Children.OfType<CSharpXmlComment>() ?? [])
            {
                foreach (var csText in csXmlComment.Children.OfType<CSharpTextComment>())
                {
                    csText.Text = CommandRegex().Replace(csText.Text, string.Empty);
                }

                if (csXmlComment.TagName == "remarks")
                {
                    var paragraphs = csXmlComment.Children.ToList();
                    csXmlComment.Children.Clear();
                    foreach (var paragraph in paragraphs)
                    {
                        csXmlComment.Children.Add(new CSharpXmlComment("para") { IsInline = true, Children = { paragraph } });
                        csXmlComment.Children.Add(new CSharpTextComment("\n"));
                    }
                }
            }
            return csComment;
        }

        [GeneratedRegex(@"^\s*@\w+\s+")]
        private static partial Regex CommandRegex();
    }
}

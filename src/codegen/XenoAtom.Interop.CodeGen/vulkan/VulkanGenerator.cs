// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using ClangSharp.Interop;
using CppAst;
using CppAst.CodeGen.CSharp;

namespace XenoAtom.Interop.CodeGen.vulkan;

/// <summary>
/// Generator for Vulkan API.
/// </summary>
internal partial class VulkanGenerator(LibDescriptor descriptor) : GeneratorBase(descriptor)
{
    private const string CommonVkExt = "(AMD|AMDX|ARM|EXT|GOOGLE|HUAWEI|IMG|INTEL|KHR|LUNARG|NV|NVX|QCOM|SEC|VALVE)";
    private const string CommonVkUint = "(MAX|QUEUE|REMAINING|SHADER|VERSION_1|TRUE|FALSE|UUID|ATTACHMENT|LUID|SUBPASS)";
    private readonly List<CppFunction> _extensionFunctions = new();
    private readonly Dictionary<string, VulkanCommand> _functionRegistry = new();
    private readonly Dictionary<VulkanDocTypeKind, VulkanDocDefinitions> _docDefinitions = new();
    private readonly Dictionary<string, CSharpStruct> _structFunctionPointers = new();
    private readonly Dictionary<string, VulkanElementInfo> _vulkanElementInfos = new();
    private readonly List<int> _tempOptionalParameterIndexList = new();
    private readonly Dictionary<string, Dictionary<string, string>> _mapStructToFieldsWithDefaultValue = new();

    /// <summary>
    /// The versions and extensions that are generated, evaluated by the conditional directives of the documentation.
    /// </summary>
    private readonly HashSet<string> _generatedVersionsAndExtensions = new();

    /// <summary>
    /// The flags that are equivalent to several other flags (e.g. VK_PIPELINE_STAGE_2_ALL_TRANSFER_BIT).
    /// </summary>
    private readonly Dictionary<string, string[]> _equivalentFlags = new();

    /// <summary>
    /// The defines of the platforms that are generated.
    /// </summary>
    private static readonly string[] PlatformDefines =
    [
        "VK_USE_PLATFORM_ANDROID_KHR",
        "VK_USE_PLATFORM_IOS_MVK",
        "VK_USE_PLATFORM_MACOS_MVK",
        "VK_USE_PLATFORM_METAL_EXT",
        "VK_USE_PLATFORM_VI_NN",
        "VK_USE_PLATFORM_WAYLAND_KHR",
        "VK_USE_PLATFORM_WIN32_KHR",
        "VK_USE_PLATFORM_XCB_KHR",
        "VK_USE_PLATFORM_XLIB_KHR",
        "VK_USE_PLATFORM_DIRECTFB_EXT",
        "VK_USE_PLATFORM_XLIB_XRANDR_EXT",
        "VK_USE_PLATFORM_GGP",
        "VK_USE_PLATFORM_SCREEN_QNX",
        "VK_ENABLE_BETA_EXTENSIONS",
        "VK_USE_PLATFORM_FUCHSIA"
    ];

    private readonly HashSet<string> GlobalCommands =
    [
        "vkEnumerateInstanceVersion",
        "vkEnumerateInstanceExtensionProperties",
        "vkEnumerateInstanceLayerProperties",
        "vkCreateInstance"
    ];

    private readonly HashSet<string> _structsAsRecord = new()
    {
        "VkOffset2D",
        "VkOffset3D",
        "VkExtent2D",
        "VkExtent3D",
        "VkRect2D",
    };

    public override async Task Initialize(ApkManager apkHelper)
    {
        await base.Initialize(apkHelper);

        await Apk.ExtractFolders("vulkan-headers", "vulkan-registry", "usr/share/vulkan/registry/");

        var vkXml = Path.Combine(AppContext.BaseDirectory, Apk.GetSubCacheDirectory("vulkan-registry", "main"), "vk.xml");
        if (!File.Exists(vkXml))
        {
            throw new FileNotFoundException($"Cannot find Vulkan registry: {vkXml}");
        }

        LoadVulkanRegistry(vkXml);

        await DownloadAndProcessManPages();
    }

    protected override async Task<CSharpCompilation?> Generate()
    {
        var sysIncludes = Apk.GetSysIncludeDirectory("main");
        var vulkanSysIncludes = Path.Combine(AppContext.BaseDirectory, "vulkan_sys_includes");

        var vulkanInclude = Apk.GetPackageIncludeDirectory("vulkan-headers");

        var csOptions = new CSharpConverterOptions()
        {
            DefaultClassLib = "vulkan",
            DefaultNamespace = "XenoAtom.Interop",
            DefaultOutputFilePath = "/vulkan_library.generated.cs",
            DefaultDllImportNameAndArguments = "LibraryName",
            TargetVendor = "linux",
            TargetSystem = "gnu",
            DefaultCallingConvention = CallingConvention.StdCall, // For Vulkan, on Windows it's stdcall, otherwise it's cdecl
            AdditionalArguments =
            {
                "-nostdinc"
            },
            SystemIncludeFolders =
            {
                sysIncludes,
                vulkanSysIncludes
            },
            IncludeFolders =
            {
                vulkanInclude
            },
            // CppAst resolves a typedef of a system header to its underlying type: (u)int64_t would be an (unsigned) long mapped to
            // nint/nuint like size_t, and int8_t a char mapped to byte. Declaring them again here, after <stdint.h>, keeps their names,
            // which are mapped to long/ulong/sbyte.
            PreHeaderText = @"
#include <stdint.h>
typedef signed char int8_t;
typedef signed long int64_t;
typedef unsigned long uint64_t;
#define LUID unsigned long long
",

            DispatchOutputPerInclude = true,
            DisableRuntimeMarshalling = true,
            AllowMarshalForString = false,
            EnableAutoByRef = false,
            MapCLongToIntPtr = true,

            MappingRules =
            {
                e => e.Map<CppEnum>("VkLoaderFeastureFlagBits").Name("VkLoaderFeatureFlagBits"), // 🧐
                e => e.MapMacroToConst(@"VK_API_VERSION_1_\d", "unsigned int"),
                e => e.MapMacroToConst($@"VK_{CommonVkExt}_\w+(?<!_NAME)", "int"),
                e => e.MapMacroToConst($@"VK_{CommonVkExt}_\w+_NAME", "char*"),
                e => e.MapMacroToConst($@"VK_{CommonVkUint}\w*", "unsigned int"),
                e => e.MapMacroToConst($@"VK_LOD_CLAMP_NONE", "float"),
            },
        };

        csOptions.Defines.AddRange(PlatformDefines);

        var files = new List<string>()
        {
            Path.Combine(vulkanInclude, "vulkan/vulkan.h"),
            Path.Combine(vulkanInclude, "vulkan/vk_icd.h"),
            Path.Combine(vulkanInclude, "vulkan/vk_layer.h"),
        };

        csOptions.Plugins.Add(new CSharpConverterVulkanTypedefFlags());

        // Copy the declarations of the 64-bit flags for the tests, which are comparing them with the generated constants
        var flags64Declarations = File.ReadLines(Path.Combine(vulkanInclude, "vulkan/vulkan_core.h")).Where(x => x.StartsWith("static const Vk", StringComparison.Ordinal));
        File.WriteAllLines(Path.Combine(RepositoryRootFolder, "src", "vulkan", "XenoAtom.Interop.vulkan.Tests", "vulkan_core_flags64.txt"), flags64Declarations);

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

        foreach (var csStruct in csCompilation.AllStructs.Distinct())
        {
            ApplyDocumentation(csStruct);
            AddVulkanVersionAndExtensionInfoToCSharpElement(csStruct);
            ProcessStruct(csStruct);

            // Collect PFN function pointers
            if (csStruct.Name.Contains("PFN_vk", StringComparison.Ordinal))
            {
                _structFunctionPointers.Add(csStruct.Name["PFN_".Length..], csStruct);
            }
        }

        ExpandStructAliases(csCompilation);

        foreach (var csFunction in csCompilation.AllFunctions.Distinct())
        {
            ProcessVulkanFunction(csFunction);
        }

        foreach (var csEnum in csCompilation.AllEnums.Distinct())
        {
            ProcessVulkanEnum(csEnum);
        }

        // Transform const string literal into ReadOnlyMemoryUtf8
        foreach (var csField in csCompilation.AllFields)
        {
            if (csField.FieldType is CSharpPrimitiveType primitiveType && primitiveType.Kind == CSharpPrimitiveKind.String)
            {
                var csProperty = new CSharpProperty(csField.Name)
                {
                    ReturnType = new CSharpFreeType("ReadOnlyMemoryUtf8"),
                    GetBodyInlined = csField.InitValue + "u8",
                    Visibility = CSharpVisibility.Public,
                    Modifiers = CSharpModifiers.Static,
                };
                var parent = (ICSharpContainer)csField.Parent!;
                parent.Members.Insert(parent.Members.IndexOf(csField) + 1, csProperty);
                parent.Members.Remove(csField);
            }
        }

        foreach (var csClass in csCompilation.AllClasses)
        {
            foreach (var csField in csClass.Members.OfType<CSharpField>())
            {
                if (csField.FieldType is CSharpEnum csEnum)
                {
                    // Copy the comment from the enum to the field
                    var csEnumItem = (CSharpEnumItem?)csEnum.Members.FirstOrDefault(x => x is CSharpEnumItem csEnumItem && csEnumItem.Name == csField.Name);
                    if (csEnumItem is not null && csField.Comment is null)
                    {
                        csField.Comment = csEnumItem.Comment;
                    }
                }
            }
        }
 
        return csCompilation;
    }

    private static string GetApiVersionDefine(string apiVersion)
    {
        return $"VK_API_VERSION_{apiVersion.Replace(".", "_")}";
    }

    private void ApplyApiVersion(CSharpElement csElement)
    {
        if (csElement.CppElement is ICppMember cppMember)
        {
            var cppName = cppMember.Name;
            if (_vulkanElementInfos.TryGetValue(cppName, out var elementInfo) && elementInfo.ApiVersion != null)
            {
                List<CSharpAttribute>? attributes = null;
                if (csElement is CSharpEnum csEnum)
                {
                    attributes = csEnum.Attributes;
                }
                else if (csElement is CSharpStruct csStruct)
                {
                    attributes = csStruct.Attributes;
                }
                else if (csElement is CSharpMethod csMethod)
                {
                    attributes = csMethod.Attributes;
                }

                if (attributes != null)
                {
                    var apiVersion = GetApiVersionDefine(elementInfo.ApiVersion);
                    attributes.Add(new CSharpFreeAttribute($"VkVersion({apiVersion})"));
                }
            }
        }
    }
    
    private void ProcessStruct(CSharpStruct csStruct)
    {
        var cppName = ((ICppMember)csStruct.CppElement!).Name;

        ApplyApiVersion(csStruct);

        if (_structsAsRecord.Contains(cppName))
        {
            csStruct.IsRecord = true;
        }

        // The element type of a fixed buffer is converted from the canonical type (char => byte), which loses the sign of int8_t
        foreach (var csField in csStruct.Members.OfType<CSharpField>())
        {
            if (csField is { FieldType: CSharpFixedArrayType fixedArrayType, CppElement: CppField { Type: CppArrayType { ElementType: CppTypedef { Name: "int8_t" } } } })
            {
                csField.FieldType = new CSharpFixedArrayType(CSharpPrimitiveType.SByte(), fixedArrayType.Size);
            }
        }

        if (!_mapStructToFieldsWithDefaultValue.TryGetValue(cppName, out var fieldsWithDefaultValue))
        {
            return;
        }

        // Apply default value
        foreach (var csField in csStruct.Members.OfType<CSharpField>())
        {
            if (fieldsWithDefaultValue.TryGetValue(csField.Name, out var defaultValue))
            {
                csField.InitValue = defaultValue;
                csStruct.ForcePrimaryConstructorParameters = true;
            }
        }
    }

    /// <summary>
    /// Generates the typedef alias of a struct (e.g. `typedef VkPhysicalDeviceFeatures2 VkPhysicalDeviceFeatures2KHR`) with the fields
    /// and the default values of this struct, instead of the readonly wrapper generated by default for a typedef.
    /// </summary>
    /// <remarks>
    /// With a wrapper, `new VkPhysicalDeviceFeatures2KHR()` would not initialize `sType` and the fields would not be accessible.
    /// This must run after <see cref="ProcessStruct"/> has been applied to all structs.
    /// </remarks>
    private static void ExpandStructAliases(CSharpCompilation csCompilation)
    {
        var csStructs = csCompilation.AllStructs.Distinct().ToList();
        var cppClassToStruct = csStructs.Where(x => x.CppElement is CppClass).ToDictionary(x => x.CppElement!, ReferenceEqualityComparer.Instance);

        foreach (var csAlias in csStructs)
        {
            if (csAlias.CppElement is CppTypedef cppTypedef && cppTypedef.GetCanonicalType() is CppClass cppClass)
            {
                ExpandStructAlias(csAlias, cppClassToStruct[cppClass]);
            }
        }
    }

    private static void ExpandStructAlias(CSharpStruct csAlias, CSharpStruct csTarget)
    {
        csAlias.IsRecord = csTarget.IsRecord;
        csAlias.Modifiers = csTarget.Modifiers;
        csAlias.ForcePrimaryConstructorParameters = csTarget.ForcePrimaryConstructorParameters;
        csAlias.PrimaryConstructorParameters.Clear();
        csAlias.Attributes.AddRange(csTarget.Attributes.OfType<CSharpStructLayoutAttribute>());

        var fullComment = csAlias.Comment as CSharpFullComment ?? new CSharpFullComment();
        if (!fullComment.Children.OfType<CSharpXmlComment>().Any(x => x.TagName == "summary"))
        {
            fullComment.Children.Insert(0, new CSharpXmlComment("summary")
            {
                Children =
                {
                    new CSharpTextComment("Alias of "),
                    new CSharpXmlComment("see")
                    {
                        IsInline = true,
                        IsSelfClosing = true,
                        Attributes = { new CSharpXmlAttribute("cref", csTarget.Name) }
                    },
                    new CSharpTextComment(", with the same fields and implicitly convertible from/to it.")
                }
            });
        }
        csAlias.Comment = fullComment;

        csAlias.Members.Clear();
        foreach (var member in csTarget.Members)
        {
            csAlias.Members.Add(CloneStructMember(member));
        }

        // The conversions, and the constructor and property that the previous wrapper was providing
        var alias = csAlias.Name;
        var target = $"vulkan.{csTarget.Name}";
        csAlias.Members.Add(new CSharpLineElement($"public {alias}({target} value) : this() => this = value;"));
        csAlias.Members.Add(new CSharpLineElement($"public {target} Value {{ readonly get => this; init => this = value; }}"));
        csAlias.Members.Add(new CSharpLineElement($"public static implicit operator {target}({alias} from) => global::System.Runtime.CompilerServices.Unsafe.BitCast<{alias}, {target}>(from);"));
        csAlias.Members.Add(new CSharpLineElement($"public static implicit operator {alias}({target} from) => global::System.Runtime.CompilerServices.Unsafe.BitCast<{target}, {alias}>(from);"));
    }

    private static CSharpElement CloneStructMember(CSharpElement member)
    {
        switch (member)
        {
            case CSharpField csField:
            {
                var newField = new CSharpField(csField.Name)
                {
                    CppElement = csField.CppElement,
                    Comment = csField.Comment,
                    Visibility = csField.Visibility,
                    Modifiers = csField.Modifiers,
                    FieldType = csField.FieldType,
                    InitValue = csField.InitValue,
                };
                newField.Attributes.AddRange(csField.Attributes);
                return newField;
            }
            // Property of a bitfield: its body is accessing its storage field by name
            case CSharpProperty csProperty:
            {
                var newProperty = new CSharpProperty(csProperty.Name)
                {
                    CppElement = csProperty.CppElement,
                    Comment = csProperty.Comment,
                    Visibility = csProperty.Visibility,
                    Modifiers = csProperty.Modifiers,
                    ReturnType = csProperty.ReturnType,
                    GetBody = csProperty.GetBody,
                    SetBody = csProperty.SetBody,
                };
                newProperty.Attributes.AddRange(csProperty.Attributes);
                return newProperty;
            }
            default:
                throw new InvalidOperationException($"Unsupported member {member.GetType().Name} in the struct {((CSharpStruct)member.Parent!).Name} to clone for an alias");
        }
    }

    private void ProcessVulkanEnum(CSharpEnum csEnum)
    {
        ApplyDocumentation(csEnum);
        AddVulkanVersionAndExtensionInfoToCSharpElement(csEnum);
        ApplyApiVersion(csEnum);
    }

    [GeneratedRegex($"{CommonVkExt}")]
    private static partial Regex RegexCommandExt();


    private VulkanExtensionKind GetFunctionExtensionKind(CSharpMethod csFunction, string name)
    {
        var extensionKind = VulkanExtensionKind.Unknown;
        if (_vulkanElementInfos.TryGetValue(name, out var elementInfo))
        {
            if (elementInfo.ExtensionKind != VulkanExtensionKind.Unknown)
            {
                extensionKind = elementInfo.ExtensionKind;
            }
        }

        if (csFunction.Parameters.Count > 0 && csFunction.Parameters[0].ParameterType is CSharpNamedType namedType)
        {
            var newExtensionKind = namedType.Name == "VkInstance" || namedType.Name == "VkPhysicalDevice"
                ? VulkanExtensionKind.Instance
                : VulkanExtensionKind.Device;

            // Weird case, some extensions/functions are not properly tagged in the registry
            if (newExtensionKind != extensionKind && extensionKind == VulkanExtensionKind.Instance)
            {
                // Keep it as instance (e.g. vkSetDebugUtilsObjectNameEXT)
                extensionKind = VulkanExtensionKind.Instance;
            }
            else
            {
                extensionKind = newExtensionKind;
            }
        }

        return extensionKind;
    }

    private void ProcessVulkanFunction(CSharpMethod csFunction)
    {
        // Apply doc to the function
        ApplyDocumentation(csFunction);
        AddVulkanVersionAndExtensionInfoToCSharpElement(csFunction);
        ApplyApiVersion(csFunction);

        if (!_structFunctionPointers.TryGetValue(csFunction.Name, out var pfn))
        {
            Console.WriteLine($"Warning, cannot find PFN for function {csFunction.Name}");
            return;
        }

        var cppFunction = (CppFunction)csFunction.CppElement!;

        // In C, fixed-size array parameters (e.g. `const float blendConstants[4]`) decay to element pointers.
        // Fix both the function signature and the corresponding PFN_* function pointer delegate parameters.
        NormalizeFixedArrayParameters(csFunction, pfn, cppFunction);

        var extensionKind = GetFunctionExtensionKind(csFunction, cppFunction.Name);

        pfn.BaseTypes.Add(new CSharpGenericTypeReference(
            extensionKind switch
            {
                VulkanExtensionKind.Instance => "IvkInstanceFunctionPointer",
                VulkanExtensionKind.Device => "IvkDeviceFunctionPointer",
                VulkanExtensionKind.Global => "IvkGlobalFunctionPointer",
                _ => "IvkFunctionPointer",
            }, [pfn]));

        if (extensionKind == VulkanExtensionKind.Unknown)
        {
            Console.WriteLine($"Warning, cannot find extension kind for function {csFunction.Name}");
        }

        var csProperty = new CSharpProperty("Name")
        {
            ReturnType = new CSharpFreeType($"ReadOnlyMemoryUtf8"),
            GetBodyInlined = $"\"{csFunction.Name}\"u8",
            Visibility = CSharpVisibility.Public,
            Modifiers = CSharpModifiers.Static,
        };

        csProperty.Comment = new CSharpFullComment()
        {
            Children =
            {
                new CSharpXmlComment("summary")
                {
                    Children =
                    {
                        new CSharpTextComment("Gets the prototype of the function "),
                        new CSharpXmlComment("c") { IsInline = true, Children = { new CSharpTextComment(csFunction.Name) } },
                        new CSharpTextComment(".")
                    }
                }
            }
        };
        var parent = (ICSharpContainer)csFunction.Parent!;
        pfn.Members.Add(csProperty);

        // Extension functions are not part of the core API, so we should remove LibraryImport for them
        var isExtensionFunction = IsFunctionPointerStruct(cppFunction);
        if (isExtensionFunction)
        {
            parent.Members.Remove(csFunction);

            // Record the extension function to still expose it in the supported API list of functions
            _extensionFunctions.Add(cppFunction);
        }

        // Add an invoke method to the function pointer to allow calling the function pointers with proper arguments names and ref/in types
        var csMethod = new CSharpMethod("Invoke")
        {
            Comment = csFunction.Comment,
            ReturnType = csFunction.ReturnType,
            Visibility = CSharpVisibility.Public,
            Body = (writer, _) =>
            {
                var isReturnVoid = csFunction.ReturnType is CSharpPrimitiveType primitiveType && primitiveType.Kind == CSharpPrimitiveKind.Void;

                foreach (var csParameter in csFunction.Parameters)
                {
                    if (csParameter.ParameterType is CSharpRefType refType)
                    {
                        writer.Write("fixed (");
                        refType.ElementType.DumpReferenceTo(writer);
                        writer.WriteLine($"* __{csParameter.Name} = &{csParameter.Name})");
                    }
                }

                if (!isReturnVoid)
                {
                    writer.Write("return ");
                }
                writer.Write("Value(");
                for (var i = 0; i < csFunction.Parameters.Count; i++)
                {
                    var csParameter = csFunction.Parameters[i];
                    if (i > 0)
                    {
                        writer.Write(", ");
                    }
                    writer.Write(csParameter.ParameterType is CSharpRefType ? $"__{csParameter.Name}" : csParameter.Name);
                }

                writer.WriteLine(");");
            }
        };
        var csPointerProperty = new CSharpProperty("Pointer")
        {
            ReturnType = CSharpPrimitiveType.IntPtr(),
            GetBodyInlined = "(nint)Value",
            Visibility = CSharpVisibility.Public,
        };

        var csIsNullProperty = new CSharpProperty("IsNull")
        {
            ReturnType = CSharpPrimitiveType.Bool(),
            GetBodyInlined = "(nint)Value == 0",
            Visibility = CSharpVisibility.Public,
        };

        pfn.Members.Add(csMethod);
        pfn.Members.Add(csPointerProperty);
        pfn.Members.Add(csIsNullProperty);

        // Replicate parameters
        foreach (var csParameter in csFunction.Parameters)
        {
            csMethod.Parameters.Add(csParameter);
        }

        CreateNewFunctionOverloads(csFunction);
    }

    private static void NormalizeFixedArrayParameters(CSharpMethod csFunction, CSharpStruct pfn, CppFunction cppFunction)
    {
        for (int i = 0; i < csFunction.Parameters.Count && i < cppFunction.Parameters.Count; i++)
        {
            var cppParamType = cppFunction.Parameters[i].Type;
            while (cppParamType is CppQualifiedType qualifiedType)
            {
                cppParamType = qualifiedType.ElementType;
            }

            if (cppParamType is not CppArrayType { Size: > 0 })
            {
                continue;
            }

            CSharpType? elementType = csFunction.Parameters[i].ParameterType switch
            {
                CSharpFixedArrayType fixedArrayType => fixedArrayType.ElementType,
                CSharpArrayType arrayType => arrayType.ElementType,
                CSharpGenericTypeReference { TypeArguments.Count: 1 } genericType => genericType.TypeArguments[0],
                _ => null,
            };

            if (elementType is null)
            {
                continue;
            }

            var pointerType = new CSharpPointerType(elementType);
            csFunction.Parameters[i].ParameterType = pointerType;

            foreach (var member in pfn.Members)
            {
                CSharpFunctionPointer? fnPtr = member switch
                {
                    CSharpProperty prop when prop.ReturnType is CSharpFunctionPointer fp => fp,
                    CSharpMethod method when method.ReturnType is CSharpFunctionPointer fp => fp,
                    CSharpMethod method when method.Parameters.Count == 1 && method.Parameters[0].ParameterType is CSharpFunctionPointer fp => fp,
                    _ => null,
                };

                if (fnPtr is not null && i < fnPtr.Parameters.Count)
                {
                    fnPtr.Parameters[i].ParameterType = pointerType;
                }
            }
        }
    }

    private static bool IsFunctionPointerStruct(CppFunction cppFunction)
    {
        return RegexCommandExt().IsMatch(cppFunction.Name);
    }
    
    private void CreateNewFunctionOverloads(CSharpMethod csFunction)
    {
        var cppFunction = (CppFunction)csFunction.CppElement!;
        var pfn = _structFunctionPointers[cppFunction.Name];
        bool isExtensionFunction = IsFunctionPointerStruct(cppFunction);

        if (!TryGetVulkanCommand(cppFunction.Name, out var command))
        {
            Console.WriteLine($"Warning, cannot find Vulkan command for function {cppFunction.Name}");
            return;
        }

        if (command.Parameters.Count != csFunction.Parameters.Count)
        {
            Console.WriteLine($"Warning, Vulkan command {cppFunction.Name} from registry has different number of parameters {command.Parameters.Count} than the C function {csFunction.Name} {cppFunction.Parameters.Count}");
            return;
        }

        _tempOptionalParameterIndexList.Clear();
        var parameterListToProcess = GetParamToProcessArray(csFunction, command, cppFunction, _tempOptionalParameterIndexList);

        // Process optional parameters
        int lastIndex = cppFunction.Parameters.Count - 1;
        for (var i = _tempOptionalParameterIndexList.Count - 1; i >= 0 ; i--)
        {
            var optionalIndex = _tempOptionalParameterIndexList[i];
            if (optionalIndex != lastIndex)
            {
                break;
            }
            lastIndex--;

            csFunction.Parameters[optionalIndex].DefaultValue = "default";
        }

        // If there are no parameters to marshal, we don't need to create a new overload
        if (parameterListToProcess.All(x => x is null))
        {
            return;
        }
        
        CreateNewFunctionOverload(csFunction, command, parameterListToProcess, false);


        if (parameterListToProcess.Any(x => x is not null && x.VkParameter.Kind == VulkanCommandParameterKind.Length && x.RefKind == CSharpRefKind.Ref))
        {
            CreateNewFunctionOverload(csFunction, command, parameterListToProcess, true);
        }

    }

    /// <summary>
    /// Creates the comment of an overload from the comment of the function, without the parameters that the overload doesn't have.
    /// </summary>
    private static CSharpFullComment CreateOverloadComment(CSharpMethod csFunction, CSharpMethod newMethod, ParamToProcess?[] paramsToProcess)
    {
        var newParameterNames = newMethod.Parameters.Select(x => x.Name).ToHashSet();

        // What to write instead of a reference to a removed parameter: a length is the length of its span
        var removedParameters = new Dictionary<string, string>();
        for (var i = 0; i < csFunction.Parameters.Count; i++)
        {
            var name = csFunction.Parameters[i].Name;
            if (!newParameterNames.Contains(name))
            {
                var spanName = paramsToProcess[i]?.SupportedArrayParameters?.Select(x => csFunction.Parameters[x].Name).FirstOrDefault(newParameterNames.Contains);
                removedParameters.Add(name, spanName is null ? name : $"{spanName}.Length");
            }
        }

        var fullComment = (CSharpFullComment?)csFunction.Comment?.Clone() ?? new CSharpFullComment();
        fullComment.Children.RemoveAll(x => x is CSharpParamComment paramComment && removedParameters.ContainsKey(paramComment.Name));
        ReplaceReferences(fullComment);
        return fullComment;

        void ReplaceReferences(CSharpComment comment)
        {
            for (var i = 0; i < comment.Children.Count; i++)
            {
                var child = comment.Children[i];
                if (child is CSharpXmlComment { TagName: "paramref" } paramRef && removedParameters.TryGetValue(paramRef.Attributes[0].Value, out var replacement))
                {
                    comment.Children[i] = new CSharpXmlComment("c") { IsInline = true, Children = { new CSharpTextComment(replacement) } };
                }
                else
                {
                    ReplaceReferences(child);
                }
            }
        }
    }

    private static void RemoveReturnCodes(CSharpComment comment, params string[] codes)
    {
        comment.Children.RemoveAll(x => x is CSharpXmlComment { TagName: "item" } && codes.Contains(GetText(x)));
        foreach (var child in comment.Children)
        {
            RemoveReturnCodes(child, codes);
        }

        static string GetText(CSharpComment comment) => comment is CSharpTextComment textComment ? textComment.Text : string.Concat(comment.Children.Select(GetText));
    }

    private void CreateNewFunctionOverload(CSharpMethod csFunction, VulkanCommand command, ParamToProcess?[] paramsToProcess, bool makeLengthOut)
    {
        var cppFunction = (CppFunction)csFunction.CppElement!;
        var pfn = _structFunctionPointers[cppFunction.Name];
        bool isExtensionFunction = IsFunctionPointerStruct(cppFunction);
        var parent = (ICSharpContainer)csFunction.Parent!;

        // Create the new method
        var newMethod = csFunction.Clone();
        if (isExtensionFunction)
        {
            newMethod.Name = "Invoke";
            newMethod.Modifiers &= ~CSharpModifiers.Static;
        }

        newMethod.Parent = null;

        // Remove the partial attribute as we are giving it a body
        newMethod.Modifiers &= ~CSharpModifiers.Partial;
        // We remove all attributes as we are calling to call the interop method from the body
        newMethod.Attributes.Clear();
        ApplyApiVersion(newMethod);

        // We go down from the last parameter to the first one to replace the array parameters with Span
        for (var index = paramsToProcess.Length - 1; index >= 0; index--)
        {
            var paramToProcess = paramsToProcess[index];
            if (paramToProcess == null)
            {
                continue;
            }

            // command.Parameters[index]

            var vkParameter = command.Parameters[index];
            if (vkParameter.Kind == VulkanCommandParameterKind.Array)
            {
                // The array is optional, so we need to remove the array from the parameters
                if (makeLengthOut && command.Parameters[vkParameter.LengthParameterIndex].Optional != VulkanCommandOptional.None && paramsToProcess[vkParameter.LengthParameterIndex]!.RefKind == CSharpRefKind.Ref)
                {
                    newMethod.Parameters.RemoveAt(index);
                }
                else
                {
                    // Convert this array parameter to Span
                    var arrayElementType = paramToProcess.ElementType;
                    var spanParameterType = paramToProcess.IsConst ? new CSharpGenericTypeReference("ReadOnlySpan", [arrayElementType]) : new CSharpGenericTypeReference("Span", [arrayElementType]);
                    newMethod.Parameters[index].ParameterType = spanParameterType;
                }
            }
            else if (vkParameter.Kind == VulkanCommandParameterKind.Length)
            {
                // Previously with `&& vkParameter.Optional != VulkanCommandOptional.None` but not sure it's relevant
                if (makeLengthOut && paramToProcess.RefKind == CSharpRefKind.Ref)
                {
                    // Convert this parameter to out
                    var refType = new CSharpRefType(CSharpRefKind.Out, paramToProcess.ElementType);
                    newMethod.Parameters[index].ParameterType = refType;
                }
                else if (paramToProcess.SupportedArrayParameters != null)
                {
                    // Length parameters are removed if they are used by an array parameter that will be converted to Span
                    newMethod.Parameters.RemoveAt(index);
                }
            }
            else if (vkParameter.Kind == VulkanCommandParameterKind.NullTerminated)
            {
                // Convert this parameter to string
                newMethod.Parameters[index].ParameterType = new CSharpGenericTypeReference("ReadOnlySpan", [CSharpPrimitiveType.Char()]);
            }
            else if (paramToProcess.RefKind != CSharpRefKind.None)
            {
                // Convert this parameter to ref/in
                var refType = new CSharpRefType(paramToProcess.RefKind, paramToProcess.ElementType);
                newMethod.Parameters[index].ParameterType = refType;
            }
            else
            {
                // TODO? Check what is left here?
            }
        }

        // A deferred operation can access its arguments after the call, while this overload pins them only during the call
        var deferredOperationParameter = csFunction.Parameters.FirstOrDefault(x => x.ParameterType is CSharpStruct { Name: "VkDeferredOperationKHR" });
        var pinnedParameterNames = newMethod.Parameters.Where(x => x.ParameterType is CSharpRefType or CSharpGenericTypeReference).Select(x => x.Name).ToList();

        var fullComment = CreateOverloadComment(csFunction, newMethod, paramsToProcess);
        newMethod.Comment = fullComment;

        // Some commands have the parameter but don't support a deferred operation, even with pointers
        var isDeferralSupported = command.ReturnSuccessCodes?.Contains("VK_OPERATION_DEFERRED_KHR") == true;

        if (deferredOperationParameter is not null)
        {
            // The operation can't be deferred with this overload
            var deferredOperationComment = fullComment.Children.OfType<CSharpParamComment>().First(x => x.Name == deferredOperationParameter.Name);
            deferredOperationComment.Children.Clear();
            deferredOperationComment.Children.AddRange(
            [
                new CSharpTextComment("Must be null ("),
                new CSharpXmlComment("c") { IsInline = true, Children = { new CSharpTextComment("default") } },
                new CSharpTextComment(isDeferralSupported ? "): this overload doesn't support deferring the command." : "): Vulkan doesn't support deferring this command.")
            ]);
            RemoveReturnCodes(fullComment, "VK_OPERATION_DEFERRED_KHR", "VK_OPERATION_NOT_DEFERRED_KHR");

            var exceptionComment = new CSharpXmlComment("exception")
            {
                Attributes = { new CSharpXmlAttribute("cref", "ArgumentException") },
                Children =
                {
                    new CSharpXmlComment("paramref") { IsInline = true, IsSelfClosing = true, Attributes = { new CSharpXmlAttribute("name", deferredOperationParameter.Name) } },
                    new CSharpTextComment(isDeferralSupported
                        ? " is not null. This overload pins its arguments only during the call: use the overload with pointers, with memory that stays pinned until the operation completes."
                        : " is not null. Vulkan requires it to be null for this command.")
                }
            };
            var remarksIndex = fullComment.Children.FindIndex(x => x is CSharpXmlComment { TagName: "remarks" });
            fullComment.Children.Insert(remarksIndex < 0 ? fullComment.Children.Count : remarksIndex, exceptionComment);
        }

        newMethod.Body = (writer, _) =>
        {
            if (deferredOperationParameter is not null)
            {
                var message = isDeferralSupported
                    ? $"The memory of {string.Join(" and ", pinnedParameterNames.Select(x => $"'{x}'"))} is pinned only during this call, but a deferred operation can access it until it completes. Use the overload of {pfn.Name}.Invoke with pointers, with memory that stays pinned until the operation completes."
                    : $"Vulkan requires '{deferredOperationParameter.Name}' to be null for {cppFunction.Name}.";
                writer.WriteLine($"if ({deferredOperationParameter.Name} != default)");
                writer.OpenBraceBlock();
                writer.WriteLine($"throw new ArgumentException(\"{message}\", nameof({deferredOperationParameter.Name}));");
                writer.CloseBraceBlock();
            }

            bool hasReturnType = newMethod.ReturnType is not CSharpPrimitiveType primitiveType || primitiveType.Kind != CSharpPrimitiveKind.Void;
            bool hasStrings = false;

            // Write local variables for each parameter that is required locally (string, length by ref...)
            for (var paramIndex = 0; paramIndex < paramsToProcess.Length; paramIndex++)
            {
                var paramToProcess = paramsToProcess[paramIndex];
                if (paramToProcess == null)
                {
                    continue;
                }

                var csParameter = csFunction.Parameters[paramIndex];
                var cppParameter = cppFunction.Parameters[paramIndex];
                var vkParameter = command.Parameters[paramIndex];

                if (vkParameter.Kind == VulkanCommandParameterKind.NullTerminated)
                {
                    writer.WriteLine($"byte* {paramToProcess.LocalVariableName!} = default;");
                    writer.WriteLine($"global::XenoAtom.Interop.Utf8CustomMarshaller.ManagedToUnmanagedIn {paramToProcess.LocalVariableName!}__marshaller = new();");
                    hasStrings = true;
                }
                else if (vkParameter.Kind == VulkanCommandParameterKind.Length)
                {
                    // Previously `&& vkParameter.Optional != VulkanCommandOptional.None` but not relevant I think
                    if (makeLengthOut && paramToProcess.RefKind == CSharpRefKind.Ref)
                    {
                        // If the overload keeps the span of this length, the native code expects its capacity as an input
                        var csArrayParameter = newMethod.Parameters.FirstOrDefault(x => x.ParameterType is CSharpGenericTypeReference && paramToProcess.SupportedArrayParameters?.Any(i => csFunction.Parameters[i].Name == x.Name) == true);
                        if (csArrayParameter is null)
                        {
                            writer.WriteLine($"{csParameter.Name} = default;");
                        }
                        else
                        {
                            writer.Write($"{csParameter.Name} = checked((");
                            paramToProcess.ElementType.DumpReferenceTo(writer);
                            writer.WriteLine($"){csArrayParameter.Name}.Length);");
                        }
                    }
                    else
                    {
                        var supportedArrays = paramToProcess.SupportedArrayParameters!;
                        var firstArrayParameterIndex = supportedArrays[0];
                        var csArrayParameter = csFunction.Parameters[firstArrayParameterIndex];
                        var firstIsOptional = command.Parameters[firstArrayParameterIndex].Optional == VulkanCommandOptional.True;

                        if (supportedArrays.Count > 1 && firstIsOptional)
                        {
                            // When multiple optional arrays share a single count, derive the count from the first non-empty span.
                            var countExpr = "0";
                            for (int a = supportedArrays.Count - 1; a >= 0; a--)
                            {
                                var arrName = csFunction.Parameters[supportedArrays[a]].Name;
                                countExpr = a == supportedArrays.Count - 1
                                    ? $"!{arrName}.IsEmpty ? {arrName}.Length : 0"
                                    : $"!{arrName}.IsEmpty ? {arrName}.Length : ({countExpr})";
                            }

                            paramToProcess.ElementType.DumpReferenceTo(writer);
                            writer.Write($" {paramToProcess.LocalVariableName} = checked((");
                            paramToProcess.ElementType.DumpReferenceTo(writer);
                            writer.WriteLine($")({countExpr}));");
                        }
                        else
                        {
                            paramToProcess.ElementType.DumpReferenceTo(writer);
                            writer.Write($" {paramToProcess.LocalVariableName} = checked((");
                            paramToProcess.ElementType.DumpReferenceTo(writer);
                            writer.WriteLine($"){csArrayParameter.Name}.Length);");
                        }

                        // Validate every other array parameter sharing this count before entering native code.
                        if (supportedArrays.Count > 1)
                        {
                            for (int a = 0; a < supportedArrays.Count; a++)
                            {
                                var arrIndex = supportedArrays[a];
                                if (a == 0 && !firstIsOptional)
                                {
                                    continue;
                                }

                                var arrParam = csFunction.Parameters[arrIndex];
                                var arrIsOptional = command.Parameters[arrIndex].Optional == VulkanCommandOptional.True;
                                if (arrIsOptional)
                                {
                                    writer.WriteLine($"if (!{arrParam.Name}.IsEmpty && {arrParam.Name}.Length != (int){paramToProcess.LocalVariableName})");
                                }
                                else
                                {
                                    writer.WriteLine($"if ({arrParam.Name}.Length != (int){paramToProcess.LocalVariableName})");
                                }

                                writer.OpenBraceBlock();
                                writer.WriteLine($"throw new ArgumentException($\"The length of '{arrParam.Name}' ({{{arrParam.Name}.Length}}) must match the expected count ({{{paramToProcess.LocalVariableName}}}).\", nameof({arrParam.Name}));");
                                writer.CloseBraceBlock();
                            }
                        }
                    }
                }
            }

            // Write all fixed statements required by spans and by ref
            for (var paramIndex = 0; paramIndex < paramsToProcess.Length; paramIndex++)
            {
                var paramToProcess = paramsToProcess[paramIndex];
                if (paramToProcess == null)
                {
                    continue;
                }

                var csParameter = csFunction.Parameters[paramIndex];
                var cppParameter = cppFunction.Parameters[paramIndex];
                var vkParameter = command.Parameters[paramIndex];

                if (vkParameter.Kind == VulkanCommandParameterKind.Array)
                {
                    if (!makeLengthOut || !paramToProcess.IsArrayOptional)
                    {
                        writer.Write("fixed (");
                        paramToProcess.ElementType.DumpReferenceTo(writer);
                        writer.WriteLine($"* {paramToProcess.LocalVariableName} = {csParameter.Name})");
                    }
                }
                else if (vkParameter.Kind == VulkanCommandParameterKind.Standard && paramToProcess.RefKind != CSharpRefKind.None)
                {
                    writer.Write("fixed (");
                    paramToProcess.ElementType.DumpReferenceTo(writer);
                    writer.WriteLine($"* {paramToProcess.LocalVariableName} = &{csParameter.Name})");
                }
                else if (makeLengthOut && vkParameter.Kind == VulkanCommandParameterKind.Length && paramToProcess.RefKind == CSharpRefKind.Ref)
                {
                    writer.Write("fixed (");
                    paramToProcess.ElementType.DumpReferenceTo(writer);
                    writer.WriteLine($"* {paramToProcess.LocalVariableName} = &{csParameter.Name})");
                }
            }

            if (hasStrings)
            {
                writer.WriteLine("try");
                writer.OpenBraceBlock();

                // Write local variables for each parameter that is required locally (string, length by ref...)
                for (var paramIndex = 0; paramIndex < paramsToProcess.Length; paramIndex++)
                {
                    var paramToProcess = paramsToProcess[paramIndex];
                    if (paramToProcess == null)
                    {
                        continue;
                    }

                    var csParameter = csFunction.Parameters[paramIndex];
                    var vkParameter = command.Parameters[paramIndex];

                    if (vkParameter.Kind == VulkanCommandParameterKind.NullTerminated)
                    {
                       writer.WriteLine($"{paramToProcess.LocalVariableName}__marshaller.FromManaged({csParameter.Name}, stackalloc byte[global::XenoAtom.Interop.Utf8CustomMarshaller.ManagedToUnmanagedIn.BufferSize]);");
                       writer.WriteLine($"{paramToProcess.LocalVariableName} = {paramToProcess.LocalVariableName}__marshaller.ToUnmanaged();");
                    }
                }
            }

            if (hasReturnType)
            {
                writer.Write("return ");
            }

            writer.Write(isExtensionFunction ? "this.Invoke" : csFunction.Name);
            writer.Write("(");
            for (var i = 0; i < csFunction.Parameters.Count; i++)
            {
                if (i > 0)
                {
                    writer.Write(", ");
                }

                var paramToProcess = paramsToProcess[i];
                var csParameter = csFunction.Parameters[i];
                var vkParameter = command.Parameters[i];

                if (paramToProcess == null || paramToProcess.LocalVariableName is null)
                {
                    writer.Write(csParameter.Name);
                }
                else if (paramToProcess.LocalVariableName != null)
                {
                    // TODO: handle address to local length variable
                    if (vkParameter.Kind == VulkanCommandParameterKind.Length && paramToProcess.RefKind == CSharpRefKind.Ref)
                    {
                        writer.Write(makeLengthOut ? $"{paramToProcess.LocalVariableName}" : $"&{paramToProcess.LocalVariableName}");
                    }
                    else
                    {
                        if (makeLengthOut && paramToProcess.IsArrayOptional)
                        {
                            writer.Write("default");
                        }
                        else
                        {
                            writer.Write(paramToProcess.LocalVariableName);
                        }
                    }
                }
            }
            writer.WriteLine(");");

            if (hasStrings)
            {
                writer.CloseBraceBlock();
                writer.WriteLine("finally");
                writer.OpenBraceBlock();

                // Write local variables for each parameter that is required locally (string, length by ref...)
                for (var paramIndex = 0; paramIndex < paramsToProcess.Length; paramIndex++)
                {
                    var paramToProcess = paramsToProcess[paramIndex];
                    if (paramToProcess == null)
                    {
                        continue;
                    }

                    var vkParameter = command.Parameters[paramIndex];

                    if (vkParameter.Kind == VulkanCommandParameterKind.NullTerminated)
                    {
                        writer.WriteLine($"{paramToProcess.LocalVariableName}__marshaller.Free();");
                    }
                }

                writer.CloseBraceBlock();
            }
        };

        if (isExtensionFunction)
        {
            // If it is an extension function, add it to the extension function pointer
            pfn.Members.Add(newMethod);
        }
        else
        {
            // Insert the overload after the original function
            parent.Members.Insert(parent.Members.IndexOf(csFunction) + 1, newMethod);
        }
    }

    private static string GetLocalVariableFromParameter(string parameterName) => $"__{parameterName}_local";
    
    /// <summary>
    /// This class is used to identify parameters that we want to process to create new overloads:
    /// - Ref parameters
    /// - Length/Array parameters to convert to Span
    /// - Null terminated strings
    /// </summary>
    /// <param name="Index"></param>
    private class ParamToProcess(int Index)
    {
        public required VulkanCommandParameter VkParameter { get; init; }

        public CSharpRefKind RefKind { get; init; }

        public bool IsConst { get; init; }

        public bool IsArrayOptional { get; set; }

        public required CSharpType ElementType { get; init; }

        public List<int>? SupportedArrayParameters { get; set; }

        public required string? LocalVariableName { get; init; }
    }

    private ParamToProcess?[] GetParamToProcessArray(CSharpMethod csFunction, VulkanCommand command, CppFunction cppFunction, List<int> optionalParameters)
    {
        var paramsToProcess = new ParamToProcess?[cppFunction.Parameters.Count];
        for (var i = 0; i < cppFunction.Parameters.Count; i++)
        {
            var cppParameter = cppFunction.Parameters[i];
            var csParameter = csFunction.Parameters[i];
            var vkParameter = command.Parameters[i];

            CSharpType elementType = csParameter.ParameterType!;

            bool isPointerType = false;
            if (elementType is CSharpPointerType lengthPointerType)
            {
                isPointerType = true;
                elementType = lengthPointerType.ElementType;
            }

            cppParameter.Type.TryGetElementTypeFromPointer(out var isConst, out var _);

            ParamToProcess? paramToProcess = null;
            if (vkParameter.Kind == VulkanCommandParameterKind.Length)
            {
                var refKind = isPointerType ? CSharpRefKind.Ref : CSharpRefKind.None;
                paramToProcess = new ParamToProcess(i)
                {
                    VkParameter = vkParameter,
                    RefKind = refKind,
                    ElementType = elementType,
                    LocalVariableName = GetLocalVariableFromParameter(cppParameter.Name),
                };
            }
            else if (vkParameter.Kind == VulkanCommandParameterKind.NullTerminated)
            {
                if (cppParameter.Type.TryGetElementTypeFromPointer(out var isConstString, out var _) && isConstString)
                {
                    paramToProcess = new ParamToProcess(i)
                    {
                        VkParameter = vkParameter,
                        ElementType = elementType, // ElementType is not used for strings
                        LocalVariableName = GetLocalVariableFromParameter(cppParameter.Name),
                    };
                }
            }
            else if (vkParameter.Kind == VulkanCommandParameterKind.Array)
            {
                if (IsValidPointerTypeToProcess(cppParameter.Type) && IsValidPointerTypeForSpan(cppParameter.Type) && isPointerType && vkParameter.LengthParameterIndex >= 0)
                {
                    paramToProcess = new ParamToProcess(i)
                    {
                        VkParameter = vkParameter,
                        IsConst = isConst,
                        ElementType = elementType,
                        LocalVariableName = GetLocalVariableFromParameter(cppParameter.Name),
                        IsArrayOptional = command.Parameters[vkParameter.LengthParameterIndex].Optional != VulkanCommandOptional.None && paramsToProcess[vkParameter.LengthParameterIndex]!.RefKind == CSharpRefKind.Ref,
                    };
                }
            }
            else if (IsValidPointerTypeToProcess(cppParameter.Type, out var pointerElementType) && isPointerType)
            {
                if (vkParameter.Optional == VulkanCommandOptional.None)
                {
                    var refKind = isConst ? CSharpRefKind.In : CSharpRefKind.Out;
                    // Structures that have a sType field are always passed by ref as they need to be initialized before calling the function
                    if (!isConst && pointerElementType is CppClass cppClass && cppClass.Fields.Any(f => f.Name == "sType"))
                    {
                        refKind = CSharpRefKind.Ref;
                    }

                    paramToProcess = new ParamToProcess(i)
                    {
                        VkParameter = vkParameter,
                        RefKind = refKind,
                        ElementType = elementType,
                        LocalVariableName = GetLocalVariableFromParameter(cppParameter.Name),
                    };
                }
            }
            else if (vkParameter.Optional == VulkanCommandOptional.True)
            {
                optionalParameters.Add(i);
            }

            paramsToProcess[i] = paramToProcess;
        }

        for (var i = 0; i < command.Parameters.Count; i++)
        {
            var parameter = command.Parameters[i];
            if (parameter.Kind == VulkanCommandParameterKind.Array && paramsToProcess[i] != null)
            {
                var lengthParamToProcess = paramsToProcess[parameter.LengthParameterIndex]!;
                // Tag the length parameter as used by an array parameter that will be converted to Span
                lengthParamToProcess.SupportedArrayParameters ??= [];
                lengthParamToProcess.SupportedArrayParameters!.Add(i);
            }
        }

        for (var i = 0; i < paramsToProcess.Length; i++)
        {
            var paramToProcess = paramsToProcess[i];
            if (paramToProcess == null)
            {
                continue;
            }

            // If there is a length parameter, but it is not used, we don't process this parameter
            var parameter = command.Parameters[i];
            if (parameter.Kind == VulkanCommandParameterKind.Length && paramToProcess.SupportedArrayParameters is null)
            {
                paramsToProcess[i] = null;
            }
        }

        return paramsToProcess;
    }

    private void ApplyDocumentation(CSharpElement element)
    {
        var commentable = (ICSharpWithComment)element;
        
        List<CSharpComment>? additionalComments = null;
        CSharpComment? description = null;

        if (element is CSharpMethod csMethod && csMethod.CppElement is CppFunction cppFunction)
        {
            if (_docDefinitions.TryGetValue(VulkanDocTypeKind.Function, out var definitions) && definitions.TryGetValue(cppFunction.Name, out var definition))
            {
                description = definition.Description;

                // definition.Description;
                foreach (var docParameter in definition.Parameters)
                {
                    var xmlParamDoc = new CSharpParamComment(docParameter.Name)
                    {
                        Children =
                        {
                            docParameter.Description
                        }
                    };
                    additionalComments ??= [];
                    additionalComments.Add(xmlParamDoc);
                }

                if (definition.Return != null)
                {
                    additionalComments ??= [];
                    additionalComments.Add(definition.Return);
                }
            }
        }
        else if (element is CSharpEnum csEnum && element.CppElement is ICppMember cppEnum)
        {
            var cppEnumName = cppEnum.Name;
            if (csEnum.IsFlags)
            {
                cppEnumName = csEnum.Name.Replace("Flags", "FlagBits");
            }

            if (_docDefinitions.TryGetValue(VulkanDocTypeKind.Enum, out var definitions) && definitions.TryGetValue(cppEnumName, out var definition))
            {
                description = definition.Description;

                var enumItems = csEnum.Members.OfType<CSharpEnumItem>().ToList();
                foreach (var docParameter in definition.Parameters)
                {
                    var enumItem = enumItems.FirstOrDefault(f => f.Name == docParameter.Name);
                    if (enumItem != null)
                    {
                        enumItem.Comment = new CSharpFullComment()
                        {
                            Children =
                            {
                                new CSharpXmlComment("summary")
                                {
                                    Children =
                                    {
                                        docParameter.Description
                                    }
                                }
                            }
                        };
                    }
                }
            }
        }
        else if (element is CSharpStruct csStruct && element.CppElement is CppClass cppStruct)
        {
            if (_docDefinitions.TryGetValue(VulkanDocTypeKind.Struct, out var definitions) && definitions.TryGetValue(cppStruct.Name, out var definition))
            {
                description = definition.Description;

                var fields = csStruct.Members.OfType<CSharpField>().ToList();
                foreach (var docParameter in definition.Parameters)
                {
                    var field = fields.FirstOrDefault(f => f.Name == docParameter.Name);
                    if (field != null)
                    {
                        field.Comment = new CSharpFullComment()
                        {
                            Children =
                            {
                                new CSharpXmlComment("summary")
                                {
                                    Children =
                                    {
                                        docParameter.Description
                                    }
                                }
                            }
                        };
                    }
                }
            }
        }

        if (description != null)
        {
            var fullComment = new CSharpFullComment()
            {
                Children =
                {
                    new CSharpXmlComment("summary")
                    {
                        Children =
                        {
                            description
                        }
                    }
                }
            };

            if (additionalComments != null)
            {
                foreach (var additionalComment in additionalComments)
                {
                    fullComment.Children.Add(additionalComment);
                }
            }

            commentable.Comment = fullComment;
        }
    }

    private bool TryGetVulkanCommand(string name, [NotNullWhen(true)] out VulkanCommand? command)
    {
        if (_functionRegistry.TryGetValue(name, out command))
        {
            if (command.Alias != null)
            {
                command = _functionRegistry[command.Alias];
            }

            return true;
        }

        return false;
    }
  
    protected override IEnumerable<CppFunction> GetAdditionalExportedCppFunctions() => _extensionFunctions;

    protected override string GetNativeVersionMarkdown() =>
        """
        The Vulkan loader is `vulkan-1.dll` on Windows, and `libvulkan.so.1` or `libvulkan.so` on Linux.

        To ship Vulkan on macOS without requiring the Vulkan SDK, add [XenoAtom.Interop.moltenvk](https://www.nuget.org/packages/XenoAtom.Interop.moltenvk) to your application. The two packages are independent.

        On macOS, the binding tries the following libraries in order. For each Vulkan loader it tries `libvulkan.1.dylib` first, then `libvulkan.dylib`.

        1. The Vulkan loader in the native library folders of the application’s packages, the application folder or the binding assembly folder.
        2. The loader in `$VULKAN_SDK/lib` if `VULKAN_SDK` is an absolute path. This keeps validation layers and other drivers available during development.
        3. `libMoltenVK.dylib` in the same application folders as in step 1.
        4. The loader in the system search path, then `/usr/local/lib`, then `/opt/homebrew/lib`.

        To override the search, set `vulkan.VulkanDllImporterResolver` before the first call. The resolver runs first on every platform.

        ```csharp
        var library = NativeLibrary.Load("/path/to/libvulkan.1.dylib");
        vulkan.VulkanDllImporterResolver = (libraryName, assembly, searchPath) => library;
        ```
        """;

    private void LoadVulkanRegistry(string registryPath)
    {
        var doc = XDocument.Load(registryPath);
        var registry = doc.Element("registry")!;
        LoadApiVersionsAndExtensionsFromRegistry(registry);
        LoadCommandParameterFromRegistry(registry);
        LoadStructureTypesFromRegistry(registry);
        LoadEquivalentFlagsFromRegistry(registry);
    }

    private void LoadEquivalentFlagsFromRegistry(XElement registry)
    {
        foreach (var equivalent in registry.Elements("sync").Elements().Elements("syncequivalent"))
        {
            var flags = equivalent.Attribute("stage") ?? equivalent.Attribute("access");
            _equivalentFlags[equivalent.Parent!.Attribute("name")!.Value] = flags!.Value.Split(',');
        }
    }

    /// <summary>
    /// Checks if an element of the registry applies to the Vulkan API. Its optional `api` attribute is a comma-separated
    /// list (e.g. `vulkan,vulkanbase` or `vulkansc`), an element without it applies to all APIs.
    /// </summary>
    private static bool IsForVulkanApi(XElement element)
    {
        var api = element.Attribute("api")?.Value;
        return api is null || api.Split(',').Contains("vulkan");
    }

    private void AddVulkanVersionAndExtensionInfoToCSharpElement(CSharpElement element)
    {
        var cppElement = (ICppMember)element.CppElement!;
        var csElementComments = (ICSharpWithComment)element;

        // The registry has 2 types for the flags (e.g. VkAccessFlagBits and VkAccessFlags), generated as a single enum
        string[] names = element is CSharpEnum { IsFlags: true } csEnum
            ? [cppElement.Name, csEnum.Name, csEnum.Name.Replace("Flags", "FlagBits", StringComparison.Ordinal)]
            : [cppElement.Name];
        var infos = names.Distinct().Select(x => _vulkanElementInfos.GetValueOrDefault(x)).OfType<VulkanElementInfo>().ToList();
        if (infos.Count > 0)
        {
            var apiVersion = infos.Select(x => x.ApiVersion).FirstOrDefault(x => x != null);
            var extensions = infos.SelectMany(x => x.Extensions).Distinct().ToList();

            var fullComment = csElementComments.Comment as CSharpFullComment;
            if (fullComment == null)
            {
                fullComment = new CSharpFullComment();
                csElementComments.Comment = fullComment;
            }

            var remarks = (CSharpXmlComment?)fullComment.Children.FirstOrDefault(x => x is CSharpXmlComment xmlComment && xmlComment.TagName == "remarks");
            if (remarks == null)
            {
                remarks = new CSharpXmlComment("remarks");
                fullComment.Children.Add(remarks);
            }

            if (apiVersion != null)
            {
                remarks.Children.Add(new CSharpXmlComment("para")
                {
                    IsInline = true,
                    Children =
                    {
                        new CSharpTextComment($"API Version: {apiVersion}")
                    }
                });
            }

            if (extensions.Count > 0)
            {
                remarks.Children.Add(new CSharpXmlComment("para")
                {
                    IsInline = true,
                    Children =
                    {
                        new CSharpTextComment($"{(extensions.Count == 1 ? "Extension" : "Extensions")}: {string.Join(", ", extensions)}")
                    }
                });
            }
        }
    }
    
    private void LoadApiVersionsAndExtensionsFromRegistry(XElement registry)
    {
        // Only the `require` elements introduce types and commands: the `deprecate` and `remove` elements are listing
        // the ones introduced by an earlier version or by another extension
        var features = registry.Elements("feature");
        foreach (var feature in features)
        {
            var version = feature.Attribute("number")!.Value!;
            if (!IsForVulkanApi(feature))
            {
                continue;
            }

            _generatedVersionsAndExtensions.Add(feature.Attribute("name")!.Value);

            foreach (var type in feature.Elements("require").Elements("type"))
            {
                var name = type.Attribute("name")!.Value!;
                var info = GetOrCreateVulkanElementInfo(name);
                info.ApiVersion = version;
            }

            foreach (var command in feature.Elements("require").Elements("command"))
            {
                var name = command.Attribute("name")!.Value!;
                var info = GetOrCreateVulkanElementInfo(name);
                info.ApiVersion = version;
                if (GlobalCommands.Contains(name))
                {
                    info.ExtensionKind = VulkanExtensionKind.Global;
                }
            }
        }

        var platformDefines = registry.Elements("platforms").Elements("platform").ToDictionary(x => x.Attribute("name")!.Value, x => x.Attribute("protect")!.Value);

        var extensions = registry.Elements("extensions").FirstOrDefault();
        if (extensions != null)
        {
            foreach (var extension in extensions.Elements("extension"))
            {
                var extensionName = extension.Attribute("name")!.Value!;
                VulkanExtensionKind extensionKind = VulkanExtensionKind.Unknown;
                var extensionTypeAttr = extension.Attribute("type");
                if (extensionTypeAttr is not null)
                {
                    extensionKind = extensionTypeAttr.Value switch
                    {
                        "device" => VulkanExtensionKind.Device,
                        "instance" => VulkanExtensionKind.Instance,
                        _ => throw new InvalidOperationException($"The extension type {extensionTypeAttr.Value} is not supported")
                    };
                }

                var supportedApis = extension.Attribute("supported")!.Value!;
                if (!supportedApis.Split(",").Contains("vulkan"))
                {
                    continue;
                }

                var platform = extension.Attribute("platform")?.Value;
                if (platform is null || PlatformDefines.Contains(platformDefines[platform]))
                {
                    _generatedVersionsAndExtensions.Add(extensionName);
                }
                
                foreach (var type in extension.Elements("require").Elements("type"))
                {
                    var name = type.Attribute("name")!.Value!;
                    var info = GetOrCreateVulkanElementInfo(name);
                    info.ExtensionKind = extensionKind;
                    info.AddExtension(extensionName);
                }

                foreach (var command in extension.Elements("require").Elements("command"))
                {
                    var name = command.Attribute("name")!.Value!;
                    var info = GetOrCreateVulkanElementInfo(name);

                    info.ExtensionKind = extensionKind;
                    info.AddExtension(extensionName);
                }
            }
        }

        VulkanElementInfo GetOrCreateVulkanElementInfo(string name)
        {
            if (_vulkanElementInfos.TryGetValue(name, out var info))
            {
                return info;
            }
            info = new VulkanElementInfo();
            _vulkanElementInfos.Add(name, info);
            return info;
        }
    }


    private void LoadCommandParameterFromRegistry(XElement registry)
    {
        var commands = registry.Elements("commands").First();

        int commandCount = 0;
        foreach (var xmlCommand in commands.Elements("command"))
        {
            string name;
            string? alias = xmlCommand.Attribute("alias")?.Value;

            if (alias != null)
            {
                name = xmlCommand.Attribute("name")!.Value;

                if (!_vulkanElementInfos.TryGetValue(name, out var info))
                {
                    throw new InvalidOperationException($"Cannot find Vulkan element info for alias {name}");
                }
                // Add alias information
                if (_vulkanElementInfos.TryGetValue(alias, out var aliasInfo))
                {
                    aliasInfo.ExtensionKind = info.ExtensionKind;
                    foreach (var extensionName in info.Extensions)
                    {
                        aliasInfo.AddExtension(extensionName);
                    }

                    // If the alias has no api version, we use the one from the original extension
                    aliasInfo.ApiVersion ??= info.ApiVersion;
                }

                _functionRegistry.Add(name, new VulkanCommand(name)
                {
                    Alias = alias,
                });
                continue;
            }

            if (!IsForVulkanApi(xmlCommand))
            {
                // Process only vulkan api commands
                continue;
            }

            string? successcodes = xmlCommand.Attribute("successcodes")?.Value;
            string? errorcodes = xmlCommand.Attribute("errorcodes")?.Value;

            var proto = xmlCommand.Element("proto")!;
            name = proto.Element("name")!.Value;
            var parameters = xmlCommand.Elements("param").Where(IsForVulkanApi).ToList();

            var vulcanCommand = new VulkanCommand(name)
            {
                ReturnSuccessCodes = successcodes?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                ReturnErrorCodes = errorcodes?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            };
            for (var parameterIndex = 0; parameterIndex < parameters.Count; parameterIndex++)
            {
                var parameter = parameters[parameterIndex];
                var paramName = parameter.Element("name")!.Value;
                var optionalAttr = parameter.Attribute("optional");
                var paramOptional = optionalAttr?.Value switch
                {
                    "true" or "true,true" or "true,false" => VulkanCommandOptional.True,
                    "false,true" => VulkanCommandOptional.Both,
                    _ => VulkanCommandOptional.None,
                };
                var lenAttr = parameter.Attribute("len");
                int lengthParameterIndex = -1;
                var parameterKind = VulkanCommandParameterKind.Standard;
                if (lenAttr != null)
                {
                    var lenValue = lenAttr.Value;
                    if (lenValue.StartsWith("null-"))
                    {
                        parameterKind = VulkanCommandParameterKind.NullTerminated;
                    }
                    else
                    {
                        parameterKind = VulkanCommandParameterKind.Array; // we still record this to record that a parameter is an array
                        lengthParameterIndex = parameters.FindIndex(element => string.Equals(element.Descendants("name").First().Value, lenValue, StringComparison.Ordinal));
                        if (lengthParameterIndex < 0)
                        {
                            Console.WriteLine($"Warning, special length parameter `{lenValue}` not handled for {name}");
                        }
                        else
                        {
                            var lengthParameter = vulcanCommand.Parameters[lengthParameterIndex];
                            lengthParameter.Kind = VulkanCommandParameterKind.Length;
                            lengthParameter.LinkedArrayParameters ??= [];
                            lengthParameter.LinkedArrayParameters.Add(parameterIndex);
                        }
                    }
                }

                vulcanCommand.Parameters.Add(new VulkanCommandParameter(parameterIndex, paramName, paramOptional, lengthParameterIndex)
                {
                    Kind = parameterKind
                });
            }

            _functionRegistry.Add(name, vulcanCommand);

            //Console.WriteLine($"Function {name} {parameters.Count}");
            commandCount++;
        }

        Console.WriteLine($"Total commands: {commandCount} processed from the registry");
    }

    private void LoadStructureTypesFromRegistry(XElement registry)
    {
        var types = registry.Elements("types").FirstOrDefault();

        if (types != null)
        {
            // Collect default values for struct fields
            foreach (var type in types.Elements("type"))
            {
                if (type.Attribute("category")?.Value != "struct")
                {
                    continue;
                }

                var structName = type.Attribute("name")!.Value;

                foreach (var member in type.Elements("member"))
                {
                    var attr = member.Attribute("values");
                    if (attr != null && attr.Value.StartsWith("VK_"))
                    {
                        if (!_mapStructToFieldsWithDefaultValue.TryGetValue(structName, out var fields))
                        {
                            fields = new();
                            _mapStructToFieldsWithDefaultValue.Add(structName, fields);
                        }

                        var fieldName = member.Element("name")!.Value;
                        fields[fieldName] = attr.Value;
                    }
                }
            }
        }
    }

    [GeneratedRegex(@"^(\d+\.\d+\.\d+)")]
    private static partial Regex ParseVulkanVersion();

    private async Task DownloadAndProcessManPages()
    {
        var package = Apk.GetPackages(ApkManager.DefaultArch)["vulkan-headers"];
        var match = ParseVulkanVersion().Match(package.Version);
        if (!match.Success)
        {
            throw new InvalidOperationException($"Cannot parse Vulkan version from {package.Version}");
        }
        var version = match.Groups[1].Value;

        string vulkanZipName = $"vulkan-{version}.zip";
        var vulkanZipFilePath = Path.Combine(AppContext.BaseDirectory, vulkanZipName);
        if (!File.Exists(vulkanZipFilePath))
        {
            var url = $"https://github.com/KhronosGroup/Vulkan-Docs/archive/refs/tags/v{version}.zip";
            Console.WriteLine($"Downloading Vulkan-Docs v{version} from ");

            using var client = new HttpClient();
            using var response = await client.GetAsync(url);
            await using var fileStream = File.OpenWrite(vulkanZipFilePath);
            await response.Content.CopyToAsync(fileStream);
        }

        Console.WriteLine($"Loading Vulkan-Docs v{version}");
        ProcessVulkanDocsZip(vulkanZipFilePath);
    }

    private void ProcessVulkanDocsZip(string zipFilePath)
    {
        using var zipStream = new ZipArchive(File.OpenRead(zipFilePath));
        var chapters = ReadLines("chapters/").ToDictionary(x => x.Path, x => x.Lines);
        var markup = new VulkanDocMarkup(_generatedVersionsAndExtensions, (path, tag) => GetIncludedDocLines(chapters, path, tag));
        markup.LoadAttributes(ReadLines("config/attribs.adoc").Single().Lines);
        foreach (var lines in chapters.Values.Concat(ReadLines("appendices/").Select(x => x.Lines)))
        {
            markup.LoadTitles(lines);
        }

        foreach (var lines in chapters.Values)
        {
            using var reader = new StringReader(string.Join('\n', markup.Preprocess(lines)));
            ProcessVulkanDoc(reader, markup);
        }

        // The path of a file is relative to the root folder of the archive (e.g. `chapters/features.adoc`). The other folders can have the
        // same files with a placeholder text (e.g. `build_tests/chapters`)
        IEnumerable<(string Path, string[] Lines)> ReadLines(string path)
        {
            foreach (var entry in zipStream.Entries)
            {
                var entryPath = entry.FullName[(entry.FullName.IndexOf('/') + 1)..];
                if (entryPath.StartsWith(path, StringComparison.Ordinal) && entryPath.EndsWith(".adoc", StringComparison.Ordinal))
                {
                    using var reader = new StreamReader(entry.Open());
                    yield return (entryPath, reader.ReadToEnd().ReplaceLineEndings("\n").Split('\n'));
                }
            }
        }
    }

    /// <summary>
    /// Gets the lines of a file included by the documentation:
    /// - The part of a chapter with a tag, shared by several elements (e.g. the members of VkPhysicalDeviceVulkan11Features). A chapter
    ///   without a tag is not included, as each chapter is processed on its own.
    /// - The definitions of the equivalent flags. They are generated from the registry, as the other files not in the documentation, but
    ///   are the only ones used by a description.
    /// </summary>
    private IEnumerable<string> GetIncludedDocLines(Dictionary<string, string[]> chapters, string path, string tag)
    {
        if (tag.Length > 0)
        {
            return GetTaggedLines(chapters[path.Replace("{chapters}", "chapters")], tag);
        }

        return path.Contains("/sync/flagDefinitions/", StringComparison.Ordinal) && _equivalentFlags.TryGetValue(Path.GetFileNameWithoutExtension(path), out var flags)
            ? flags.Select(x => $"  ** ename:{x}")
            : [];
    }

    /// <summary>
    /// Gets the lines between `// tag::name[]` and `// end::name[]`.
    /// </summary>
    private static IEnumerable<string> GetTaggedLines(IEnumerable<string> lines, string tag)
    {
        var isInTag = false;
        foreach (var line in lines)
        {
            if (line.StartsWith($"// tag::{tag}[", StringComparison.Ordinal))
            {
                isInTag = true;
            }
            else if (line.StartsWith($"// end::{tag}[", StringComparison.Ordinal))
            {
                isInTag = false;
            }
            else if (isInTag)
            {
                yield return line;
            }
        }
    }

    // A parameter can have an anchor (e.g. `  * [[limits-maxImageDimension1D]] pname:maxImageDimension1D is ...`), but the ones
    // starting with VUID are the rules of the valid usage. The description of a long name can start on the next line
    [GeneratedRegex(@"^\s+\*\s+(\[\[(?!VUID-)[^\]]+\]\]\s*)?(?<content>(pname|ename):\w+(\[\d+\])?([\s,].*)?)$")]
    private static partial Regex RegexParseParam();

    // The names described by an item, e.g. "pname:width, pname:height and pname:layers define the dimensions of the framebuffer"
    [GeneratedRegex(@"^(?<macro>pname|ename):(?<name>\w+)(\[\d+\])?((,\s+(and\s+)?|\s+and\s+)\k<macro>:(?<name>\w+)(\[\d+\])?(?![\w.:\[-]))*")]
    private static partial Regex RegexParseParamNames();

    [GeneratedRegex(@"^\s+\*\s+\[\[(?!VUID-)[^\]]+\]\]\s*$")]
    private static partial Regex RegexParseAnchorOnly();

    private void ProcessVulkanDoc(StringReader reader, VulkanDocMarkup markup)
    {
        string? line = null;

        var paramDocBuilder = new StringBuilder();

        while ((line = reader.ReadLine()) != null)
        {
            if (!line.StartsWith("[open,", StringComparison.Ordinal))
            {
                continue;
            }

            var desc = line;
            line = reader.ReadLine();
            if (line is null || !line.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            var dict = ParseDesc(desc);
            if (dict.ContainsKey("refpage") && dict.ContainsKey("type"))
            {
                var name = dict["refpage"]!;
                var kind = ParseKindFromType(dict["type"]!);

                if (kind == VulkanDocTypeKind.Unknown)
                {
                    Console.WriteLine($"Doc (unknown kind): {desc}");
                    continue;
                }

                if (!_docDefinitions.TryGetValue(kind, out var definitions))
                {
                    definitions = new VulkanDocDefinitions();
                    _docDefinitions[kind] = definitions;
                }

                if (!definitions.TryGetValue(name, out var definition))
                {
                    definition = new VulkanDocDefinition(name);
                    definitions[name] = definition;
                }

                var isFunction = kind == VulkanDocTypeKind.Function;
                _functionRegistry.TryGetValue(name, out var command);
                definition.Description = markup.ToComment(dict.TryGetValue("desc", out var value) ? value! : string.Empty, isFunction);

                // The following code will try to parse the parameters of the function, like this example:

                // include::{generated}/api/protos/vkCmdClearColorImage.adoc[]
                // 
                //   * pname:commandBuffer is the command buffer into which the command will be
                //     recorded.
                //   * pname:image is the image to be cleared.
                //   * pname:imageLayout specifies the current layout of the image subresource
                //     ranges to be cleared, and must: be
                // ifdef::VK_KHR_shared_presentable_image[]
                //     ename:VK_IMAGE_LAYOUT_SHARED_PRESENT_KHR,
                // endif::VK_KHR_shared_presentable_image[]
                //     ename:VK_IMAGE_LAYOUT_GENERAL or
                //     ename:VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL.
                //   * pname:pColor is a pointer to a slink:VkClearColorValue structure
                //     containing the values that the image subresource ranges will be cleared
                //     to (see <<clears-values>> below).
                //   * pname:rangeCount is the number of image subresource range structures in
                //     pname:pRanges.
                //   * pname:pRanges is a pointer to an array of slink:VkImageSubresourceRange
                //     structures describing a range of mipmap levels, array layers, and
                //     aspects to be cleared, as described in <<resources-image-views,Image
                //     Views>>.
                // 
                // Each specified range in pname:pRanges is cleared to the value specified by
                // pname:pColor.

                var isInParameter = false;
                while ((line = reader.ReadLine()) != null)
                {
                    // End of section
                    if (line.StartsWith("--", StringComparison.Ordinal))
                    {
                        break;
                    }

                    if (string.IsNullOrWhiteSpace(line))
                    {
                        if (isInParameter)
                        {
                            AddVkParameters(command, definition, isFunction);
                        }

                        isInParameter = false;
                        paramDocBuilder.Clear();
                        continue;
                    }

                    // The parameter is on the next line if its anchor is too long
                    if (RegexParseAnchorOnly().IsMatch(line))
                    {
                        line = $"{line} {reader.ReadLine()?.Trim()}";
                    }

                    var match = RegexParseParam().Match(line);
                    if (!match.Success)
                    {
                        if (isInParameter)
                        {
                            VulkanDocMarkup.AppendLine(paramDocBuilder, line);
                        }

                        continue;
                    }

                    if (isInParameter)
                    {
                        AddVkParameters(command, definition, isFunction);
                    }

                    isInParameter = true;
                    paramDocBuilder.Clear();
                    paramDocBuilder.Append(match.Groups["content"].Value);
                }

                if (isInParameter)
                {
                    AddVkParameters(command, definition, isFunction);
                }

                if (isFunction && command != null)
                {
                    if (command.ReturnSuccessCodes != null || command.ReturnErrorCodes != null)
                    {
                        var remarks = new CSharpXmlComment("remarks");

                        AddReturnCodes(remarks, "On success, this command returns: ", command.ReturnSuccessCodes);
                        //AddReturnCodes(remarks, "", command.ReturnSuccessCodes);
                        AddReturnCodes(remarks, "On failure, this command returns: ", command.ReturnErrorCodes);
                        definition.Return = remarks;
                    }
                }
            }
            else
            {
                Console.WriteLine($"Doc (unknown): {desc}");
            }
        }

        void AddVkParameters(VulkanCommand? command, VulkanDocDefinition definition, bool isFunction)
        {
            var text = paramDocBuilder.ToString().Trim();
            var match = RegexParseParamNames().Match(text);
            var names = match.Groups["name"].Captures;

            // The description of one name starts after it (e.g. "pname:flags is reserved"). The sentence is complete if it describes
            // several names, or if it continues with a comma (e.g. "pname:count, if it is not 0, is the number of items")
            var content = text[match.Length..];
            var description = names.Count > 1 || content.StartsWith(',') ? text : content.Trim();

            foreach (Capture name in names)
            {
                // The first description is the definition: the lists after it can name the same element for another purpose
                if (description.Length == 0 || definition.Parameters.Any(x => x.Name == name.Value))
                {
                    continue;
                }

                // The names of an item of a command can be the members of a structure instead of its parameters
                var parameter = command?.Parameters.Find(p => p.Name == name.Value);
                if (names.Count > 1 && command != null && parameter is null)
                {
                    continue;
                }

                var paramDesc = parameter?.Optional == VulkanCommandOptional.True ? VulkanDocMarkup.AppendSentence(description, "This parameter is optional.") : description;
                definition.Parameters.Add(new VulkanDocParameter(name.Value, markup.ToComment(paramDesc, isFunction)));
            }
        }

        void AddReturnCodes(CSharpXmlComment remarks, string context, string[]? codes)
        {
            if (codes is null) return;
            
            var listSuccessCodes = new CSharpXmlComment("list")
            {
                Attributes = { new CSharpXmlAttribute("type", "bullet") },
            };
            remarks.Children.Add(listSuccessCodes);
            
            listSuccessCodes.Children.Add(new CSharpXmlComment("listheader")
            {
                IsInline = true,
                Children =
                {
                    new CSharpXmlComment("description")
                    {
                        IsInline = true,
                        Children =
                        {
                            new CSharpTextComment(context)
                        }
                    }
                }
            });

            foreach (var code in codes)
            {
                listSuccessCodes.Children.Add(new CSharpXmlComment("item")
                {
                    IsInline = true,
                    Children =
                    {
                        new CSharpXmlComment("description")
                        {
                            IsInline = true,
                            Children =
                            {
                                new CSharpXmlComment("c")
                                {
                                    IsInline = true,
                                    Children = { new CSharpTextComment(code) }
                                }
                            }
                        }
                    }
                });
            }
        }
    }

    [GeneratedRegex(@"(?<key>\w+)(='(?<value>(?:\\'|[^'])*)')?")]
    private static partial Regex RegexParseDesc();

    private Dictionary<string, string?> ParseDesc(string desc)
    {
        // [open,refpage='vkGetPhysicalDeviceImageFormatProperties',desc='Lists physical device\'s image format capabilities',type='protos']

        desc = desc.Trim('[', ']');
        var dict = new Dictionary<string, string?>();

        int index = 0;
        while (true)
        {
            var match = RegexParseDesc().Match(desc, index);
            if (!match.Success)
            {
                break;
            }

            var key = match.Groups["key"].Value;
            string? value = null;
            var valueMatch = match.Groups["value"];
            if (valueMatch.Success)
            {
                value = valueMatch.Value;
                value = value.Replace("\\'", "'");
            }
            dict[key] = value;

            index += match.Length;
            if (index >= desc.Length)
            {
                break;
            }

            if (desc[index] == ',')
            {
                index++;
            }
        }

        return dict;
    }

    private static bool IsValidPointerTypeForSpan(CppType type)
    {
        return type is CppPointerType { ElementType: not CppPointerType } pointerType;
    }

    private static bool IsValidPointerTypeToProcess(CppType type, [NotNullWhen(true)] out CppType? elementType)
    {
        elementType = null;
        if (type is CppPointerType pointerType)
        {
            elementType = pointerType.ElementType;

            // void* is not supported
            if (pointerType.ElementType is CppPrimitiveType primitiveType && primitiveType.Kind == CppPrimitiveKind.Void)
            {
                elementType = null;
                return false;
            }
            // const void* is not supported
            else if (pointerType.ElementType is CppQualifiedType qualifiedType)
            {
                elementType = qualifiedType.ElementType;
                if (((elementType is CppPrimitiveType anotherPrimitiveType && anotherPrimitiveType.Kind == CppPrimitiveKind.Void) || (elementType is CppPointerType)))
                {
                    elementType = null;
                    return false;
                }
            }

            // We keep VkAllocationCallbacks* as a pointer
            return true;
            //return elementType is not ICppMember member || member.Name != "VkAllocationCallbacks";
        }

        return false;
    }

    private static bool IsValidPointerTypeToProcess(CppType type) => IsValidPointerTypeToProcess(type, out _);
    
    private class VulkanDocDefinitions() : Dictionary<string, VulkanDocDefinition>(StringComparer.Ordinal);

    private record VulkanDocDefinition(string Name)
    {
        public CSharpComment? Description { get; set; }

        public VulkanDocTypeKind Kind { get; set; }

        public List<VulkanDocParameter> Parameters { get; } = new();

        public CSharpComment? Return { get; set; }
    }

    private record VulkanDocParameter(string Name, CSharpComment Description);

    private enum VulkanDocTypeKind
    {
        Unknown = 0,
        Function,
        Enum,
        Flags,
        Struct,
        Handle,
        FunctionPointer,
    }

    private static VulkanDocTypeKind ParseKindFromType(string type)
    {
        return type switch
        {
            "protos" => VulkanDocTypeKind.Function,
            "enums" => VulkanDocTypeKind.Enum,
            "flags" => VulkanDocTypeKind.Flags,
            "structs" => VulkanDocTypeKind.Struct,
            "handles" => VulkanDocTypeKind.Handle,
            "funcpointers" => VulkanDocTypeKind.FunctionPointer,
            _ => VulkanDocTypeKind.Unknown,
        };
    }

    private record VulkanCommand(string Name)
    {
        public string? Alias { get; init; }

        public List<VulkanCommandParameter> Parameters { get; } = [];

        public string[]? ReturnSuccessCodes { get; init; }

        public string[]? ReturnErrorCodes { get; init; }
    }

    private record VulkanCommandParameter(int Index, string Name, VulkanCommandOptional Optional, int LengthParameterIndex)
    {
        /// <summary>
        /// Gets or sets the kind of this parameter
        /// </summary>
        public VulkanCommandParameterKind Kind { get; set; }

        /// <summary>
        /// If <see cref="M:Kind"/> is <see cref="VulkanCommandParameterKind.Length"/>, this is the list of linked array parameters
        /// </summary>
        public List<int>? LinkedArrayParameters { get; set; }
    }

    private enum VulkanCommandParameterKind
    {
        Standard,
        Length,
        Array,
        NullTerminated,
    }

    private enum VulkanCommandOptional
    {
        None,
        True,
        Both,
    }

    private class CSharpConverterVulkanTypedefFlags : ICSharpConverterPlugin
    {
        private readonly Dictionary<string, CSharpEnum> _flags = new();

        public void Register(CSharpConverter converter, CSharpConverterPipeline pipeline)
        {
            pipeline.Converting.Add(ProcessConverting);
            pipeline.Converted.Add(ProcessConverted);
            pipeline.TypedefConverters.Add(ProcessTypeDef);
        }

        /// <summary>
        /// Declares the 64-bit flags as enums, so that they are converted like the 32-bit flags.
        /// </summary>
        /// <remarks>
        /// An enum is 32-bit in C, so the headers are declaring them with a typedef of VkFlags64 and constants instead:
        /// `typedef VkFlags64 VkAccessFlagBits2; static const VkAccessFlagBits2 VK_ACCESS_2_SHADER_READ_BIT = 0x00000020ULL;`
        /// </remarks>
        private static void ProcessConverting(CSharpConverter converter, CppElement element, CSharpElement context)
        {
            if (element is not CppCompilation cppCompilation)
            {
                return;
            }

            var enums = new Dictionary<string, CppEnum>();
            foreach (var cppField in cppCompilation.Fields)
            {
                if (cppField is not { StorageQualifier: CppStorageQualifier.Static, Type: CppQualifiedType { ElementType: CppTypedef { ElementType: CppTypedef { Name: "VkFlags64" } } cppFlagBits } })
                {
                    continue;
                }

                if (!enums.TryGetValue(cppFlagBits.Name, out var cppEnum))
                {
                    cppEnum = new CppEnum(cppFlagBits.Name)
                    {
                        IntegerType = CppPrimitiveType.UnsignedLongLong,
                        Span = cppFlagBits.Span,
                    };
                    enums.Add(cppEnum.Name, cppEnum);
                    cppCompilation.Enums.Add(cppEnum);
                }

                var value = cppField.InitValue?.Value switch
                {
                    long signedValue => signedValue,
                    ulong unsignedValue => unchecked((long)unsignedValue),
                    _ => throw new InvalidOperationException($"Unexpected value for the constant {cppField}")
                };
                cppEnum.Items.Add(new CppEnumItem(cppField.Name, value) { Span = cppField.Span });
            }
        }

        private void ProcessConverted(CSharpConverter converter, CSharpElement element, CSharpElement context)
        {
            if (element is CSharpEnum cSharpEnum && cSharpEnum.Name.Contains("FlagBits"))
            {
                cSharpEnum.IsFlags = true;
                cSharpEnum.Name = cSharpEnum.Name.Replace("FlagBits", "Flags", StringComparison.Ordinal);
                _flags.Add(cSharpEnum.Name, cSharpEnum);
            }
        }

        private CSharpElement? ProcessTypeDef(CSharpConverter converter, CppTypedef cpptypedef, CSharpElement context)
        {
            // The FlagBits are typedefs only for the 64-bit flags
            return _flags.GetValueOrDefault(cpptypedef.Name.Replace("FlagBits", "Flags", StringComparison.Ordinal));
        }
    }



    private record VulkanElementInfo
    {
        public string? ApiVersion { get; set; }

        public VulkanExtensionKind ExtensionKind { get; set; }

        /// <summary>
        /// Gets the extensions requiring this element, in the order of the registry.
        /// </summary>
        public List<string> Extensions { get; } = new();

        public void AddExtension(string name)
        {
            // An extension can require the same element several times, with different dependencies
            if (!Extensions.Contains(name))
            {
                Extensions.Add(name);
            }
        }
    }

    private enum VulkanExtensionKind
    {
        Unknown = 0,
        Global,
        Instance,
        Device,
    }
}
// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CppAst;
using CppAst.CodeGen.Common;
using CppAst.CodeGen.CSharp;
using Zio.FileSystems;

namespace XenoAtom.Interop.CodeGen;

/// <summary>
/// Base class for a code generator using the CppAst and CppAst.CodeGen library.
/// </summary>
public abstract partial class GeneratorBase
{
    private ApkManager? _apkManager;
    private string? _packageDescriptionMarkdown;

    protected GeneratorBase(LibDescriptor descriptor)
    {
        Descriptor = descriptor;
        RepositoryRootFolder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, $@"..", "..", "..", "..", "..", "..", ".."));
        // This is a protection to make sure that we are in the right folder
        var srcFolder = Path.Combine(RepositoryRootFolder, "src");
        if (!Directory.Exists(srcFolder) || !File.Exists(Path.Combine(srcFolder, "XenoAtom.Interop.slnx")))
        {
            throw new DirectoryNotFoundException($"The source folder `{srcFolder}` doesn't exist");
        }
        GitHubWorkflowsFolder = Path.Combine(RepositoryRootFolder, ".github", "workflows");
        if (!Directory.Exists(GitHubWorkflowsFolder))
        {
            throw new DirectoryNotFoundException($"The GitHub workflows folder `{GitHubWorkflowsFolder}` doesn't exist");
        }

        TemplateFolder = Path.Combine(srcFolder, "codegen", "XenoAtom.Interop.CodeGen", "Templates");
        if (!Directory.Exists(TemplateFolder))
        {
            throw new DirectoryNotFoundException($"The template folder `{TemplateFolder}` doesn't exist");
        }
        LibraryFolder = Path.Combine(srcFolder, LibName);
        ProjectFolder = Path.Combine(LibraryFolder, ManagedPackageName);
        GeneratedFolder = Path.Combine(LibraryFolder, $"XenoAtom.Interop.{LibName}", "generated");
    }

    public LibDescriptor Descriptor { get; }

    public string? NativeVersion { get; private set; }

    public string LibName => Descriptor.Name;

    public bool IsCommonLib => LibName == "common";

    public string? GetNativeLibraryMarkdownLink()
    {
        if (IsCommonLib)
        {
            return null;
        }

        return $"[{LibName}]({Descriptor.Url})";
    }

    public string ManagedPackageName => IsCommonLib ? "XenoAtom.Interop" : $"XenoAtom.Interop.{LibName}";

    public string RepositoryRootFolder { get; }

    public string GitHubWorkflowsFolder { get; }

    public string TemplateFolder { get; }

    public string LibraryFolder { get; }

    /// <summary>
    /// Gets the folder of the project that makes the package.
    /// </summary>
    public string ProjectFolder { get; }

    public string GeneratedFolder { get; }
    
    [System.Diagnostics.DebuggerHidden]
    public ApkManager Apk => _apkManager ?? throw new InvalidOperationException("ApkManager is not set. Run through generate");

    public virtual async Task Initialize(ApkManager apkHelper)
    {
        _apkManager = apkHelper;

        await DownloadApkDependencies();

        if (!IsCommonLib && Descriptor.ApkDeps.Length > 0)
        {
            var packageInfo = Apk.GetPackages(ApkManager.DefaultArch)[Descriptor.ApkDeps[0]];
            var version = packageInfo.Version;
            version = Regex.Replace(version, "-r.*$", string.Empty);
            NativeVersion = version;

            if (Descriptor.Release is { } source && source.Version != version)
            {
                throw new InvalidOperationException($"The header files of {LibName} have the version {version}, and its native binaries {source.Version}: change the release in the descriptor");
            }
        }
        else if (Descriptor.Release is { } release)
        {
            NativeVersion = release.Version;
        }

        GenerateGitHubWorkflows();

        if (!Directory.Exists(LibraryFolder))
        {
            Directory.CreateDirectory(LibraryFolder);
        }

        if (Descriptor.HasGeneratedFolder)
        {
            if (!Directory.Exists(GeneratedFolder))
            {
                Directory.CreateDirectory(GeneratedFolder);
            }
        }
    }

    public async Task Run()
    {
        var csCompilation = await Generate();
        if (csCompilation != null)
        {
            AddRemarksToFunctions(csCompilation);
        }

        GenerateMarkdownDescription(csCompilation);

        GenerateLibraryProjectStructure();
        
        if (csCompilation == null)
        {
            return;
        }

        var fs = new PhysicalFileSystem();
        {
            var subfs = new SubFileSystem(fs, fs.ConvertPathFromInternal(GeneratedFolder));
            var codeWriter = new CodeWriter(new CodeWriterOptions(subfs));
            csCompilation.DumpTo(codeWriter);
        }

        CheckGeneratedFiles();
    }

    /// <summary>
    /// CppAst.CodeGen writes what it cannot convert as `unsupported_type`, `unsupported_name` or `unsupported_bitfield_type_...`, without an error.
    /// </summary>
    private void CheckGeneratedFiles()
    {
        var unsupported = Directory.EnumerateFiles(GeneratedFolder, "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => File.ReadLines(file).Select((line, i) => (File: file, Line: i + 1, Text: line.Trim())))
            .Where(x => UnsupportedRegex().IsMatch(x.Text))
            .Select(x => $"{Path.GetRelativePath(RepositoryRootFolder, x.File)}({x.Line}): {x.Text}")
            .ToList();
        if (unsupported.Count > 0)
        {
            throw new InvalidOperationException($"The generated files of {LibName} have types that cannot be converted: map or discard them in the generator{Environment.NewLine}{string.Join(Environment.NewLine, unsupported)}");
        }
    }

    [GeneratedRegex(@"\bunsupported_(type|name|bitfield_type_)")]
    private static partial Regex UnsupportedRegex();

    protected virtual string? GetUrlDocumentationForCppFunction(CppFunction cppFunction)
    {
        return null;
    }

    /// <summary>
    /// Gets the text to add to the documentation of a function, for what is special in its binding.
    /// </summary>
    protected virtual string? GetRemarksForCppFunction(CppFunction cppFunction)
    {
        return null;
    }

    private void AddRemarksToFunctions(CSharpCompilation csCompilation)
    {
        // The overloads of a function can share their comment
        var comments = new HashSet<CSharpFullComment>();
        foreach (var csFunction in csCompilation.AllFunctions)
        {
            if (csFunction.CppElement is not CppFunction cppFunction || GetRemarksForCppFunction(cppFunction) is not { } text)
            {
                continue;
            }

            var comment = csFunction.Comment as CSharpFullComment ?? new CSharpFullComment();
            csFunction.Comment = comment;
            if (!comments.Add(comment))
            {
                continue;
            }

            var remarks = comment.Children.OfType<CSharpXmlComment>().FirstOrDefault(x => x.TagName == "remarks");
            if (remarks == null)
            {
                remarks = new CSharpXmlComment("remarks");
                comment.Children.Add(remarks);
            }
            remarks.Children.Add(new CSharpXmlComment("para") { IsInline = true, Children = { new CSharpTextComment(text) } });
        }
    }

    /// <summary>
    /// Gets a short note that the readme shows after the name of a function, for example the version it requires.
    /// </summary>
    protected virtual string? GetNoteForCppFunction(CppFunction cppFunction)
    {
        return null;
    }

    /// <summary>
    /// Gets the Markdown text of the readme about the versions of the native library that work, and how it is found.
    /// </summary>
    protected virtual string? GetNativeVersionMarkdown()
    {
        return null;
    }

    protected abstract Task<CSharpCompilation?> Generate();

    /// <summary>
    /// Converts the header files, and stops the generator if they have errors.
    /// </summary>
    protected static CSharpCompilation ConvertHeaders(List<string> files, CSharpConverterOptions csOptions)
    {
        // A va_list has no equivalent in C#: a function with one has to be discarded. CppAst gives the typedefs of the system headers that
        // a function uses as if they were in the headers of the library, also when the function is discarded.
        csOptions.MappingRules.Add(e => e.Map<CppTypedef>("(?:va_list|__builtin_va_list|__isoc_va_list)").Discard());
        csOptions.MappingRules.Add(e => e.Map<CppClass>("__va_list_tag").Discard());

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

        return csCompilation;
    }

    /// <summary>
    /// Gets the folder with the content of <see cref="LibDescriptor.Release"/>.
    /// </summary>
    protected Task<string> ExtractRelease() => Descriptor.Release!.Extract(LibName);

    private void GenerateGitHubWorkflows()
    {
        // Generate GitHub workflows
        foreach (var file in Directory.EnumerateFiles(TemplateFolder, "ci_*.yml"))
        {
            var workflow = ReadTemplateFileAndPatchTemplate(file);
            var outputFileName = PatchFileName(Path.GetFileName(file));
            var outputFile = Path.Combine(GitHubWorkflowsFolder, outputFileName);

            var fileExisting = File.Exists(outputFile);
            if (fileExisting)
            {
                var existingWorkflow = File.ReadAllText(outputFile);
                if (existingWorkflow == workflow)
                {
                    continue;
                }
            }
            
            Console.WriteLine($"{(fileExisting ? "Updating" : "Generating")} GitHub workflow `{Path.GetRelativePath(RepositoryRootFolder, outputFile)}`");
            File.WriteAllText(outputFile, workflow);
        }
    }

    private void GenerateLibraryProjectStructure()
    {
        var libNameTemplateFolder = Path.Combine(TemplateFolder, "LIBNAME");

        foreach (var path in Directory.EnumerateFileSystemEntries(libNameTemplateFolder, "*.*", SearchOption.AllDirectories))
        {
            var directoryExists = Directory.Exists(path);
            if (directoryExists)
            {
                var relativePath = PatchFileName(Path.GetRelativePath(libNameTemplateFolder, path));
                var outputPath = Path.Combine(LibraryFolder, relativePath);
                if (!Directory.Exists(outputPath))
                {
                    Console.WriteLine($"Creating project directory :`{Path.GetRelativePath(RepositoryRootFolder, outputPath)}`");
                    Directory.CreateDirectory(outputPath);
                }
                continue;
            }

            var file = path;
            var content = ReadTemplateFileAndPatchTemplate(file);
            var outputFileName = PatchFileName(Path.GetRelativePath(libNameTemplateFolder, file));
            var outputFile = Path.Combine(LibraryFolder, outputFileName);

            var fileExisting = File.Exists(outputFile);
            if (!fileExisting && Path.GetFileName(outputFile) == "BasicTests.cs")
            {
                var outputDir = Path.GetDirectoryName(outputFile);
                if (outputDir != null && Directory.Exists(outputDir) && Directory.EnumerateFiles(outputDir, "*.cs").Any())
                {
                    continue;
                }
            }
            if (fileExisting)
            {
                // We don't override existing csproj or cs files in projects
                if (outputFile.EndsWith(".csproj") || outputFile.EndsWith(".cs"))
                {
                    continue;
                }

                var existingContent = File.ReadAllText(outputFile);
                if (existingContent == content)
                {
                    continue;
                }
            }

            Console.WriteLine($"{(fileExisting?"Updating":"Generating")} project file:`{Path.GetRelativePath(RepositoryRootFolder, outputFile)}`");
            File.WriteAllText(outputFile, content);
        }
        
    }

    private async Task DownloadApkDependencies()
    {
        foreach (var apkDep in Descriptor.ApkDeps)
        {
            await Apk.EnsureIncludes(apkDep);
        }
    }

    private void GenerateMarkdownDescription(CSharpCompilation? csCompilation)
    {
        var builder = new StringBuilder();
        if (Descriptor.CppDescription != null)
        {
            builder.Append(Descriptor.CppDescription);
        }

        if (!IsCommonLib)
        {
            builder.Append($" For more information, see [{Descriptor.Name}]({Descriptor.Url}) website.");
        }

        builder.AppendLine();
        builder.AppendLine("## 💻 Usage");
        builder.AppendLine();
        if (!IsCommonLib && !Descriptor.IsNativeOnly)
        {
            builder.AppendLine($"After installing the package, you can access the library through the static class `{ManagedPackageName}`.");
            builder.AppendLine();
            if (Descriptor.UrlDocumentation != null)
            {
                builder.AppendLine($"For more information, see the official documentation at {Descriptor.UrlDocumentation}.");
                builder.AppendLine();
            }
        }

        if (Descriptor.UsageInCSharp != null)
        {
            builder.AppendLine(Descriptor.UsageInCSharp);
        }

        if (csCompilation != null)
        {
            if (Descriptor.Release != null)
            {
                AppendNativeBinaries(builder);
            }
            else
            {
                AppendCompatibleNativeBinaries(builder);
            }

            builder.AppendLine();
            builder.AppendLine("## 📚 Supported API");
            builder.AppendLine();
            builder.AppendLine("> This package is based on the following header version:");
            builder.AppendLine("> ");
            if (Descriptor.ApkDeps.Length > 0)
            {
                var packageInfo = Apk.GetPackages(ApkManager.DefaultArch)[Descriptor.ApkDeps[0]];
                builder.AppendLine($"> - {LibName} C include headers: [`{Descriptor.ApkDeps[0]}`]({Apk.GetPackageDescriptionUrl(packageInfo)})");
                builder.AppendLine($"> - Version: `{packageInfo.Version}`");
                builder.AppendLine($"> - Distribution: AlpineLinux `{Apk.Version}`");
            }
            else
            {
                builder.AppendLine($"> - {LibName} C include headers: [the official release]({Descriptor.Release!.PageUrl})");
                builder.AppendLine($"> - Version: `{Descriptor.Release.Version}`");
            }
            builder.AppendLine();
            builder.AppendLine("The following API were automatically generated from the C/C++ code:");
            builder.AppendLine();

            var map = CollectAllCppFunctionAndInclude(csCompilation);

            foreach (var pair in map.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                builder.Append($"- {pair.Key}: ");
                pair.Value.Sort((x, y) => string.Compare(x.Name, y.Name, StringComparison.Ordinal));
                for (var i = 0; i < pair.Value.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(", ");
                    }
                    var cppFunction = pair.Value[i];
                    var url = GetUrlDocumentationForCppFunction(cppFunction);
                    if (url != null)
                    {
                        builder.Append($"[`{cppFunction.Name}`]({url})");
                    }
                    else
                    {
                        builder.Append($"`{cppFunction.Name}`");
                    }

                    if (GetNoteForCppFunction(cppFunction) is { } note)
                    {
                        builder.Append($" (**{note}**)");
                    }
                }

                builder.AppendLine();
            }
        }

        _packageDescriptionMarkdown = builder.ToString();
    }

    private void AppendCompatibleNativeBinaries(StringBuilder builder)
    {
        var packageInfo = Apk.GetPackages(ApkManager.DefaultArch)[Descriptor.ApkDeps[0]];

        builder.AppendLine("## 📦 Compatible Native Binaries");
        builder.AppendLine();
        builder.AppendLine($"This library does not provide C native binaries but only P/Invoke .NET bindings to `{LibName}` `{packageInfo.Version}`.");
        builder.AppendLine();
        builder.AppendLine("If the native library is already installed on your system, check the version installed. If you are using this library on Alpine Linux, see the compatible version in the [Supported API](#supported-api) section below.");
        builder.AppendLine("Other OS might require a different setup.");
        builder.AppendLine();

        if (Descriptor.NativeNuGets != null)
        {
            builder.AppendLine($"For convenience, you can install an existing NuGet package (outside of XenoAtom.Interop project) that is providing native binaries.");
            builder.AppendLine($"The following packages were tested and are compatible with **{ManagedPackageName}**:");
            builder.AppendLine();
            builder.AppendLine("| NuGet Package with Native Binaries | Version |");
            builder.AppendLine("|------------------------------------|---------|");
            foreach (var nativeNuGet in Descriptor.NativeNuGets)
            {
                builder.AppendLine($"| [{nativeNuGet.Name}](https://www.nuget.org/packages/{nativeNuGet.Name}) | `{nativeNuGet.Version}`");
            }
            builder.AppendLine();
        }

        if (GetNativeVersionMarkdown() is { } nativeVersionMarkdown)
        {
            builder.AppendLine(nativeVersionMarkdown);
        }
    }

    private void AppendNativeBinaries(StringBuilder builder)
    {
        builder.AppendLine("## 📦 Native Binaries");
        builder.AppendLine();
        if (GetNativeVersionMarkdown() is { } nativeVersionMarkdown)
        {
            builder.AppendLine(nativeVersionMarkdown);
        }
    }

    private string PatchFileName(string text)
    {
        return PatchTemplate(text);
    }

    private string PatchTemplate(string text)
    {
        var newText = text.Replace("LIBNAME", LibName, StringComparison.Ordinal);
        newText = newText.Replace("LIBSUMMARY", Descriptor.Summary, StringComparison.Ordinal);
        newText = newText.Replace("LIBLICENSE", Descriptor.LicenseMarkdown, StringComparison.Ordinal);
        newText = newText.Replace("LIBDESCRIPTION", _packageDescriptionMarkdown ?? string.Empty, StringComparison.Ordinal);

        if (Descriptor.GitHubActionPreStep != null)
        {
            newText = newText.Replace("#GITHUB_ACTION_PRE_STEP", Descriptor.GitHubActionPreStep, StringComparison.Ordinal);
        }

        if (Descriptor.GitHubActionPostStep != null)
        {
            newText = newText.Replace("#GITHUB_ACTION_POST_STEP", Descriptor.GitHubActionPostStep, StringComparison.Ordinal);
        }

        return newText;
    }

    private string ReadTemplateFileAndPatchTemplate(string templateFile)
    {
        var text = PatchTemplate(File.ReadAllText(templateFile));

        if (IsCommonLib && Path.GetFileName(templateFile) == "readme.md")
        {
            text = text.Replace("XenoAtom.Interop.common", "XenoAtom.Interop");
        }
        return text;
    }

    private Dictionary<string, List<CppFunction>> CollectAllCppFunctionAndInclude(CSharpCompilation csCompilation)
    {
        var mapIncludeNameToCppFunction = new Dictionary<string, List<CppFunction>>();
        foreach (var csLibClass in csCompilation.Members.OfType<CSharpGeneratedFile>().Select(x => x.GetLibClassFromGeneratedFile()))
        {
            foreach (var csMethod in CollectAllFunctions(csLibClass))
            {
                var cppFunction = (CppFunction)csMethod.CppElement!;

                AddCppFunction(cppFunction);
            }
        }

        foreach (var cppFunction in GetAdditionalExportedCppFunctions())
        {
            AddCppFunction(cppFunction);
        }

        return mapIncludeNameToCppFunction;

        void AddCppFunction(CppFunction cppFunction)
        {
            var includeHeaderFileName = Path.GetFileName(cppFunction.SourceFile);
                
            if (!mapIncludeNameToCppFunction.TryGetValue(includeHeaderFileName, out var list))
            {
                list = new List<CppFunction>();
                mapIncludeNameToCppFunction[includeHeaderFileName] = list;
            }

            if (!list.Contains(cppFunction))
            {
                list.Add(cppFunction);
            }
        }
    }

    protected virtual IEnumerable<CppFunction> GetAdditionalExportedCppFunctions()
    {
        return Enumerable.Empty<CppFunction>();
    }

    protected static void ProcessConstStringArguments(CSharpMethod csMethod)
    {
        // If we have a potential marshalling for return/parameter string, we will duplicate the method with string marshalling
        CSharpMethod? newManagedMethod = null;
        for (var i = 0; i < csMethod.Parameters.Count; i++)
        {
            var param = csMethod.Parameters[i];
            var cppType = (CppType)param.ParameterType!.CppElement!;
            if (cppType.TryGetElementTypeFromPointer(out var isConst, out var elementType) && isConst)
            {
                if (elementType is CppPrimitiveType { Kind: CppPrimitiveKind.Char })
                {
                    newManagedMethod ??= csMethod.Clone();
                    newManagedMethod.IsManaged = true;
                    newManagedMethod.Parameters[i].ParameterType = new CSharpTypeWithAttributes(new CSharpFreeType("ReadOnlySpan<char>"))
                    {
                        Attributes = { new CSharpMarshalUsingAttribute("typeof(Utf8CustomMarshaller)") }
                    };
                }
            }
        }

        var returnType = ((CppType)csMethod.ReturnType!.CppElement!);
        if (returnType.TryGetElementTypeFromPointer(out var isConstReturn, out var returnElementType))
        {
            if (returnElementType is CppPrimitiveType { Kind: CppPrimitiveKind.Char })
            {
                newManagedMethod ??= csMethod.Clone();
                csMethod.Name = $"{csMethod.Name}_";
                newManagedMethod.IsManaged = true;
                newManagedMethod.ReturnType = new CSharpTypeWithAttributes(CSharpPrimitiveType.String())
                {
                    Attributes = { new CSharpMarshalUsingAttribute("typeof(Utf8CustomMarshaller)") { Scope = CSharpAttributeScope.Return } }
                };
            }
        }

        if (newManagedMethod != null)
        {
            var parent = ((ICSharpContainer)csMethod.Parent!);
            var indexOf = parent.Members.IndexOf(csMethod);
            parent.Members.Insert(indexOf + 1, newManagedMethod);
        }
    }
    
    protected static void ProcessBoolArgumentsFunction(CSharpMethod csMethod)
    {
        for (var i = 0; i < csMethod.Parameters.Count; i++)
        {
            var param = csMethod.Parameters[i];
            if (param.ParameterType is CSharpPrimitiveType csPrimitiveType && csPrimitiveType.Kind == CSharpPrimitiveKind.Bool)
            {
                param.ParameterType = new CSharpTypeWithAttributes(param.ParameterType)
                {
                    Attributes = { new CSharpMarshalAsAttribute(UnmanagedType.U1) }
                };
            }
        }

        if (csMethod.ReturnType is CSharpPrimitiveType csPrimitiveType2 && csPrimitiveType2.Kind == CSharpPrimitiveKind.Bool)
        {
            csMethod.ReturnType = new CSharpTypeWithAttributes(csMethod.ReturnType)
            {
                Attributes =
                {
                    new CSharpMarshalAsAttribute(UnmanagedType.U1)
                    {
                        Scope = CSharpAttributeScope.Return
                    }
                }
            };
        }
    }

    /// <summary>
    /// Enables the nullable annotations: a function that returns a text can return null, and generated code has no annotations without this directive.
    /// </summary>
    protected static void EnableNullable(CSharpCompilation csCompilation)
    {
        foreach (var csFile in csCompilation.Members.OfType<CSharpGeneratedFile>())
        {
            var firstUsing = csFile.Members.ToList().FindIndex(x => x is CSharpUsingDeclaration);
            csFile.Members.Insert(Math.Max(0, firstUsing), new CSharpLineElement("#nullable enable"));
            AnnotateEquals(csFile);
        }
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

    private static IEnumerable<CSharpMethod> CollectAllFunctions(CSharpClass csClass)
    {
        foreach (var csElement in csClass.Members)
        {
            // .OfType<CSharpMethod>().Where(x => !x.IsManaged && x.CppElement is CppFunction)
            if (csElement is CSharpMethod csMethod && !csMethod.IsManaged && csMethod.CppElement is CppFunction)
            {
                yield return csMethod;
            }
            else
            {
                if (csElement is CSharpClass csInnerClass)
                {
                    foreach (var method in CollectAllFunctions(csInnerClass))
                    {
                        yield return method;
                    }
                }
            }
        }
    }
}
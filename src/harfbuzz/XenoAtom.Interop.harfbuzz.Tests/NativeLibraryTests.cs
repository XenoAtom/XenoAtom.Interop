// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.harfbuzz;

/// <summary>
/// The native files of the package: the shared libraries, and the static ones for NativeAOT.
/// </summary>
[TestClass]
public partial class NativeLibraryTests
{
    private static readonly string RuntimesFolder = Path.Combine(AppContext.BaseDirectory, "package", "runtimes");

    public static IEnumerable<string> Files =>
        Directory.GetFiles(RuntimesFolder, "*", SearchOption.AllDirectories).Select(x => Path.GetRelativePath(RuntimesFolder, x).Replace('\\', '/')).Order();

    [TestMethod]
    public void Files_HaveTheHashesOfTheList() => TestPlatform.CheckNativeFiles(18);

    [TestMethod]
    [DynamicData(nameof(Files))]
    public void File_HasTheFunctionsOfTheBinding_AndNothingElse(string file)
    {
        var data = File.ReadAllBytes(Path.Combine(RuntimesFolder, file));
        var symbols = NativeFileReader.GetPublicSymbols(data);
        if (file.StartsWith("osx-", StringComparison.Ordinal) || file == "win-x86/static/xenoatom_harfbuzz.lib")
        {
            // The names of C have a prefix there
            symbols = symbols.Select(x => x.StartsWith('_') ? x[1..] : x).ToHashSet();
        }

        Assert.AreEqual("", string.Join(' ', NativeFunctionTests.GetFunctions().Where(x => !symbols.Contains(x))), "Missing functions");
        if (file.Contains("/native/"))
        {
            Assert.AreEqual("", string.Join(' ', symbols.Where(x => !x.StartsWith("hb_", StringComparison.Ordinal))), "Functions that are not the ones of HarfBuzz");
        }

        // The names of the sections, of the libraries and of their versions are in the files as they are
        var text = Encoding.Latin1.GetString(data);
        foreach (var unexpected in (string[])[".debug_", ".debug$", "__DWARF", ".llvmbc", "__LLVM", ".gnu.lto", "libstdc++", "libc++", "VCRUNTIME", "MSVCP", "/DEFAULTLIB", "libharfbuzz.so"])
        {
            Assert.IsFalse(text.Contains(unexpected, StringComparison.Ordinal), $"The file has '{unexpected}'");
        }

        if (file.EndsWith(".so", StringComparison.Ordinal))
        {
            // As in the readme. The files for musl have no versions.
            var versions = GlibcVersionRegex().Matches(text).Select(x => Version.Parse(x.Groups[1].Value)).ToList();
            var expected = file switch
            {
                _ when file.StartsWith("linux-x64/", StringComparison.Ordinal) => new Version(2, 14),
                _ when file.StartsWith("linux-arm64/", StringComparison.Ordinal) => new Version(2, 17),
                _ => null
            };
            Assert.AreEqual(expected, versions.Max());
        }
    }

    [TestMethod]
    public void Library_IsTheOneOfThePackage()
    {
        if (NativeLibraryHelper.LibraryPath != null)
        {
            Assert.Inconclusive("The tests run with another library.");
        }

        Assert.AreEqual(Version.Parse(HB_VERSION_STRING), NativeLibraryHelper.Version);
        Assert.AreEqual(NativeLibrary.Load("xenoatom_harfbuzz", typeof(harfbuzz).Assembly, null), NativeLibraryHelper.Handle);

        // The one of HarfBuzzSharp is there too
        Assert.AreNotEqual(NativeLibrary.Load("libHarfBuzzSharp", typeof(NativeLibraryTests).Assembly, null), NativeLibraryHelper.Handle);
    }

    [GeneratedRegex(@"GLIBC_(\d+\.\d+)")]
    private static partial Regex GlibcVersionRegex();
}

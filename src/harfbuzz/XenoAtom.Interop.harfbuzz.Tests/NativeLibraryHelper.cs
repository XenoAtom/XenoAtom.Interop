// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Reflection;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

/// <summary>
/// The library that the tests run with: the one of the package, or another one with its path or its name in the environment variable
/// <c>XENOATOM_HARFBUZZ_LIBRARY</c>. The name <c>libHarfBuzzSharp</c> is the oldest version of the readme.
/// </summary>
[TestClass]
public static class NativeLibraryHelper
{
    public static string? LibraryPath => Environment.GetEnvironmentVariable("XENOATOM_HARFBUZZ_LIBRARY");

    /// <summary>
    /// Gets the library that the binding calls.
    /// </summary>
    public static nint Handle { get; private set; }

    public static Version Version { get; private set; } = new();

    [AssemblyInitialize]
    public static void Initialize(TestContext context)
    {
        if (!string.IsNullOrEmpty(LibraryPath))
        {
            var library = NativeLibrary.Load(LibraryPath, typeof(NativeLibraryHelper).Assembly, null);
            harfbuzz.HarfbuzzDllImporterResolver = (_, _, _) => library;
        }

        var resolver = typeof(harfbuzz).GetMethod("ResolveLibrary", BindingFlags.NonPublic | BindingFlags.Static)!;
        Handle = (nint)resolver.Invoke(null, ["xenoatom_harfbuzz", typeof(harfbuzz).Assembly, null])!;
        Assert.AreNotEqual(0, Handle, "The native library of HarfBuzz was not found");

        Version = Version.Parse(harfbuzz.hb_version_string());
        context.WriteLine($"HarfBuzz {Version} {LibraryPath}");
    }
}

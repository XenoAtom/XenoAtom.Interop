// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace XenoAtom.Interop.Tests;

[TestClass]
public class NativeLibraryTests
{
    private static readonly string Package = Path.Combine(AppContext.BaseDirectory, "package");

    private static string Library(string rid) => Path.Combine(Package, "runtimes", rid, "native", "libMoltenVK.dylib");

    [TestMethod]
    public void Package_HasNativeLibrariesAndLicensesWithoutManagedDependencies()
    {
        var packages = Path.Combine(AppContext.BaseDirectory, "moltenvk-packages");
        using var archive = ZipFile.OpenRead(Directory.GetFiles(packages, "*.nupkg").Single());
        Assert.IsNotNull(archive.GetEntry("runtimes/osx-arm64/native/libMoltenVK.dylib"));
        Assert.IsNotNull(archive.GetEntry("runtimes/osx-x64/native/libMoltenVK.dylib"));
        TestPlatform.CheckNativeFiles(2);
        Assert.IsTrue(File.Exists(Path.Combine(Package, "licenses", "LICENSE")));
        Assert.IsTrue(File.Exists(Path.Combine(Package, "licenses", "LICENSE-BSD-2-Clause.txt")));
        Assert.IsFalse(Directory.Exists(Path.Combine(Package, "lib")));
        var spec = XDocument.Load(Path.Combine(Package, "XenoAtom.Interop.moltenvk.nuspec"));
        var ns = spec.Root!.Name.Namespace;
        Assert.AreEqual("BSD-2-Clause AND Apache-2.0", spec.Descendants(ns + "license").Single().Value);
        Assert.IsFalse(spec.Descendants(ns + "dependency").Any());
    }

    [TestMethod]
    [DataRow("osx-arm64", 0x0100000C)]
    [DataRow("osx-x64", 0x01000007)]
    public void Library_IsMachODylibForOneArchitecture(string rid, int cpuType)
    {
        using var reader = new BinaryReader(File.OpenRead(Library(rid)));
        Assert.AreEqual(0xFEEDFACFu, reader.ReadUInt32(), "Expected a thin 64-bit Mach-O file.");
        Assert.AreEqual(cpuType, reader.ReadInt32());
        reader.ReadInt32(); // CPU subtype
        Assert.AreEqual(6, reader.ReadInt32(), "Expected MH_DYLIB.");
    }

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public unsafe void Library_EnumeratesInstanceVersion()
    {
        var handle = NativeLibrary.Load(Library(RuntimeInformation.RuntimeIdentifier));
        try
        {
            var enumerate = (delegate* unmanaged<uint*, int>)NativeLibrary.GetExport(handle, "vkEnumerateInstanceVersion");
            uint version = 0;
            Assert.AreEqual(0, enumerate(&version));
            Assert.IsTrue(version >= 1u << 22, "Expected Vulkan 1.0 or later.");
        }
        finally
        {
            NativeLibrary.Free(handle);
        }
    }
}

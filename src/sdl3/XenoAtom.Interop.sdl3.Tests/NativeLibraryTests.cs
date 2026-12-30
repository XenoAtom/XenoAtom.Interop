// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.sdl3;

[TestClass]
public class NativeLibraryTests
{
    [TestMethod]
    public void Files_HaveTheHashesOfTheList() => TestPlatform.CheckNativeFiles(5);

    [TestMethod]
    public void Library_HasTheVersionOfTheHeaders()
    {
        SdlSession.RequireLibrary();
        Assert.AreEqual(SDL_VERSION, SDL_GetVersion());
        Assert.AreEqual(SDL_VERSIONNUM(SDL_MAJOR_VERSION, SDL_MINOR_VERSION, SDL_MICRO_VERSION), SDL_GetVersion());
    }

    [TestMethod]
    public void Library_HasAllFunctions()
    {
        SdlSession.RequireLibrary();
        var library = NativeLibrary.Load("SDL3", typeof(sdl3).Assembly, null);
        var missing = AbiTests.FunctionNames.Where(x => !NativeLibrary.TryGetExport(library, x, out _));
        Assert.AreEqual("", string.Join(' ', missing));
    }

    [TestMethod]
    public void Binding_HasNoStaticConstructor() => Assert.IsNull(typeof(sdl3).TypeInitializer, "It would keep functions that a NativeAOT program doesn't use");
}

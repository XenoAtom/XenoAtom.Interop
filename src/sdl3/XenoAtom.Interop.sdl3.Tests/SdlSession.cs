// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.sdl3;

/// <summary>
/// SDL with its dummy video driver, that needs no display, for the time of a test.
/// </summary>
internal sealed class SdlSession : IDisposable
{
    public SdlSession()
    {
        RequireLibrary();
        Assert.IsTrue(SDL_SetHint(SDL_HINT_VIDEO_DRIVER, "dummy"u8), SDL_GetError());
        Assert.IsTrue(SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO), SDL_GetError());
        Assert.AreEqual("dummy", SDL_GetCurrentVideoDriver());
    }

    public static void RequireLibrary()
    {
        // The package has no file for Linux yet
        if (OperatingSystem.IsLinux() && !NativeLibrary.TryLoad("SDL3", typeof(sdl3).Assembly, null, out _))
        {
            Assert.Inconclusive("SDL 3 is not installed on this system.");
        }
    }

    public void Dispose()
    {
        SDL_Quit();
        SDL_ResetHint(SDL_HINT_VIDEO_DRIVER);
    }
}

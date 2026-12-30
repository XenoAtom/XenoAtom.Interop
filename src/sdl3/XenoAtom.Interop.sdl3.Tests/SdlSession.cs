// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.sdl3;

/// <summary>
/// SDL with one video driver, for the time of a test. The default one needs no display.
/// </summary>
internal sealed class SdlSession : IDisposable
{
    public SdlSession(string driver = "dummy")
    {
        Assert.IsTrue(SDL_SetHint(SDL_HINT_VIDEO_DRIVER, driver), SDL_GetError());
        Assert.IsTrue(SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO), SDL_GetError());
        Assert.AreEqual(driver, SDL_GetCurrentVideoDriver());
    }

    public void Dispose()
    {
        SDL_Quit();
        SDL_ResetHint(SDL_HINT_VIDEO_DRIVER);
    }
}

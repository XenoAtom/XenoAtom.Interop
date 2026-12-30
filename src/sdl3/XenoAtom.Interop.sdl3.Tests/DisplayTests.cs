// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.sdl3;

/// <summary>
/// Checks what the native library for Linux can use, and opens a window with X11 and with Wayland.
/// The script tests/run-with-displays.sh gives both to a computer without a screen.
/// </summary>
[TestClass]
[DoNotParallelize]
public unsafe class DisplayTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void Library_HasTheDriversOfLinux()
    {
        TestPlatform.RequireLinux("SDL driver");

        var videoDrivers = Enumerable.Range(0, SDL_GetNumVideoDrivers()).Select(SDL_GetVideoDriver).ToList();
        var audioDrivers = Enumerable.Range(0, SDL_GetNumAudioDrivers()).Select(SDL_GetAudioDriver).ToList();
        var renderDrivers = Enumerable.Range(0, SDL_GetNumRenderDrivers()).Select(SDL_GetRenderDriver).ToList();
        TestContext.WriteLine($"{SDL_GetRevision()}\nvideo: {string.Join(' ', videoDrivers)}\naudio: {string.Join(' ', audioDrivers)}\nrender: {string.Join(' ', renderDrivers)}");

        CollectionAssert.IsSubsetOf(new[] { "x11", "wayland", "kmsdrm", "offscreen", "dummy" }, videoDrivers);
        CollectionAssert.IsSubsetOf(new[] { "pipewire", "pulseaudio", "alsa", "jack" }, audioDrivers);
        CollectionAssert.IsSubsetOf(new[] { "opengl", "opengles2", "vulkan", "software" }, renderDrivers);
    }

    [TestMethod]
    [Timeout(60_000)]
    [DataRow("x11", "DISPLAY")]
    [DataRow("wayland", "WAYLAND_DISPLAY")]
    public void Window_OpensOnTheDisplay(string driver, string variable)
    {
        TestPlatform.RequireLinux("SDL display");
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(variable)))
        {
            Assert.Inconclusive($"There is no display for {driver}: {variable} is not set.");
        }

        using var session = new SdlSession(driver);
        var displays = SDL_GetDisplays()!;
        Assert.IsNotEmpty(displays);
        Assert.IsTrue(SDL_GetDisplayBounds(displays[0], out var bounds), SDL_GetError());
        var modes = SDL_GetFullscreenDisplayModes(displays[0])!;
        Assert.IsTrue(modes.All(x => x is { w: > 0, h: > 0 } && x.displayID == displays[0]));

        var window = SDL_CreateWindow("window", 320, 200, SDL_WindowFlags.SDL_WINDOW_RESIZABLE);
        Assert.AreNotEqual(0, window.Handle, SDL_GetError());
        var surface = SDL_GetWindowSurface(window);
        Assert.IsFalse(surface == null, SDL_GetError());
        Assert.IsTrue(SDL_FillSurfaceRect(surface, null, SDL_MapSurfaceRGB(surface, 255, 0, 0)), SDL_GetError());
        Assert.IsTrue(SDL_UpdateWindowSurface(window), SDL_GetError());
        Assert.IsTrue(SDL_SyncWindow(window), SDL_GetError());

        // The display server sends the first event when it shows the window
        WaitFor(SDL_EventType.SDL_EVENT_WINDOW_EXPOSED);
        Assert.IsTrue(SDL_SetWindowSize(window, 400, 300), SDL_GetError());
        WaitFor(SDL_EventType.SDL_EVENT_WINDOW_RESIZED);
        Assert.IsTrue(SDL_GetWindowSize(window, out var width, out var height));
        Assert.AreEqual((400, 300), (width, height));

        TestContext.WriteLine($"{driver}: display {bounds.w}x{bounds.h}, {modes.Length} modes, scale {SDL_GetWindowDisplayScale(window)}, framebuffer {SDL_GetPixelFormatName(surface->format)}");
        SDL_DestroyWindow(window);
    }

    private static void WaitFor(SDL_EventType type)
    {
        var end = SDL_GetTicks() + 20_000;
        while (SDL_GetTicks() < end)
        {
            if (SDL_WaitEventTimeout(out var e, 1000) && e.type == type)
            {
                return;
            }
        }
        Assert.Fail($"{type} did not arrive");
    }
}

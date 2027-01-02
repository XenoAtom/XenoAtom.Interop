// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.sdl3;

/// <summary>
/// Calls SDL without a display. This project has no DisableRuntimeMarshalling, as most programs: the callbacks must work without it.
/// </summary>
[TestClass]
[DoNotParallelize]
public unsafe class SdlTests
{
    private const string Text = "Grüße, 世界 🎉";

    private static int _count;
    private static string? _text;

    [TestMethod]
    public void Properties_KeepTheirValues()
    {
        var properties = SDL_CreateProperties();
        Assert.AreNotEqual(0u, properties.Value);

        // A constant of SDL, a literal in UTF-8 and a string are the same name
        Assert.IsTrue(SDL_SetStringProperty(properties, SDL_PROP_WINDOW_CREATE_TITLE_STRING, Text));
        Assert.AreEqual(Text, SDL_GetStringProperty(properties, "SDL.window.create.title"u8, null));
        Assert.AreEqual(Text, SDL_GetStringProperty(properties, "SDL.window.create.title", null));
        Assert.IsTrue(SDL_SetStringProperty(properties, "text"u8, "value"u8));
        Assert.AreEqual("value", SDL_GetStringProperty(properties, "text", "other"));
        Assert.AreEqual("other", SDL_GetStringProperty(properties, "missing", "other"));
        Assert.IsNull(SDL_GetStringProperty(properties, "missing"u8, null));

        Assert.IsTrue(SDL_SetNumberProperty(properties, "number", long.MinValue));
        Assert.AreEqual(long.MinValue, SDL_GetNumberProperty(properties, "number"u8, 0));
        Assert.IsTrue(SDL_SetFloatProperty(properties, "float"u8, 1.5f));
        Assert.AreEqual(1.5f, SDL_GetFloatProperty(properties, "float", 0));
        Assert.IsTrue(SDL_SetBooleanProperty(properties, "boolean"u8, true));
        Assert.IsTrue(SDL_GetBooleanProperty(properties, "boolean", false));
        Assert.IsFalse(SDL_GetBooleanProperty(properties, "missing", false));

        Assert.AreEqual(SDL_PropertyType.SDL_PROPERTY_TYPE_NUMBER, SDL_GetPropertyType(properties, "number"));
        Assert.IsTrue(SDL_HasProperty(properties, "number"u8));
        Assert.IsTrue(SDL_ClearProperty(properties, "number"));
        Assert.IsFalse(SDL_HasProperty(properties, "number"u8));

        _count = 0;
        Assert.IsTrue(SDL_EnumerateProperties(properties, new(&OnProperty), null));
        Assert.AreEqual(4, _count);

        _count = 0;
        Assert.IsTrue(SDL_SetPointerPropertyWithCleanup(properties, "pointer"u8, (void*)42, new(&OnCleanup), null));
        Assert.AreEqual(42, (nint)SDL_GetPointerProperty(properties, "pointer", null));
        SDL_DestroyProperties(properties);
        Assert.AreEqual(42, _count);
    }

    [TestMethod]
    public void Hints_KeepTheirValues()
    {
        try
        {
            _text = null;
            Assert.IsTrue(SDL_AddHintCallback(SDL_HINT_APP_NAME, new(&OnHint), null), SDL_GetError());

            Assert.IsTrue(SDL_SetHint(SDL_HINT_APP_NAME, Text));
            Assert.AreEqual(Text, _text);
            Assert.AreEqual(Text, SDL_GetHint(SDL_HINT_APP_NAME));
            Assert.AreEqual(Text, SDL_GetHint("SDL_APP_NAME"));

            Assert.IsTrue(SDL_SetHintWithPriority("SDL_APP_NAME", "1", SDL_HintPriority.SDL_HINT_OVERRIDE));
            Assert.AreEqual("1", _text);
            Assert.IsTrue(SDL_GetHintBoolean(SDL_HINT_APP_NAME, false));
        }
        finally
        {
            SDL_RemoveHintCallback(SDL_HINT_APP_NAME, new(&OnHint), null);
            SDL_ResetHint(SDL_HINT_APP_NAME);
        }
        Assert.IsNull(SDL_GetHint(SDL_HINT_APP_NAME));
    }

    [TestMethod]
    public void Events_ArriveInTheQueueAndInTheWatch()
    {
        using var session = new SdlSession();
        var type = (SDL_EventType)SDL_RegisterEvents(1);
        Assert.IsGreaterThanOrEqualTo((uint)SDL_EventType.SDL_EVENT_USER, (uint)type);

        _count = 0;
        Assert.IsTrue(SDL_AddEventWatch(new(&OnEvent), (void*)(uint)type));

        var sent = new SDL_Event { user = { type = type, code = -5, data1 = (void*)1, data2 = (void*)2, windowID = 3 } };
        Assert.IsTrue(SDL_PushEvent(&sent), SDL_GetError());
        Assert.AreEqual(-5, _count);
        SDL_RemoveEventWatch(new(&OnEvent), (void*)(uint)type);

        Assert.IsTrue(SDL_HasEvent(type));
        SDL_Event received;
        Assert.AreEqual(1, SDL_PeepEvents(&received, 1, SDL_EventAction.SDL_GETEVENT, type, type));
        Assert.AreEqual((type, -5, 1, 2, 3u), (received.type, received.user.code, (nint)received.user.data1, (nint)received.user.data2, received.user.windowID.Value));
        Assert.AreNotEqual(0ul, received.user.timestamp);
        Assert.IsFalse(SDL_HasEvent(type));
    }

    [TestMethod]
    public void Window_SendsItsEvents()
    {
        using var session = new SdlSession();
        var properties = SDL_CreateProperties();
        SDL_SetStringProperty(properties, SDL_PROP_WINDOW_CREATE_TITLE_STRING, Text);
        SDL_SetNumberProperty(properties, SDL_PROP_WINDOW_CREATE_WIDTH_NUMBER, 320);
        SDL_SetNumberProperty(properties, SDL_PROP_WINDOW_CREATE_HEIGHT_NUMBER, 200);
        SDL_SetNumberProperty(properties, SDL_PROP_WINDOW_CREATE_FLAGS_NUMBER, (long)(SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIDDEN));
        var window = SDL_CreateWindowWithProperties(properties);
        SDL_DestroyProperties(properties);
        Assert.AreNotEqual(0, window.Handle, SDL_GetError());

        Assert.AreEqual(Text, SDL_GetWindowTitle(window));
        Assert.AreEqual(SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIDDEN, SDL_GetWindowFlags(window) & (SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIDDEN | SDL_WindowFlags.SDL_WINDOW_FULLSCREEN));
        var id = SDL_GetWindowID(window);
        Assert.AreEqual(window, SDL_GetWindowFromID(id));

        SDL_FlushEvents(SDL_EventType.SDL_EVENT_FIRST, SDL_EventType.SDL_EVENT_LAST);
        Assert.IsTrue(SDL_SetWindowSize(window, 640, 480), SDL_GetError());
        Assert.IsTrue(SDL_SyncWindow(window));
        int width, height;
        Assert.IsTrue(SDL_GetWindowSize(window, &width, &height));
        Assert.AreEqual((640, 480), (width, height));

        SDL_Event e;
        var sizes = new List<(uint, int, int)>();
        while (SDL_PollEvent(&e))
        {
            if (e.type == SDL_EventType.SDL_EVENT_WINDOW_RESIZED)
            {
                sizes.Add((e.window.windowID, e.window.data1, e.window.data2));
            }
        }
        Assert.Contains((id.Value, 640, 480), sizes);

        SDL_DestroyWindow(window);
        Assert.AreEqual(0, SDL_GetWindowFromID(id).Handle);
    }

    [TestMethod]
    public void Events_ArriveWithoutPointers()
    {
        // SDL writes nothing before its initialization: the overload must not clear the 128 bytes either
        var e = new SDL_Event { user = { code = 42 } };
        Assert.IsFalse(SDL_PollEvent(out e));
        Assert.AreEqual(42, e.user.code);

        using var session = new SdlSession();
        SDL_FlushEvents(SDL_EventType.SDL_EVENT_FIRST, SDL_EventType.SDL_EVENT_LAST);

        for (var i = 1; i <= 5; i++)
        {
            var sent = new SDL_Event { user = { type = SDL_EventType.SDL_EVENT_USER, code = i } };
            Assert.IsTrue(SDL_PushEvent(ref sent), SDL_GetError());
            Assert.AreNotEqual(0ul, sent.user.timestamp);
        }
        Assert.IsTrue(SDL_PollEvent(out e));
        Assert.AreEqual((SDL_EventType.SDL_EVENT_USER, 1), (e.type, e.user.code));
        Assert.IsTrue(SDL_WaitEvent(out e));
        Assert.AreEqual(2, e.user.code);
        Assert.IsTrue(SDL_WaitEventTimeout(out e, 0));
        Assert.AreEqual(3, e.user.code);

        var events = new SDL_Event[3];
        Assert.AreEqual(2, SDL_PeepEvents(events, SDL_EventAction.SDL_GETEVENT, SDL_EventType.SDL_EVENT_USER, SDL_EventType.SDL_EVENT_USER));
        Assert.AreEqual((4, 5, 0), (events[0].user.code, events[1].user.code, events[2].user.code));
    }

    [TestMethod]
    public void Window_WorksWithoutPointers()
    {
        using var session = new SdlSession();
        Assert.IsTrue(SDL_CreateWindowAndRenderer("window", 320, 200, SDL_WindowFlags.SDL_WINDOW_RESIZABLE, out var window, out var renderer), SDL_GetError());

        Assert.IsTrue(SDL_GetWindowSize(window, out var width, out var height));
        Assert.AreEqual((320, 200), (width, height));
        Assert.IsTrue(SDL_GetWindowSizeInPixels(window, out width, out height));
        Assert.AreEqual((320, 200), (width, height));
        Assert.IsTrue(SDL_SetWindowMinimumSize(window, 10, 20));
        Assert.IsTrue(SDL_GetWindowMinimumSize(window, out width, out height));
        Assert.AreEqual((10, 20), (width, height));
        Assert.IsTrue(SDL_SetWindowMaximumSize(window, 1000, 2000));
        Assert.IsTrue(SDL_GetWindowMaximumSize(window, out width, out height));
        Assert.AreEqual((1000, 2000), (width, height));

        int x, y;
        Assert.IsTrue(SDL_GetWindowPosition(window, &x, &y));
        Assert.IsTrue(SDL_GetWindowPosition(window, out var left, out var top));
        Assert.AreEqual((x, y), (left, top));
        // The driver has no borders: the function fails, and sets the sizes to 0
        SDL_GetWindowBordersSize(window, out top, out left, out var bottom, out var right);
        Assert.AreEqual((0, 0, 0, 0), (top, left, bottom, right));

        Assert.IsTrue(SDL_SetTextInputArea(window, new SDL_Rect { x = 1, y = 2, w = 3, h = 4 }, 5), SDL_GetError());
        Assert.IsTrue(SDL_GetTextInputArea(window, out var area, out var cursor));
        Assert.AreEqual((1, 2, 3, 4, 5), (area.x, area.y, area.w, area.h, cursor));

        Assert.IsTrue(SDL_SetRenderDrawColor(renderer, 1, 2, 3, 4));
        Assert.IsTrue(SDL_GetRenderDrawColor(renderer, out var r, out var g, out var b, out var a));
        Assert.AreEqual((1, 2, 3, 4), (r, g, b, a));
        Assert.IsTrue(SDL_RenderFillRects(renderer, [new() { w = 1, h = 1 }, new() { x = 2, w = 1, h = 1 }]), SDL_GetError());
        SDL_DestroyRenderer(renderer);

        Assert.IsFalse(SDL_GetWindowSurface(window) == null, SDL_GetError());
        Assert.IsTrue(SDL_UpdateWindowSurfaceRects(window, [new() { w = 10, h = 10 }, new() { x = 20, w = 10, h = 10 }]), SDL_GetError());

        var second = SDL_CreateWindow("second"u8, 100, 100, SDL_WindowFlags.SDL_WINDOW_HIDDEN);
        CollectionAssert.AreEquivalent(new[] { window, second }, SDL_GetWindows());
        SDL_DestroyWindow(second);
        SDL_DestroyWindow(window);
        CollectionAssert.AreEqual(Array.Empty<SDL_Window>(), SDL_GetWindows());
    }

    [TestMethod]
    public void Displays_AreAnArray()
    {
        using var session = new SdlSession();
        var pointer = SDL_GetDisplays(out var count);
        var displays = SDL_GetDisplays();
        CollectionAssert.AreEqual(new ReadOnlySpan<SDL_DisplayID>(pointer, count).ToArray(), displays);
        SDL_free(pointer);
        Assert.AreEqual(SDL_GetPrimaryDisplay(), displays![0]);

        Assert.IsTrue(SDL_GetDisplayBounds(displays[0], out var bounds));
        Assert.IsTrue(SDL_GetDisplayUsableBounds(displays[0], out var usableBounds));
        Assert.IsGreaterThan(0, bounds.w);
        Assert.AreEqual((bounds.w, bounds.h), (usableBounds.w, usableBounds.h));
        Assert.AreEqual(displays[0], SDL_GetDisplayForPoint(new SDL_Point { x = bounds.x + 1, y = bounds.y + 1 }));
        Assert.AreEqual(displays[0], SDL_GetDisplayForRect(in bounds));

        // The driver has no other mode, and nothing for a display that doesn't exist
        CollectionAssert.AreEqual(Array.Empty<SDL_DisplayMode>(), SDL_GetFullscreenDisplayModes(displays[0]));
        Assert.IsNull(SDL_GetFullscreenDisplayModes(new SDL_DisplayID(12345)));
        Assert.AreNotEqual("", SDL_GetError());
    }

    [TestMethod]
    public void Bindings_AreCopiedFromTheirPointers()
    {
        Assert.IsTrue(SDL_Init(SDL_InitFlags.SDL_INIT_GAMEPAD), SDL_GetError());
        try
        {
            var description = new SDL_VirtualJoystickDesc
            {
                version = (uint)sizeof(SDL_VirtualJoystickDesc),
                type = (ushort)SDL_JoystickType.SDL_JOYSTICK_TYPE_GAMEPAD,
                naxes = (ushort)SDL_GamepadAxis.SDL_GAMEPAD_AXIS_COUNT,
                nbuttons = (ushort)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_COUNT,
            };
            var id = SDL_AttachVirtualJoystick(in description);
            Assert.AreNotEqual(0u, id.Value, SDL_GetError());
            Assert.Contains(id, SDL_GetGamepads()!);

            var gamepad = SDL_OpenGamepad(id);
            Assert.AreNotEqual(0, gamepad.Handle, SDL_GetError());
            var pointers = SDL_GetGamepadBindings(gamepad, out var count);
            var expected = Enumerable.Range(0, count).Select(i => (pointers[i]->output_type, pointers[i]->output.button, pointers[i]->input.button)).ToArray();
            SDL_free(pointers);
            Assert.IsGreaterThan(10, count);
            CollectionAssert.AreEqual(expected, SDL_GetGamepadBindings(gamepad)!.Select(x => (x.output_type, x.output.button, x.input.button)).ToArray());

            SDL_CloseGamepad(gamepad);
            Assert.IsTrue(SDL_DetachVirtualJoystick(id));
        }
        finally
        {
            SDL_Quit();
        }
    }

    [TestMethod]
    public void Rectangles_AreValues()
    {
        ReadOnlySpan<SDL_Point> points = [new() { x = 1, y = 2 }, new() { x = 11, y = 22 }, new() { x = 100, y = 100 }];
        Assert.IsTrue(SDL_GetRectEnclosingPoints(points, null, out var all));
        Assert.AreEqual((1, 2, 100, 99), (all.x, all.y, all.w, all.h));
        Assert.IsTrue(SDL_GetRectEnclosingPoints(points, new SDL_Rect { w = 50, h = 50 }, out var clipped));
        Assert.AreEqual((1, 2, 11, 21), (clipped.x, clipped.y, clipped.w, clipped.h));

        Assert.IsTrue(SDL_GetRectIntersection(all, new SDL_Rect { x = 50, y = 60, w = 500, h = 500 }, out var intersection));
        Assert.AreEqual((50, 60, 51, 41), (intersection.x, intersection.y, intersection.w, intersection.h));

        // SDL reads and writes the ends of the line
        int x1 = -10, y1 = 5, x2 = 10, y2 = 5;
        Assert.IsTrue(SDL_GetRectAndLineIntersection(new SDL_Rect { w = 5, h = 10 }, ref x1, ref y1, ref x2, ref y2));
        Assert.AreEqual((0, 5, 4, 5), (x1, y1, x2, y2));
    }

    [TestMethod]
    public void Files_AreAnArray()
    {
        var folder = Directory.CreateTempSubdirectory("sdl3");
        try
        {
            foreach (var name in (string[])["1.txt", "ü.txt", "2.bin"])
            {
                File.WriteAllText(Path.Combine(folder.FullName, name), name);
            }

            var files = SDL_GlobDirectory(folder.FullName, "*.txt", default);
            CollectionAssert.AreEquivalent(new[] { "1.txt", "ü.txt" }, files);
            CollectionAssert.AreEqual(Array.Empty<string>(), SDL_GlobDirectory(folder.FullName, "*.none", default));
            Assert.IsNull(SDL_GlobDirectory(Path.Combine(folder.FullName, "missing"), "*", default));

            CollectionAssert.AreEqual("2.bin"u8.ToArray(), SDL_LoadFile(Path.Combine(folder.FullName, "2.bin")));
            Assert.IsTrue(SDL_GetPathInfo(Path.Combine(folder.FullName, "2.bin"), out var info), SDL_GetError());
            Assert.AreEqual((SDL_PathType.SDL_PATHTYPE_FILE, 5ul), (info.type, info.size));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [TestMethod]
    public void Stream_KeepsTheSignOfAByte()
    {
        var stream = SDL_IOFromDynamicMem();
        Assert.AreNotEqual(0, stream.Handle, SDL_GetError());
        try
        {
            sbyte[] values = [sbyte.MinValue, -5, 0, sbyte.MaxValue];
            foreach (var value in values)
            {
                Assert.IsTrue(SDL_WriteS8(stream, value), SDL_GetError());
            }

            Assert.AreEqual(0, SDL_SeekIO(stream, 0, SDL_IOWhence.SDL_IO_SEEK_SET));
            foreach (var expected in values)
            {
                Assert.IsTrue(SDL_ReadS8(stream, out var value), SDL_GetError());
                Assert.AreEqual(expected, value);
            }

            // The same bits without a sign
            Assert.AreEqual(1, SDL_SeekIO(stream, 1, SDL_IOWhence.SDL_IO_SEEK_SET));
            Assert.IsTrue(SDL_ReadU8(stream, out var bits), SDL_GetError());
            Assert.AreEqual(0xFB, bits);
        }
        finally
        {
            Assert.IsTrue(SDL_CloseIO(stream), SDL_GetError());
        }
    }

    [TestMethod]
    public void Text_ThatSdlAllocates_IsAString()
    {
        using var session = new SdlSession();
        Assert.IsTrue(SDL_SetClipboardText(Text), SDL_GetError());
        Assert.AreEqual(Text, SDL_GetClipboardText());
        Assert.Contains("text/plain;charset=utf-8", SDL_GetClipboardMimeTypes()!);
        CollectionAssert.AreEqual(System.Text.Encoding.UTF8.GetBytes(Text), SDL_GetClipboardData("text/plain;charset=utf-8"));
        Assert.IsTrue(SDL_SetClipboardText("utf-8"u8), SDL_GetError());
        Assert.AreEqual("utf-8", SDL_GetClipboardText());
    }

    [TestMethod]
    public void Error_IsAString()
    {
        SDL_SetError("100%% wrong");
        Assert.AreEqual("100% wrong", SDL_GetError());
        SDL_ClearError();
        Assert.AreEqual("", SDL_GetError());
    }

    [TestMethod]
    public void Thread_AndProcess_Run()
    {
        var thread = SDL_CreateThread(new(&OnThread), "thread"u8, (void*)7);
        Assert.AreNotEqual(0, thread.Handle, SDL_GetError());
        SDL_WaitThread(thread, out var status);
        Assert.AreEqual(7, status);

        string[] args = OperatingSystem.IsWindows() ? ["cmd.exe", "/c", "echo hello"] : ["/bin/echo", "hello"];
        var process = SDL_CreateProcess(args, true);
        Assert.AreNotEqual(0, process.Handle, SDL_GetError());
        var output = SDL_ReadProcess(process, out status);
        Assert.AreEqual("hello", System.Text.Encoding.UTF8.GetString(output!).Trim());
        Assert.AreEqual(0, status);
        Assert.IsTrue(SDL_WaitProcess(process, true, out status));
        Assert.AreEqual(0, status);
        SDL_DestroyProcess(process);
    }

    [TestMethod]
    public void Calls_AllocateNothing()
    {
        using var session = new SdlSession();
        var properties = SDL_CreateProperties();
        var window = SDL_CreateWindow("window", 100, 100, SDL_WindowFlags.SDL_WINDOW_HIDDEN);
        Assert.AreNotEqual(0, window.Handle, SDL_GetError());

        Run();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            Run();
        }
        Assert.AreEqual(0, GC.GetAllocatedBytesForCurrentThread() - before);

        SDL_DestroyWindow(window);
        SDL_DestroyProperties(properties);

        void Run()
        {
            SDL_SetStringProperty(properties, SDL_PROP_WINDOW_CREATE_TITLE_STRING, Text);
            SDL_SetStringProperty(properties, "name", Text);
            SDL_SetStringProperty(properties, "name"u8, "value"u8);
            SDL_SetNumberProperty(properties, SDL_PROP_WINDOW_CREATE_WIDTH_NUMBER, 1);
            SDL_GetNumberProperty(properties, SDL_PROP_WINDOW_CREATE_WIDTH_NUMBER, 0);
            SDL_GetStringProperty_(properties, (byte*)SDL_PROP_WINDOW_CREATE_TITLE_STRING, null);
            SDL_SetHint(SDL_HINT_APP_NAME, Text);

            int width, height;
            SDL_SetWindowTitle(window, Text);
            SDL_GetWindowSize(window, &width, &height);
            SDL_GetWindowFlags(window);

            var e = new SDL_Event { type = SDL_EventType.SDL_EVENT_USER };
            SDL_PushEvent(&e);
            while (SDL_PollEvent(&e))
            {
            }

            SDL_GetWindowSize(window, out width, out height);
            SDL_SetTextInputArea(window, new SDL_Rect { w = width }, 0);
            SDL_PushEvent(ref e);
            while (SDL_PollEvent(out e))
            {
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnProperty(void* userdata, SDL_PropertiesID props, byte* name) => _count++;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnCleanup(void* userdata, void* value) => _count = (int)value;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnHint(void* userdata, byte* name, byte* oldValue, byte* newValue) => _text = Marshal.PtrToStringUTF8((nint)newValue);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte OnEvent(void* userdata, SDL_Event* e)
    {
        if (e->type == (SDL_EventType)(uint)userdata)
        {
            _count = e->user.code;
        }
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnThread(void* data) => (int)data;
}

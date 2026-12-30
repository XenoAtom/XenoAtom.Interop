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
        SdlSession.RequireLibrary();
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
        SdlSession.RequireLibrary();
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
    public void Text_ThatSdlAllocates_IsAString()
    {
        using var session = new SdlSession();
        Assert.IsTrue(SDL_SetClipboardText(Text), SDL_GetError());
        Assert.AreEqual(Text, SDL_GetClipboardText());
        Assert.IsTrue(SDL_SetClipboardText("utf-8"u8), SDL_GetError());
        Assert.AreEqual("utf-8", SDL_GetClipboardText());
    }

    [TestMethod]
    public void Error_IsAString()
    {
        SdlSession.RequireLibrary();
        SDL_SetError("100%% wrong");
        Assert.AreEqual("100% wrong", SDL_GetError());
        SDL_ClearError();
        Assert.AreEqual("", SDL_GetError());
    }

    [TestMethod]
    public void Thread_AndProcess_Run()
    {
        SdlSession.RequireLibrary();
        int status;
        var thread = SDL_CreateThread(new(&OnThread), "thread"u8, (void*)7);
        Assert.AreNotEqual(0, thread.Handle, SDL_GetError());
        SDL_WaitThread(thread, &status);
        Assert.AreEqual(7, status);

        string[] args = OperatingSystem.IsWindows() ? ["cmd.exe", "/c", "echo hello"] : ["/bin/echo", "hello"];
        var process = SDL_CreateProcess(args, true);
        Assert.AreNotEqual(0, process.Handle, SDL_GetError());
        nuint size;
        var output = SDL_ReadProcess(process, &size, &status);
        Assert.AreEqual("hello", Marshal.PtrToStringUTF8((nint)output, (int)size).Trim());
        Assert.AreEqual(0, status);
        SDL_free(output);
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

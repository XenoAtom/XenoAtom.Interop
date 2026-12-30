// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using static XenoAtom.Interop.accesskit;

namespace XenoAtom.Interop.AdapterCheck;

/// <summary>
/// The adapter for NSAccessibility, with a view without a window: this asks its elements what VoiceOver asks them.
/// </summary>
internal static unsafe partial class MacCheck
{
    public static void Run()
    {
        NSApplicationLoad();
        var pool = objc_autoreleasePoolPush();
        var view = Send(Send(objc_getClass("NSView"), "alloc"), "init");

        var adapter = accesskit_macos_adapter_new((void*)view, false, new(&Program.OnAction), null);

        // Nobody asked for the tree yet
        Program.Expect(default, accesskit_macos_adapter_update_if_active(adapter, new(&Program.OnUpdate), null));
        Program.Expect(0, Program.Activations);

        var button = GetButton(adapter);
        Program.Expect(1, Program.Activations);
        Program.Expect("AXButton", GetString(Send(button, "accessibilityRole")));
        Program.Expect("Save", GetName(button));

        Send(button, "accessibilityPerformPress");
        Program.Expect(1, Program.Actions.Count);
        Program.Expect((accesskit_action.ACCESSKIT_ACTION_CLICK, Program.ButtonId), Program.Actions[0]);

        Program.Label = "Saved";
        var events = accesskit_macos_adapter_update_if_active(adapter, new(&Program.OnUpdate), null);
        Program.Expect(true, events != default);
        accesskit_macos_queued_events_raise(events);
        Program.Expect("Saved", GetName(GetButton(adapter)));
        Program.Expect(1, Program.Activations);

        accesskit_macos_adapter_free(adapter);
        Send(view, "release");
        objc_autoreleasePoolPop(pool);
    }

    private static nint GetButton(accesskit_macos_adapter adapter)
    {
        var children = (nint)accesskit_macos_adapter_view_children(adapter, new(&Program.OnActivation), null);
        var first = Send(children, "firstObject");
        // The window of the tree has the button
        return GetString(Send(first, "accessibilityRole")) == "AXButton" ? first : Send(Send(first, "accessibilityChildren"), "firstObject");
    }

    // AppKit reads the name of a button from its title or its label
    private static string? GetName(nint element) => GetString(Send(element, "accessibilityTitle")) is { Length: > 0 } title ? title : GetString(Send(element, "accessibilityLabel"));

    private static string? GetString(nint text) => text == 0 ? null : Marshal.PtrToStringUTF8(Send(text, "UTF8String"));

    private static nint Send(nint target, string selector) => objc_msgSend(target, sel_registerName(selector));

    [LibraryImport("/System/Library/Frameworks/AppKit.framework/AppKit")]
    private static partial byte NSApplicationLoad();

    [LibraryImport("libobjc.dylib", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint objc_getClass(string name);

    [LibraryImport("libobjc.dylib", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint sel_registerName(string name);

    [LibraryImport("libobjc.dylib")]
    private static partial nint objc_msgSend(nint target, nint selector);

    [LibraryImport("libobjc.dylib")]
    private static partial nint objc_autoreleasePoolPush();

    [LibraryImport("libobjc.dylib")]
    private static partial void objc_autoreleasePoolPop(nint pool);
}

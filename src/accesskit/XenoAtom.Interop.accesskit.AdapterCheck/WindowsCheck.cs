// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using static XenoAtom.Interop.accesskit;

namespace XenoAtom.Interop.AdapterCheck;

/// <summary>
/// The adapter for UI Automation, with a hidden window: it gets the message that a screen reader sends.
/// </summary>
internal static unsafe partial class WindowsCheck
{
    private const int UiaRootObjectId = -25;

    public static void Run()
    {
        fixed (char* className = "STATIC")
        {
            var window = CreateWindowExW(0, className, null, 0, 0, 0, 200, 100, null, null, null, null);
            Program.Expect(true, window != null);

            var adapter = accesskit_windows_adapter_new(window, false, new(&Program.OnAction), null);

            // Nobody asked for the tree yet
            Program.Expect(default, accesskit_windows_adapter_update_if_active(adapter, new(&Program.OnUpdate), null));

            var result = accesskit_windows_adapter_handle_wm_getobject(adapter, 0, UiaRootObjectId, new(&Program.OnActivation), null);
            Program.Expect(true, result.has_value);
            Program.Expect(1, Program.Activations);

            Program.Label = "Saved";
            var events = accesskit_windows_adapter_update_if_active(adapter, new(&Program.OnUpdate), null);
            Program.Expect(true, events != default);
            accesskit_windows_queued_events_raise(events);
            Program.Expect(true, accesskit_windows_adapter_debug(adapter)!.Contains("Saved", StringComparison.Ordinal));

            accesskit_windows_adapter_free(adapter);
            DestroyWindow(window);
        }
    }

    [LibraryImport("user32")]
    private static partial void* CreateWindowExW(uint exStyle, char* className, char* windowName, uint style, int x, int y, int width, int height, void* parent, void* menu, void* instance, void* param);

    [LibraryImport("user32")]
    private static partial int DestroyWindow(void* window);
}

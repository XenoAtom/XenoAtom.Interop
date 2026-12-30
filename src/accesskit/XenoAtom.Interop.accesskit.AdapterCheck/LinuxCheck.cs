// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using static XenoAtom.Interop.accesskit;

namespace XenoAtom.Interop.AdapterCheck;

/// <summary>
/// The adapter for AT-SPI. Without a screen reader and without D-Bus it stays inactive, and does not ask for the tree.
/// </summary>
internal static unsafe class LinuxCheck
{
    public static void Run()
    {
        var adapter = CreateAdapter();
        Program.Label = "Saved";
        accesskit_unix_adapter_update_if_active(adapter, new(&Program.OnUpdate), null);
        Program.Expect(true, accesskit_unix_adapter_debug(adapter) is not null);
        accesskit_unix_adapter_free(adapter);
    }

    /// <summary>
    /// A client of AT-SPI presses the button, sees its new name, and presses it again.
    /// </summary>
    public static void RunWithScreenReader()
    {
        var adapter = CreateAdapter();
        WaitForActions(1);
        Program.Expect(1, Program.Activations);
        Program.Label = "Saved";
        accesskit_unix_adapter_update_if_active(adapter, new(&Program.OnUpdate), null);
        WaitForActions(2);
        Program.Expect((accesskit_action.ACCESSKIT_ACTION_CLICK, Program.ButtonId), Program.Actions[1]);
        accesskit_unix_adapter_free(adapter);
    }

    private static accesskit_unix_adapter CreateAdapter()
    {
        var adapter = accesskit_unix_adapter_new(new(&Program.OnActivation), null, new(&Program.OnAction), null, new(&Program.OnDeactivation), null);
        accesskit_unix_adapter_set_root_window_bounds(adapter, new accesskit_rect { x1 = 200, y1 = 100 }, new accesskit_rect { x1 = 200, y1 = 100 });
        accesskit_unix_adapter_update_window_focus_state(adapter, true);
        return adapter;
    }

    private static void WaitForActions(int count)
    {
        Program.Expect(true, SpinWait.SpinUntil(() =>
        {
            lock (Program.Actions)
            {
                return Program.Actions.Count >= count;
            }
        }, TimeSpan.FromSeconds(30)));
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using XenoAtom.Interop;
using static XenoAtom.Interop.accesskit;

namespace XenoAtom.Interop.AdapterCheck;

/// <summary>
/// Gives a tree with one button to the adapter of the system, changes it, and frees everything, several times.
/// It writes "ok" at the end.
/// </summary>
/// <remarks>
/// With the argument <c>--screen-reader</c> on Linux, it waits for a client of AT-SPI, see <c>screen-reader.py</c>.
/// </remarks>
internal static unsafe class Program
{
    internal const ulong WindowId = 1;
    internal const ulong ButtonId = 2;

    internal static string Label = "Save";
    internal static int Activations;
    internal static readonly List<(accesskit_action Action, ulong Target)> Actions = [];

    private static int Main(string[] args)
    {
        if (args is ["--screen-reader"])
        {
            LinuxCheck.RunWithScreenReader();
            Console.WriteLine("ok");
            return 0;
        }

        for (var i = 0; i < 10; i++)
        {
            Label = "Save";
            Activations = 0;
            Actions.Clear();

            if (OperatingSystem.IsMacOS())
            {
                MacCheck.Run();
            }
            else if (OperatingSystem.IsWindows())
            {
                WindowsCheck.Run();
            }
            else
            {
                LinuxCheck.Run();
            }
        }

        Console.WriteLine("ok");
        return 0;
    }

    internal static void Expect<T>(T expected, T actual, [CallerArgumentExpression(nameof(actual))] string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"{what} is {actual} instead of {expected}");
        }
    }

    internal static accesskit_tree_update CreateTree()
    {
        var window = accesskit_node_new(accesskit_role.ACCESSKIT_ROLE_WINDOW);
        accesskit_node_set_children(window, [ButtonId]);

        var update = accesskit_tree_update_with_capacity_and_focus(2, ButtonId);
        accesskit_tree_update_set_tree_info(update, accesskit_tree_info_new(WindowId));
        accesskit_tree_update_push_node(update, WindowId, window);
        accesskit_tree_update_push_node(update, ButtonId, CreateButton());
        return update;
    }

    private static accesskit_node CreateButton()
    {
        var button = accesskit_node_new(accesskit_role.ACCESSKIT_ROLE_BUTTON);
        accesskit_node_set_label(button, Label);
        accesskit_node_set_bounds(button, new accesskit_rect { x0 = 10, y0 = 10, x1 = 110, y1 = 40 });
        accesskit_node_add_action(button, accesskit_action.ACCESSKIT_ACTION_CLICK);
        accesskit_node_add_action(button, accesskit_action.ACCESSKIT_ACTION_FOCUS);
        return button;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static accesskit_tree_update OnActivation(void* userData)
    {
        Interlocked.Increment(ref Activations);
        return CreateTree();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static accesskit_tree_update OnUpdate(void* userData)
    {
        var update = accesskit_tree_update_with_focus(ButtonId);
        accesskit_tree_update_push_node(update, ButtonId, CreateButton());
        return update;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static void OnAction(accesskit_action_request* request, void* userData)
    {
        lock (Actions)
        {
            Actions.Add((request->action, request->target_node));
        }
        accesskit_action_request_free(request);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static void OnDeactivation(void* userData)
    {
    }
}

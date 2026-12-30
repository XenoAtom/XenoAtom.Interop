// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.accesskit;

/// <summary>
/// The sizes that a C compiler gives on a system with 64 bits.
/// </summary>
[TestClass]
public unsafe class AbiLayoutTests
{
    [TestMethod]
    public void Structures_HaveTheSizeOfC()
    {
        if (!Environment.Is64BitProcess)
        {
            Assert.Inconclusive("The sizes are for 64 bits.");
        }

        Assert.AreEqual(16, sizeof(accesskit_node_ids));
        Assert.AreEqual(16, sizeof(accesskit_opt_node_id));
        Assert.AreEqual(16, sizeof(accesskit_tree_id));
        Assert.AreEqual(17, sizeof(accesskit_opt_tree_id));
        Assert.AreEqual(16, sizeof(accesskit_opt_double));
        Assert.AreEqual(8, sizeof(accesskit_opt_float));
        Assert.AreEqual(16, sizeof(accesskit_opt_index));
        Assert.AreEqual(5, sizeof(accesskit_opt_color));
        Assert.AreEqual(6, sizeof(accesskit_opt_text_decoration));
        Assert.AreEqual(24, sizeof(accesskit_opt_coords));
        Assert.AreEqual(48, sizeof(accesskit_affine));
        Assert.AreEqual(40, sizeof(accesskit_opt_rect));
        Assert.AreEqual(40, sizeof(accesskit_opt_text_selection));
        Assert.AreEqual(2, sizeof(accesskit_opt_bool));
        Assert.AreEqual(2, sizeof(accesskit_opt_toggled));
        Assert.AreEqual(40, sizeof(accesskit_action_data));
        Assert.AreEqual(48, sizeof(accesskit_opt_action_data));
        Assert.AreEqual(80, sizeof(accesskit_action_request));
    }

    [TestMethod]
    public void ActionRequest_HasTheOffsetsOfC()
    {
        // The request that a screen reader sends for a slider, byte by byte
        var bytes = stackalloc byte[80];
        new Span<byte>(bytes, 80).Clear();
        bytes[0] = (byte)accesskit_action.ACCESSKIT_ACTION_SET_VALUE;
        *(ulong*)(bytes + 24) = 42;
        bytes[32] = 1;
        *(uint*)(bytes + 40) = (uint)accesskit_action_data_Tag.ACCESSKIT_ACTION_DATA_NUMERIC_VALUE;
        *(double*)(bytes + 48) = 0.75;

        var request = (accesskit_action_request*)bytes;
        Assert.AreEqual(accesskit_action.ACCESSKIT_ACTION_SET_VALUE, request->action);
        Assert.AreEqual(42ul, request->target_node);
        Assert.IsTrue(request->data.has_value);
        Assert.AreEqual(accesskit_action_data_Tag.ACCESSKIT_ACTION_DATA_NUMERIC_VALUE, request->data.value.tag);
        Assert.AreEqual(0.75, request->data.value.numeric_value);

        *(uint*)(bytes + 40) = (uint)accesskit_action_data_Tag.ACCESSKIT_ACTION_DATA_SET_TEXT_SELECTION;
        *(ulong*)(bytes + 48) = 7;
        *(ulong*)(bytes + 56) = 1;
        *(ulong*)(bytes + 64) = 8;
        *(ulong*)(bytes + 72) = 2;
        var selection = request->data.value.set_text_selection;
        Assert.AreEqual((7ul, (nuint)1, 8ul, (nuint)2), (selection.anchor.node, selection.anchor.character_index, selection.focus.node, selection.focus.character_index));
    }
}

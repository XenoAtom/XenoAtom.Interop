// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.accesskit;

[TestClass]
public unsafe class NodeTests
{
    [TestInitialize]
    public void Initialize() => NativeLibraryTests.RequireLibrary();

    [TestMethod]
    public void Texts_AreCharactersOrUtf8()
    {
        var node = accesskit_node_new(accesskit_role.ACCESSKIT_ROLE_BUTTON);
        Assert.AreEqual(accesskit_role.ACCESSKIT_ROLE_BUTTON, accesskit_node_role(node));
        Assert.IsNull(accesskit_node_label(node));

        accesskit_node_set_label(node, "Größe 日本 🎉");
        Assert.AreEqual("Größe 日本 🎉", accesskit_node_label(node));

        accesskit_node_set_label(node, "Größe"u8);
        Assert.AreEqual("Größe", accesskit_node_label(node));

        // Longer than the buffer on the stack
        var longText = new string('é', 1000);
        accesskit_node_set_value(node, longText);
        Assert.AreEqual(longText, accesskit_node_value(node));

        // A text without characters is not the same as no text
        accesskit_node_set_label(node, ReadOnlySpan<char>.Empty);
        Assert.AreEqual("", accesskit_node_label(node));
        accesskit_node_set_value(node, ReadOnlySpan<byte>.Empty);
        Assert.AreEqual("", accesskit_node_value(node));
        accesskit_node_clear_label(node);
        Assert.IsNull(accesskit_node_label(node));

        accesskit_node_free(node);
    }

    [TestMethod]
    public void Arrays_AreSpans()
    {
        var node = accesskit_node_new(accesskit_role.ACCESSKIT_ROLE_LIST);
        accesskit_node_set_children(node, [3, 2, ulong.MaxValue]);
        var children = accesskit_node_children(node);
        CollectionAssert.AreEqual(new ulong[] { 3, 2, ulong.MaxValue }, new ReadOnlySpan<ulong>(children.values, (int)children.length).ToArray());

        accesskit_node_set_children(node, []);
        Assert.AreEqual((nuint)0, accesskit_node_children(node).length);

        accesskit_node_set_character_lengths(node, [1, 2, 4]);
        var lengths = accesskit_node_character_lengths(node);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 4 }, new ReadOnlySpan<byte>(lengths.values, (int)lengths.length).ToArray());

        accesskit_node_free(node);
    }

    [TestMethod]
    public void Values_ComeBack()
    {
        var node = accesskit_node_new(accesskit_role.ACCESSKIT_ROLE_CHECK_BOX);

        Assert.IsFalse(accesskit_node_is_disabled(node));
        accesskit_node_set_disabled(node);
        Assert.IsTrue(accesskit_node_is_disabled(node));

        Assert.IsFalse(accesskit_node_toggled(node).has_value);
        accesskit_node_set_toggled(node, accesskit_toggled.ACCESSKIT_TOGGLED_MIXED);
        Assert.IsTrue(accesskit_node_toggled(node).has_value);
        Assert.AreEqual(accesskit_toggled.ACCESSKIT_TOGGLED_MIXED, accesskit_node_toggled(node).value);

        accesskit_node_set_bounds(node, new accesskit_rect { x0 = 1, y0 = 2, x1 = 3, y1 = 4.5 });
        var bounds = accesskit_node_bounds(node);
        Assert.IsTrue(bounds.has_value);
        Assert.AreEqual((1d, 2d, 3d, 4.5d), (bounds.value.x0, bounds.value.y0, bounds.value.x1, bounds.value.y1));

        accesskit_node_set_numeric_value(node, 0.25);
        Assert.AreEqual(0.25, accesskit_node_numeric_value(node).value);

        accesskit_node_add_action(node, accesskit_action.ACCESSKIT_ACTION_CLICK);
        Assert.IsTrue(accesskit_node_supports_action(node, accesskit_action.ACCESSKIT_ACTION_CLICK));
        Assert.IsFalse(accesskit_node_supports_action(node, accesskit_action.ACCESSKIT_ACTION_FOCUS));

        accesskit_node_set_text_selection(node, new accesskit_text_selection
        {
            anchor = new accesskit_text_position { node = 5, character_index = 1 },
            focus = new accesskit_text_position { node = 6, character_index = 2 },
        });
        var selection = accesskit_node_text_selection(node);
        Assert.IsTrue(selection.has_value);
        Assert.AreEqual((5ul, (nuint)1, 6ul, (nuint)2), (selection.value.anchor.node, selection.value.anchor.character_index, selection.value.focus.node, selection.value.focus.character_index));

        accesskit_node_free(node);
    }

    [TestMethod]
    public void TreeUpdate_OwnsItsNodes()
    {
        for (var i = 0; i < 100; i++)
        {
            var window = accesskit_node_new(accesskit_role.ACCESSKIT_ROLE_WINDOW);
            accesskit_node_push_child(window, 2);
            var button = accesskit_node_new(accesskit_role.ACCESSKIT_ROLE_BUTTON);
            accesskit_node_set_label(button, "Save");

            var update = accesskit_tree_update_with_capacity_and_focus(2, 2);
            accesskit_tree_update_set_tree_info(update, accesskit_tree_info_new(1));
            accesskit_tree_update_push_node(update, 1, window);
            accesskit_tree_update_push_node(update, 2, button);

            var text = accesskit_tree_update_debug(update)!;
            StringAssert.Contains(text, "Button");
            StringAssert.Contains(text, "Save");
            accesskit_tree_update_free(update);
        }
    }

    [TestMethod]
    public void RootOfTheTrees_IsTheOneOfTheLibrary()
    {
        // A variable of the library, which the binding has as a constant
        var library = NativeLibrary.Load(NativeLibraryName, typeof(accesskit).Assembly, null);
        var root = *(accesskit_tree_id*)NativeLibrary.GetExport(library, "ACCESSKIT_TREE_ID_ROOT");
        var expected = ACCESSKIT_TREE_ID_ROOT;
        Assert.IsTrue(new ReadOnlySpan<byte>(&root, sizeof(accesskit_tree_id)).SequenceEqual(new ReadOnlySpan<byte>(&expected, sizeof(accesskit_tree_id))));
    }

    private static string NativeLibraryName => OperatingSystem.IsWindows() ? "accesskit.dll" : OperatingSystem.IsMacOS() ? "libaccesskit.dylib" : "libaccesskit.so";

    [TestMethod]
    public void Functions_AreAllInTheLibraryOfTheirSystem()
    {
        var library = NativeLibrary.Load(NativeLibraryName, typeof(accesskit).Assembly, null);
        var system = OperatingSystem.IsWindows() ? "accesskit_windows_" : OperatingSystem.IsMacOS() ? "accesskit_macos_" : "accesskit_unix_";
        string[] systems = ["accesskit_windows_", "accesskit_macos_", "accesskit_unix_"];

        var count = 0;
        foreach (var method in typeof(accesskit).GetMethods())
        {
            if (method.GetCustomAttributes(typeof(System.CodeDom.Compiler.GeneratedCodeAttribute), false).Length == 0 && !method.IsDefined(typeof(DllImportAttribute), false))
            {
                continue;
            }

            var name = method.Name.TrimEnd('_');
            if (systems.Any(x => name.StartsWith(x, StringComparison.Ordinal)) && !name.StartsWith(system, StringComparison.Ordinal))
            {
                continue;
            }

            count++;
            Assert.IsTrue(NativeLibrary.TryGetExport(library, name, out _), name);
        }

        Assert.IsGreaterThan(400, count);
    }
}

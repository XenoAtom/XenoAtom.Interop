// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop;

/// <summary>
/// This class is a C# representation of the C API of AccessKit.
/// </summary>
[SuppressMessage("ReSharper", "InconsistentNaming")]
public static unsafe partial class accesskit
{
    private const DllImportSearchPath DefaultDllImportSearchPath = DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.UserDirectories | DllImportSearchPath.UseDllDirectoryForDependencies;

    private const string LibraryName = "accesskit";

    private static nint _library;

    /// <summary>
    /// Set the resolver for the accesskit native library.
    /// </summary>
    static accesskit()
    {
        NativeLibrary.SetDllImportResolver(typeof(accesskit).Assembly, ResolveLibrary);
    }

    /// <summary>
    /// Gets or sets a function that loads the native library, to use another one than the library of this package.
    /// </summary>
    /// <remarks>
    /// Set it before the first call to AccessKit: a function that was called once keeps its library.
    /// The library of this package is used if this function returns <see cref="IntPtr.Zero"/>.
    /// </remarks>
    public static DllImportResolver? AccesskitDllImporterResolver { get; set; }

    /// <summary>
    /// Loads the native library, if there is one for this system. Without it, each call throws a <see cref="DllNotFoundException"/>.
    /// </summary>
    /// <returns><c>false</c> if there is no library, or if the system can't load it.</returns>
    /// <remarks>
    /// The package has a library for Windows (x64, x86, Arm64), macOS (x64, Arm64), and Linux with glibc or musl (x64, Arm64).
    /// The one for Linux x64 needs glibc 2.34: Debian 11 and Ubuntu 20.04 have an older one, and can't load it.
    /// </remarks>
    public static bool TryLoad() => ResolveLibrary(LibraryName, typeof(accesskit).Assembly, null) != 0;

    /// <summary>
    /// The identifier of the main tree of a window, with zero in each byte.
    /// </summary>
    public static accesskit_tree_id ACCESSKIT_TREE_ID_ROOT => default;

    // The runtime calls the resolver once for each native function. Two threads can both load the library: they get the same handle.
    private static nint ResolveLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName != LibraryName)
        {
            return 0;
        }

        if (_library == 0)
        {
            var library = AccesskitDllImporterResolver?.Invoke(libraryName, assembly, searchPath) ?? 0;
            if (library == 0)
            {
                NativeLibrary.TryLoad(LibraryName, assembly, DefaultDllImportSearchPath, out library);
            }

            _library = library;
        }

        return _library;
    }

    // The members of the union, with their names in C: the generated ones have the names of its unnamed parts
    partial struct accesskit_action_data
    {
        /// <summary>The number of the action, for <see cref="ACCESSKIT_ACTION_DATA_CUSTOM_ACTION"/>.</summary>
        public readonly int custom_action => accesskit_action_data__field_1.accesskit_action_data__union_0__field_0.custom_action;

        /// <summary>The text in UTF-8, for <see cref="ACCESSKIT_ACTION_DATA_VALUE"/>. <see cref="accesskit_action_request_free"/> frees it with the request.</summary>
        public readonly byte* value => accesskit_action_data__field_1.accesskit_action_data__union_0__field_1.value;

        /// <summary>The number, for <see cref="ACCESSKIT_ACTION_DATA_NUMERIC_VALUE"/>.</summary>
        public readonly double numeric_value => accesskit_action_data__field_1.accesskit_action_data__union_0__field_2.numeric_value;

        /// <summary>The unit, for <see cref="ACCESSKIT_ACTION_DATA_SCROLL_UNIT"/>.</summary>
        public readonly accesskit_scroll_unit scroll_unit => accesskit_action_data__field_1.accesskit_action_data__union_0__field_3.scroll_unit;

        /// <summary>The place, for <see cref="ACCESSKIT_ACTION_DATA_SCROLL_HINT"/>.</summary>
        public readonly accesskit_scroll_hint scroll_hint => accesskit_action_data__field_1.accesskit_action_data__union_0__field_4.scroll_hint;

        /// <summary>The point, for <see cref="ACCESSKIT_ACTION_DATA_SCROLL_TO_POINT"/>.</summary>
        public readonly accesskit_point scroll_to_point => accesskit_action_data__field_1.accesskit_action_data__union_0__field_5.scroll_to_point;

        /// <summary>The offset, for <see cref="ACCESSKIT_ACTION_DATA_SET_SCROLL_OFFSET"/>.</summary>
        public readonly accesskit_point set_scroll_offset => accesskit_action_data__field_1.accesskit_action_data__union_0__field_6.set_scroll_offset;

        /// <summary>The selection, for <see cref="ACCESSKIT_ACTION_DATA_SET_TEXT_SELECTION"/>.</summary>
        public readonly accesskit_text_selection set_text_selection => accesskit_action_data__field_1.accesskit_action_data__union_0__field_7.set_text_selection;
    }
}

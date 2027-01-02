// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop;

/// <summary>
/// This class is a C# representation of the HarfBuzz library.
/// </summary>
[SuppressMessage("ReSharper", "InconsistentNaming")]
public static unsafe partial class harfbuzz
{
    private const DllImportSearchPath DefaultDllImportSearchPath = DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.UserDirectories | DllImportSearchPath.UseDllDirectoryForDependencies;

    /// <summary>
    /// The library of this package. No other library has this name, so an application never gets another one in its place.
    /// </summary>
    /// <remarks>
    /// The targets of the package have this name too, to link the static library with NativeAOT. Then the resolver is not called.
    /// </remarks>
    private const string LibraryName = "xenoatom_harfbuzz";

    /// <summary>
    /// The library of the system. It is also the name that <see cref="HarfbuzzDllImporterResolver"/> is called with.
    /// </summary>
    private const string LibraryNameSystem = "harfbuzz";

    /// <summary>
    /// The library of the packages HarfBuzzSharp.NativeAssets.*, for a system that this package has no library for.
    /// </summary>
    private const string LibraryNameHarfBuzzSharp = "libHarfBuzzSharp";

    private static nint _defaultLibrary;

    /// <summary>
    /// Set the resolver for the harfbuzz native library.
    /// </summary>
    static harfbuzz()
    {
        NativeLibrary.SetDllImportResolver(typeof(harfbuzz).Assembly, ResolveLibrary);
    }

    /// <summary>
    /// Gets or sets a function that loads the native library, to use another one than the library of this package.
    /// </summary>
    /// <remarks>
    /// Set it before the first call to HarfBuzz: a function that was called once keeps its library.
    /// The library of this package is used if this function returns <see cref="IntPtr.Zero"/>. It is not called when NativeAOT links HarfBuzz into the
    /// executable: the property <c>XenoAtomInteropHarfbuzzStaticLinking</c> of the project turns this off.
    /// </remarks>
    public static DllImportResolver? HarfbuzzDllImporterResolver { get; set; }

    // The runtime calls the resolver once for each native function. Two threads can both load the default library: they get the same handle.
    private static nint ResolveLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName != LibraryName)
        {
            return 0;
        }

        var library = HarfbuzzDllImporterResolver?.Invoke(LibraryNameSystem, assembly, searchPath) ?? 0;
        if (library != 0)
        {
            return library;
        }

        if (_defaultLibrary == 0)
        {
            foreach (var name in GetDefaultLibraryNames())
            {
                if (NativeLibrary.TryLoad(name, assembly, DefaultDllImportSearchPath, out library))
                {
                    _defaultLibrary = library;
                    break;
                }
            }
        }

        return _defaultLibrary;
    }

    private static string[] GetDefaultLibraryNames()
    {
        if (OperatingSystem.IsWindows())
        {
            return [LibraryName, LibraryNameHarfBuzzSharp, LibraryNameSystem, "libharfbuzz-0"];
        }

        return OperatingSystem.IsMacOS()
            ? [LibraryName, LibraryNameHarfBuzzSharp, "libharfbuzz.0.dylib", LibraryNameSystem]
            : [LibraryName, LibraryNameHarfBuzzSharp, "libharfbuzz.so.0", LibraryNameSystem];
    }

    /// <summary>
    /// An unset <see cref="hb_language_t"/>.
    /// </summary>
    public static hb_language_t HB_LANGUAGE_INVALID => default;

    /// <summary>
    /// The default <see cref="hb_segment_properties_t"/> of a new buffer: no direction, no script and no language.
    /// </summary>
    public static hb_segment_properties_t HB_SEGMENT_PROPERTIES_DEFAULT => default;

    /// <summary>
    /// The default <see cref="hb_draw_state_t"/> at the start of a drawing.
    /// </summary>
    public static hb_draw_state_t HB_DRAW_STATE_DEFAULT => default;

    /// <summary>
    /// Constructs an <see cref="hb_tag_t"/> from four characters: <c>HB_TAG('k', 'e', 'r', 'n')</c>.
    /// </summary>
    /// <param name="c1">The 1st character of the tag.</param>
    /// <param name="c2">The 2nd character of the tag.</param>
    /// <param name="c3">The 3rd character of the tag.</param>
    /// <param name="c4">The 4th character of the tag.</param>
    /// <returns>The tag. Only the lower 8 bits of each character are used.</returns>
    public static hb_tag_t HB_TAG(char c1, char c2, char c3, char c4)
        => new(((uint)(byte)c1 << 24) | ((uint)(byte)c2 << 16) | ((uint)(byte)c3 << 8) | (byte)c4);

    /// <summary>
    /// Extracts the four characters of an <see cref="hb_tag_t"/>.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <returns>The four characters.</returns>
    public static (byte c1, byte c2, byte c3, byte c4) HB_UNTAG(hb_tag_t tag)
        => ((byte)(tag.Value >> 24), (byte)(tag.Value >> 16), (byte)(tag.Value >> 8), (byte)tag.Value);

    /// <summary>
    /// Constructs an <see cref="hb_color_t"/> from its four channels. Note the order: blue, green, red, alpha.
    /// </summary>
    /// <param name="b">The blue channel.</param>
    /// <param name="g">The green channel.</param>
    /// <param name="r">The red channel.</param>
    /// <param name="a">The alpha channel.</param>
    /// <returns>The color.</returns>
    public static hb_color_t HB_COLOR(byte b, byte g, byte r, byte a)
        => new(((uint)b << 24) | ((uint)g << 16) | ((uint)r << 8) | a);

    /// <summary>
    /// Tests whether a text direction is valid.
    /// </summary>
    /// <param name="dir">The direction to test.</param>
    /// <returns><c>true</c> if the direction is one of the four directions of a text.</returns>
    public static bool HB_DIRECTION_IS_VALID(hb_direction_t dir) => ((uint)dir & ~3U) == 4;

    /// <summary>
    /// Tests whether a text direction is horizontal. Requires that the direction is valid.
    /// </summary>
    /// <param name="dir">The direction to test.</param>
    /// <returns><c>true</c> if the direction is horizontal.</returns>
    public static bool HB_DIRECTION_IS_HORIZONTAL(hb_direction_t dir) => ((uint)dir & ~1U) == 4;

    /// <summary>
    /// Tests whether a text direction is vertical. Requires that the direction is valid.
    /// </summary>
    /// <param name="dir">The direction to test.</param>
    /// <returns><c>true</c> if the direction is vertical.</returns>
    public static bool HB_DIRECTION_IS_VERTICAL(hb_direction_t dir) => ((uint)dir & ~1U) == 6;

    /// <summary>
    /// Tests whether a text direction moves forward (from left to right, or from top to bottom). Requires that the direction is valid.
    /// </summary>
    /// <param name="dir">The direction to test.</param>
    /// <returns><c>true</c> if the direction is forward.</returns>
    public static bool HB_DIRECTION_IS_FORWARD(hb_direction_t dir) => ((uint)dir & ~2U) == 4;

    /// <summary>
    /// Tests whether a text direction moves backward (from right to left, or from bottom to top). Requires that the direction is valid.
    /// </summary>
    /// <param name="dir">The direction to test.</param>
    /// <returns><c>true</c> if the direction is backward.</returns>
    public static bool HB_DIRECTION_IS_BACKWARD(hb_direction_t dir) => ((uint)dir & ~2U) == 5;

    /// <summary>
    /// Reverses a text direction. Requires that the direction is valid.
    /// </summary>
    /// <param name="dir">The direction to reverse.</param>
    /// <returns>The opposite direction on the same axis.</returns>
    public static hb_direction_t HB_DIRECTION_REVERSE(hb_direction_t dir) => (hb_direction_t)((uint)dir ^ 1);

    /// <summary>
    /// Tests whether a cluster level groups cluster values into monotone order. Requires that the level is valid.
    /// </summary>
    /// <param name="level">The level to test.</param>
    /// <returns><c>true</c> if the cluster values are in monotone order.</returns>
    public static bool HB_BUFFER_CLUSTER_LEVEL_IS_MONOTONE(hb_buffer_cluster_level_t level)
        => level is HB_BUFFER_CLUSTER_LEVEL_MONOTONE_GRAPHEMES or HB_BUFFER_CLUSTER_LEVEL_MONOTONE_CHARACTERS;

    /// <summary>
    /// Tests whether a cluster level groups cluster values by graphemes. Requires that the level is valid.
    /// </summary>
    /// <param name="level">The level to test.</param>
    /// <returns><c>true</c> if the cluster values are grouped by graphemes.</returns>
    public static bool HB_BUFFER_CLUSTER_LEVEL_IS_GRAPHEMES(hb_buffer_cluster_level_t level)
        => level is HB_BUFFER_CLUSTER_LEVEL_MONOTONE_GRAPHEMES or HB_BUFFER_CLUSTER_LEVEL_GRAPHEMES;

    /// <summary>
    /// Tests whether a cluster level does not group cluster values by graphemes. Requires that the level is valid.
    /// </summary>
    /// <param name="level">The level to test.</param>
    /// <returns><c>true</c> if each character has its own cluster value.</returns>
    public static bool HB_BUFFER_CLUSTER_LEVEL_IS_CHARACTERS(hb_buffer_cluster_level_t level)
        => level is HB_BUFFER_CLUSTER_LEVEL_MONOTONE_CHARACTERS or HB_BUFFER_CLUSTER_LEVEL_CHARACTERS;

    /// <summary>
    /// Creates a new blob with a copy of the data. To use the data without a copy, call the function that receives a pointer
    /// and a <see cref="hb_memory_mode_t"/>, or <see cref="hb_blob_create_from_file_or_fail(ReadOnlySpan{char})"/> for a file.
    /// </summary>
    /// <param name="data">The data to copy.</param>
    /// <returns>The new blob, or the empty blob if <paramref name="data"/> is empty or if the memory allocation failed. Destroy with <see cref="hb_blob_destroy"/>.</returns>
    public static hb_blob_t hb_blob_create(ReadOnlySpan<byte> data)
    {
        fixed (byte* data__ = data)
        {
            return hb_blob_create(data__, (uint)data.Length, HB_MEMORY_MODE_DUPLICATE, null, default);
        }
    }

    /// <summary>
    /// Creates a new blob with a copy of the data. To use the data without a copy, call the function that receives a pointer
    /// and a <see cref="hb_memory_mode_t"/>, or <see cref="hb_blob_create_from_file_or_fail(ReadOnlySpan{char})"/> for a file.
    /// </summary>
    /// <param name="data">The data to copy.</param>
    /// <returns>The new blob, or <c>default</c> if the memory allocation failed. Destroy with <see cref="hb_blob_destroy"/>.</returns>
    public static hb_blob_t hb_blob_create_or_fail(ReadOnlySpan<byte> data)
    {
        fixed (byte* data__ = data)
        {
            return hb_blob_create_or_fail(data__, (uint)data.Length, HB_MEMORY_MODE_DUPLICATE, null, default);
        }
    }

    /// <summary>
    /// Deserializes glyphs into a buffer from the textual representation in the format <paramref name="format"/>.
    /// </summary>
    /// <param name="buffer">A buffer without content, or with glyphs.</param>
    /// <param name="buf">The UTF-8 text to deserialize.</param>
    /// <param name="buf_consumed">The number of bytes of <paramref name="buf"/> that were read.</param>
    /// <param name="font">The font to get glyph identifiers from their names, or <c>default</c>.</param>
    /// <param name="format">The format of the text.</param>
    /// <returns><c>true</c> if the full text was read, <c>false</c> otherwise.</returns>
    public static hb_bool_t hb_buffer_deserialize_glyphs(hb_buffer_t buffer, ReadOnlySpan<byte> buf, out uint buf_consumed, hb_font_t font, hb_buffer_serialize_format_t format)
    {
        fixed (byte* buf__ = buf)
        {
            byte* end = buf__;
            var result = hb_buffer_deserialize_glyphs(buffer, buf__, buf.Length, &end, font, format);
            buf_consumed = (uint)(end - buf__);
            return result;
        }
    }

    /// <param name="buffer">A buffer without content, or with glyphs.</param>
    /// <param name="buf">The text to deserialize.</param>
    /// <param name="buf_consumed">The number of characters of <paramref name="buf"/> that were read.</param>
    /// <param name="font">The font to get glyph identifiers from their names, or <c>default</c>.</param>
    /// <param name="format">The format of the text.</param>
    /// <inheritdoc cref="hb_buffer_deserialize_glyphs(hb_buffer_t, ReadOnlySpan{byte}, out uint, hb_font_t, hb_buffer_serialize_format_t)"/>
    public static hb_bool_t hb_buffer_deserialize_glyphs(hb_buffer_t buffer, ReadOnlySpan<char> buf, out uint buf_consumed, hb_font_t font, hb_buffer_serialize_format_t format)
    {
        scoped Utf8CustomMarshaller.ManagedToUnmanagedIn marshaller = new();
        try
        {
            marshaller.FromManaged(buf, stackalloc byte[Utf8CustomMarshaller.ManagedToUnmanagedIn.BufferSize]);
            var utf8 = marshaller.ToUnmanaged();
            var result = hb_buffer_deserialize_glyphs(buffer, new ReadOnlySpan<byte>(utf8, marshaller.Length), out var byteCount, font, format);
            buf_consumed = GetCharCount(utf8, byteCount);
            return result;
        }
        finally
        {
            marshaller.Free();
        }
    }

    /// <summary>
    /// Deserializes Unicode code points into a buffer from the textual representation in the format <paramref name="format"/>.
    /// </summary>
    /// <param name="buffer">A buffer without content, or with Unicode code points.</param>
    /// <param name="buf">The UTF-8 text to deserialize.</param>
    /// <param name="buf_consumed">The number of bytes of <paramref name="buf"/> that were read.</param>
    /// <param name="format">The format of the text.</param>
    /// <returns><c>true</c> if the full text was read, <c>false</c> otherwise.</returns>
    public static hb_bool_t hb_buffer_deserialize_unicode(hb_buffer_t buffer, ReadOnlySpan<byte> buf, out uint buf_consumed, hb_buffer_serialize_format_t format)
    {
        fixed (byte* buf__ = buf)
        {
            byte* end = buf__;
            var result = hb_buffer_deserialize_unicode(buffer, buf__, buf.Length, &end, format);
            buf_consumed = (uint)(end - buf__);
            return result;
        }
    }

    /// <param name="buffer">A buffer without content, or with Unicode code points.</param>
    /// <param name="buf">The text to deserialize.</param>
    /// <param name="buf_consumed">The number of characters of <paramref name="buf"/> that were read.</param>
    /// <param name="format">The format of the text.</param>
    /// <inheritdoc cref="hb_buffer_deserialize_unicode(hb_buffer_t, ReadOnlySpan{byte}, out uint, hb_buffer_serialize_format_t)"/>
    public static hb_bool_t hb_buffer_deserialize_unicode(hb_buffer_t buffer, ReadOnlySpan<char> buf, out uint buf_consumed, hb_buffer_serialize_format_t format)
    {
        scoped Utf8CustomMarshaller.ManagedToUnmanagedIn marshaller = new();
        try
        {
            marshaller.FromManaged(buf, stackalloc byte[Utf8CustomMarshaller.ManagedToUnmanagedIn.BufferSize]);
            var utf8 = marshaller.ToUnmanaged();
            var result = hb_buffer_deserialize_unicode(buffer, new ReadOnlySpan<byte>(utf8, marshaller.Length), out var byteCount, format);
            buf_consumed = GetCharCount(utf8, byteCount);
            return result;
        }
        finally
        {
            marshaller.Free();
        }
    }

    partial record struct hb_bool_t
    {
        /// <summary>
        /// Converts to a <see cref="bool"/>: any other value than 0 is <c>true</c>.
        /// </summary>
        public static implicit operator bool(hb_bool_t from) => from.Value != 0;

        /// <summary>
        /// Converts from a <see cref="bool"/>.
        /// </summary>
        public static implicit operator hb_bool_t(bool from) => new(from ? 1 : 0);
    }

    partial record struct hb_tag_t
    {
        /// <summary>
        /// Returns the four characters of the tag, or its hexadecimal value if one of them is not a printable ASCII character.
        /// </summary>
        public override string ToString()
        {
            var (c1, c2, c3, c4) = HB_UNTAG(this);
            return IsPrintable(c1) && IsPrintable(c2) && IsPrintable(c3) && IsPrintable(c4)
                ? new string([(char)c1, (char)c2, (char)c3, (char)c4])
                : $"0x{Value:X8}";

            static bool IsPrintable(byte c) => c is >= 0x20 and < 0x7F;
        }
    }

    partial struct hb_feature_t
    {
        /// <summary>
        /// Creates a feature, for the whole buffer by default.
        /// </summary>
        /// <param name="tag">The tag of the feature.</param>
        /// <param name="value">The value of the feature: 0 to disable it, 1 to enable it, or the index of an alternate from 1.</param>
        /// <param name="start">The first cluster that the feature applies to (inclusive).</param>
        /// <param name="end">The cluster that the feature ends at (exclusive).</param>
        public hb_feature_t(hb_tag_t tag, uint value = 1, uint start = HB_FEATURE_GLOBAL_START, uint end = HB_FEATURE_GLOBAL_END)
        {
            this.tag = tag;
            this.value = value;
            this.start = start;
            this.end = end;
        }
    }

    partial struct hb_variation_t
    {
        /// <summary>
        /// Creates the value of a variation axis.
        /// </summary>
        /// <param name="tag">The tag of the axis.</param>
        /// <param name="value">The value of the axis.</param>
        public hb_variation_t(hb_tag_t tag, float value)
        {
            this.tag = tag;
            this.value = value;
        }
    }

    /// <summary>
    /// HarfBuzz silently reduces an item that is not in the text. This is an error of the caller, so it throws.
    /// </summary>
    private static void CheckItem(int length, uint item_offset, int item_length)
    {
        if (item_offset > (uint)length)
        {
            throw new ArgumentOutOfRangeException(nameof(item_offset), item_offset, $"The offset is after the end of the text of length {length}");
        }

        if (item_length < -1 || item_length > length - (int)item_offset)
        {
            throw new ArgumentOutOfRangeException(nameof(item_length), item_length, $"The item at {item_offset} is not in the text of length {length}");
        }
    }

    private static void CheckLength(int length, int minimumLength, string parameterName)
    {
        if (length < minimumLength)
        {
            throw new ArgumentException($"The span has {length} elements, but {minimumLength} are required", parameterName);
        }
    }

    private static uint GetCharCount(byte* utf8, uint length) => (uint)UTF8EncodingRelaxed.Default.GetCharCount(new ReadOnlySpan<byte>(utf8, (int)length));
}

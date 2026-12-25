// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.harfbuzz;

[TestClass]
public class BufferTests
{
    [TestMethod]
    public void AddItem_AddsPartOfTheText()
    {
        var buffer = hb_buffer_create();
        hb_buffer_add_utf16(buffer, "abcdef", 2, 3);
        var infos = hb_buffer_get_glyph_infos(buffer);
        Assert.AreEqual("cde", string.Concat(infos.ToArray().Select(x => (char)x.codepoint)));
        Assert.AreEqual(2u, infos[0].cluster);

        // To the end, and nothing
        hb_buffer_clear_contents(buffer);
        hb_buffer_add_utf16(buffer, "abcdef", 4);
        Assert.AreEqual(2u, hb_buffer_get_length(buffer));
        hb_buffer_add_utf16(buffer, "abcdef", 6);
        hb_buffer_add_utf16(buffer, "");
        hb_buffer_add_utf8(buffer, default);
        Assert.AreEqual(2u, hb_buffer_get_length(buffer));
        hb_buffer_destroy(buffer);
    }

    [TestMethod]
    [DataRow(7u, -1, "item_offset")]
    [DataRow(uint.MaxValue, -1, "item_offset")]
    [DataRow(0u, 7, "item_length")]
    [DataRow(6u, 1, "item_length")]
    [DataRow(4u, int.MaxValue, "item_length")]
    [DataRow(0u, -2, "item_length")]
    public void AddItem_OutsideOfTheText_Throws(uint offset, int length, string parameterName)
    {
        var buffer = hb_buffer_create();
        Check(() => hb_buffer_add_utf8(buffer, "abcdef"u8, offset, length));
        Check(() => hb_buffer_add_utf16(buffer, "abcdef", offset, length));
        Check(() => hb_buffer_add_utf32(buffer, new uint[6], offset, length));
        Check(() => hb_buffer_add_latin1(buffer, new byte[6], offset, length));
        Check(() => hb_buffer_add_codepoints(buffer, new uint[6], offset, length));
        Assert.AreEqual(0u, hb_buffer_get_length(buffer));
        hb_buffer_destroy(buffer);

        void Check(Action action) => Assert.AreEqual(parameterName, Assert.ThrowsExactly<ArgumentOutOfRangeException>(action).ParamName);
    }

    [TestMethod]
    public void GlyphInfos_CanBeChanged()
    {
        var buffer = hb_buffer_create();
        hb_buffer_add_utf16(buffer, "ab");
        hb_buffer_get_glyph_infos(buffer)[1].codepoint = 'z';
        Assert.AreEqual((uint)'z', hb_buffer_get_glyph_infos(buffer)[1].codepoint);
        hb_buffer_reverse(buffer);
        Assert.AreEqual((uint)'z', hb_buffer_get_glyph_infos(buffer)[0].codepoint);
        hb_buffer_destroy(buffer);
    }

    [TestMethod]
    public unsafe void GlyphPositions_AreEmptyWhenUnavailableInMessageCallback()
    {
        using var font = new TestFont(TestFont.Test);
        var buffer = hb_buffer_create();
        try
        {
            int length = -1;
            hb_buffer_set_message_func(buffer, new(&Message), &length, default);
            hb_buffer_add_utf16(buffer, "BAC");
            hb_buffer_guess_segment_properties(buffer);
            hb_shape(font.Font, buffer, []);
            Assert.AreEqual(0, length);
            Assert.AreEqual(3, hb_buffer_get_glyph_positions(buffer).Length);
        }
        finally
        {
            hb_buffer_destroy(buffer);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        static hb_bool_t Message(hb_buffer_t buffer, hb_font_t font, byte* message, void* data)
        {
            // Before positioning, the raw function returns NULL even when the buffer is not empty.
            if (hb_buffer_get_length(buffer) != 0 && !hb_buffer_has_positions(buffer))
            {
                *(int*)data = hb_buffer_get_glyph_positions(buffer).Length;
            }
            return true;
        }
    }

    [TestMethod]
    public void Deserialize_EmptyCharSpan_ConsumesNothing()
    {
        var buffer = hb_buffer_create();
        try
        {
            Assert.IsFalse(hb_buffer_deserialize_glyphs(buffer, ReadOnlySpan<char>.Empty, out var consumed, default, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
            Assert.AreEqual(0u, consumed);
            Assert.IsFalse(hb_buffer_deserialize_unicode(buffer, ReadOnlySpan<char>.Empty, out consumed, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
            Assert.AreEqual(0u, consumed);

            if (NativeLibraryHelper.Version >= new Version(15, 1, 0))
            {
                Assert.IsFalse(hb_buffer_deserialize_glyphs2(buffer, ReadOnlySpan<char>.Empty, out consumed, default, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
                Assert.AreEqual(0u, consumed);
                Assert.IsFalse(hb_buffer_deserialize_unicode2(buffer, ReadOnlySpan<char>.Empty, out consumed, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
                Assert.AreEqual(0u, consumed);
            }
        }
        finally
        {
            hb_buffer_destroy(buffer);
        }
    }

    [TestMethod]
    public void Serialize_ThenDeserialize_GivesTheSameGlyphs()
    {
        using var font = new TestFont(TestFont.Test);
        var buffer = hb_buffer_create();
        hb_buffer_add_utf16(buffer, "BAC");
        hb_buffer_guess_segment_properties(buffer);
        hb_shape(font.Font, buffer, []);

        Span<byte> bytes = stackalloc byte[256];
        var count = hb_buffer_serialize_glyphs(buffer, 0, hb_buffer_get_length(buffer), bytes, out var written, font.Font, HB_BUFFER_SERIALIZE_FORMAT_TEXT, HB_BUFFER_SERIALIZE_FLAG_NO_GLYPH_NAMES);
        Assert.AreEqual(3u, count);
        var text = Encoding.UTF8.GetString(bytes[..(int)written]);
        Assert.AreEqual("[2=0+450|1=1+600|3=2+700]", text);

        // A small buffer receives what fits
        count = hb_buffer_serialize_glyphs(buffer, 0, 3, bytes[..12], out written, font.Font, HB_BUFFER_SERIALIZE_FORMAT_TEXT, HB_BUFFER_SERIALIZE_FLAG_NO_GLYPH_NAMES);
        Assert.AreEqual((1u, "[2=0+450"), (count, Encoding.UTF8.GetString(bytes[..(int)written])));

        // The names of the glyphs need the font. A has a flag: a break before it would lose its kerning.
        var other = hb_buffer_create();
        const string names = "[B=0+450|A=1+600#1|C=2+700]";
        Assert.IsTrue(hb_buffer_deserialize_glyphs(other, names, out var consumed, font.Font, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
        Assert.AreEqual((uint)names.Length, consumed);
        Assert.AreEqual(text, TestFont.GetGlyphs(other));
        Assert.AreEqual(HB_BUFFER_DIFF_FLAG_EQUAL, hb_buffer_diff(buffer, other, uint.MaxValue, 0));
        hb_buffer_destroy(other);
        hb_buffer_destroy(buffer);
    }

    [TestMethod]
    public void Deserialize_InvalidText_TellsWhereItStopped()
    {
        var buffer = hb_buffer_create();
        Assert.IsFalse(hb_buffer_deserialize_glyphs(buffer, "[1=0+10|2=a]", out var consumed, default, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
        Assert.AreEqual(10u, consumed);
        hb_buffer_reset(buffer);

        // HarfBuzz ignores a text that is not a glyph. It has one character and two bytes.
        Assert.IsTrue(hb_buffer_deserialize_glyphs(buffer, "é", out consumed, default, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
        Assert.AreEqual(1u, consumed);
        Assert.IsTrue(hb_buffer_deserialize_glyphs(buffer, "é"u8, out consumed, default, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
        Assert.AreEqual(2u, consumed);
        hb_buffer_reset(buffer);

        Assert.IsTrue(hb_buffer_deserialize_unicode(buffer, "<U+0061=0|U+00E9=1>", out consumed, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
        Assert.AreEqual(19u, consumed);
        CollectionAssert.AreEqual(new uint[] { 0x61, 0xE9 }, hb_buffer_get_glyph_infos(buffer).ToArray().Select(x => x.codepoint).ToArray());
        hb_buffer_reset(buffer);

        Assert.IsTrue(hb_buffer_deserialize_unicode(buffer, "<U+0061=0|U+00E9=1>"u8, out consumed, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
        Assert.AreEqual(19u, consumed);
        Assert.AreEqual(2u, hb_buffer_get_length(buffer));
        hb_buffer_destroy(buffer);
    }

    [TestMethod]
    public void Deserialize2_GivesTheSameGlyphs()
    {
        var buffer = hb_buffer_create();
        if (NativeLibraryHelper.Version < new Version(15, 1, 0))
        {
            // The function is not in the library: only this call fails
            Assert.ThrowsExactly<EntryPointNotFoundException>(() => hb_buffer_deserialize_glyphs2(buffer, "[1=0+10]", out _, default, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
            Assert.ThrowsExactly<EntryPointNotFoundException>(() => hb_buffer_deserialize_unicode2(buffer, "<U+0061=0>", out _, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
        }
        else
        {
            Assert.IsTrue(hb_buffer_deserialize_glyphs2(buffer, "[1=0+10]", out var consumed, default, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
            Assert.AreEqual((8u, "[1=0+10]"), (consumed, TestFont.GetGlyphs(buffer)));
            hb_buffer_reset(buffer);
            Assert.IsTrue(hb_buffer_deserialize_glyphs2(buffer, "é", out consumed, default, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
            Assert.AreEqual(1u, consumed);
            Assert.IsTrue(hb_buffer_deserialize_glyphs2(buffer, "é"u8, out consumed, default, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
            Assert.AreEqual(2u, consumed);
            hb_buffer_reset(buffer);
            Assert.IsTrue(hb_buffer_deserialize_unicode2(buffer, "<U+0061=0>", out consumed, HB_BUFFER_SERIALIZE_FORMAT_TEXT));
            Assert.AreEqual((10u, 1u), (consumed, hb_buffer_get_length(buffer)));
        }
        hb_buffer_destroy(buffer);
    }
}

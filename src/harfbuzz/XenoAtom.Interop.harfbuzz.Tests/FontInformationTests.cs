// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.harfbuzz;

[TestClass]
public unsafe class FontInformationTests
{
    /// <summary>
    /// Gets a name of a font: its length first, then the text and its null terminator.
    /// </summary>
    public static string GetName(hb_face_t face, hb_ot_name_id_t id)
    {
        var length = (int)hb_ot_name_get_utf16(face, id, default, out _, []);
        Span<char> text = stackalloc char[length + 1];
        hb_ot_name_get_utf16(face, id, default, out var written, text);
        Assert.AreEqual((uint)length, written);
        return text[..length].ToString();
    }

    [TestMethod]
    public void Names_InAllEncodings()
    {
        using var font = new TestFont(TestFont.Test);
        const string copyright = "Ünïcode \U0001F600";
        Assert.AreEqual("XenoAtom Test", GetName(font.Face, HB_OT_NAME_ID_FONT_FAMILY));
        Assert.AreEqual(copyright, GetName(font.Face, HB_OT_NAME_ID_COPYRIGHT));
        Assert.AreEqual("", GetName(font.Face, HB_OT_NAME_ID_LICENSE));

        Span<byte> utf8 = stackalloc byte[64];
        Assert.AreEqual(14u, hb_ot_name_get_utf8(font.Face, HB_OT_NAME_ID_COPYRIGHT, hb_language_from_string("en"), out var written, utf8));
        Assert.AreEqual(copyright, Encoding.UTF8.GetString(utf8[..(int)written]));

        Span<uint> utf32 = stackalloc uint[64];
        Assert.AreEqual(9u, hb_ot_name_get_utf32(font.Face, HB_OT_NAME_ID_COPYRIGHT, default, out written, utf32));
        Assert.AreEqual(0x1F600u, utf32[(int)written - 1]);

        // Too small: what fits with the null terminator
        Assert.AreEqual(14u, hb_ot_name_get_utf8(font.Face, HB_OT_NAME_ID_COPYRIGHT, default, out written, utf8[..4]));
        Assert.AreEqual("Ün", Encoding.UTF8.GetString(utf8[..(int)written]));

        var names = hb_ot_name_list_names(font.Face);
        Assert.IsTrue(names.ToArray().Any(x => x.name_id == HB_OT_NAME_ID_COPYRIGHT && hb_language_to_string(x.language) == "en"));
    }

    [TestMethod]
    public void Metrics_AreTheOnesOfTheFont()
    {
        using var font = new TestFont(TestFont.Test);
        Assert.AreEqual(1000u, hb_face_get_upem(font.Face));
        Assert.AreEqual(9u, hb_face_get_glyph_count(font.Face));
        Assert.IsTrue(hb_font_get_h_extents(font.Font, out var extents));
        Assert.AreEqual((800, -200, 0), (extents.ascender, extents.descender, extents.line_gap));

        Assert.IsTrue(hb_ot_metrics_get_position(font.Font, HB_OT_METRICS_TAG_X_HEIGHT, out var position));
        Assert.AreEqual(450, position);
        Assert.IsTrue(hb_ot_metrics_get_position(font.Font, HB_OT_METRICS_TAG_CAP_HEIGHT, out position));
        Assert.AreEqual(700, position);
        hb_ot_metrics_get_position_with_fallback(font.Font, HB_OT_METRICS_TAG_UNDERLINE_SIZE, out position);
        Assert.AreEqual(50, position);

        Assert.IsTrue(hb_font_get_glyph_extents(font.Font, 1, out var glyphExtents));
        Assert.AreEqual((100, 400, 400, -400), (glyphExtents.x_bearing, glyphExtents.y_bearing, glyphExtents.width, glyphExtents.height));
    }

    [TestMethod]
    public void Glyphs_InBatches()
    {
        using var font = new TestFont(TestFont.Test);
        Span<uint> glyphs = stackalloc uint[4];
        Assert.AreEqual(3u, hb_font_get_nominal_glyphs(font.Font, ['A', 'B', 'G', 'Z'], glyphs));
        CollectionAssert.AreEqual(new uint[] { 1, 2, 7 }, glyphs[..3].ToArray());

        Span<int> advances = stackalloc int[4];
        hb_font_get_glyph_h_advances(font.Font, [1, 2, 3, 8], advances);
        CollectionAssert.AreEqual(new[] { 600, 500, 700, 1100 }, advances.ToArray());
        Assert.AreEqual("advances", Assert.ThrowsExactly<ArgumentException>(() => hb_font_get_glyph_h_advances(font.Font, [1, 2, 3, 8], new int[3])).ParamName);
        Assert.AreEqual("glyphs", Assert.ThrowsExactly<ArgumentException>(() => hb_font_get_nominal_glyphs(font.Font, [65], [])).ParamName);
    }

    [TestMethod]
    public void GlyphNames_WithBothTexts()
    {
        using var font = new TestFont(TestFont.Test);
        Span<byte> name = stackalloc byte[16];
        Assert.IsTrue(hb_font_get_glyph_name(font.Font, 8, name));
        Assert.AreEqual("A_B", Encoding.UTF8.GetString(name[..name.IndexOf((byte)0)]));

        Assert.IsTrue(hb_font_get_glyph_from_name(font.Font, "A_B", out var glyph));
        Assert.AreEqual(8u, glyph);
        Assert.IsTrue(hb_font_get_glyph_from_name(font.Font, "xB"u8[1..], out glyph));
        Assert.AreEqual(2u, glyph);

        // The text has a length and no terminator: A is found, not A_B
        Assert.IsTrue(hb_font_glyph_from_string(font.Font, "A_B"u8[..1], out glyph));
        Assert.AreEqual(1u, glyph);
        Assert.IsTrue(hb_font_glyph_from_string(font.Font, "A_B".AsSpan(0, 1), out glyph));
        Assert.AreEqual(1u, glyph);
        Assert.IsFalse(hb_font_get_glyph_from_name(font.Font, "unknown", out glyph));
        Assert.AreEqual(0u, glyph);
    }

    [TestMethod]
    public void Layout_ListsScriptsAndFeatures()
    {
        using var font = new TestFont(TestFont.Test);
        Span<hb_tag_t> tags = stackalloc hb_tag_t[8];
        Assert.AreEqual(2u, hb_ot_layout_table_get_script_tags(font.Face, HB_OT_TAG_GSUB, 0, out var count, tags));
        Assert.AreEqual("DFLT latn", string.Join(' ', tags[..(int)count].ToArray()));

        Assert.IsTrue(hb_ot_layout_table_find_script(font.Face, HB_OT_TAG_GSUB, HB_TAG('l', 'a', 't', 'n'), out var script));
        Assert.AreEqual(1u, script);
        Assert.IsTrue(hb_ot_layout_script_select_language(font.Face, HB_OT_TAG_GSUB, script, [HB_TAG('F', 'R', 'A', ' ')], out var language));
        Assert.AreEqual(0u, language);
        Assert.IsFalse(hb_ot_layout_script_select_language(font.Face, HB_OT_TAG_GSUB, script, [HB_TAG('D', 'E', 'U', ' ')], out language));
        Assert.AreEqual((uint)HB_OT_LAYOUT_DEFAULT_LANGUAGE_INDEX, language);

        Assert.AreEqual(2u, hb_ot_layout_language_get_feature_tags(font.Face, HB_OT_TAG_GSUB, script, language, 0, out count, tags));
        Assert.AreEqual("liga ss01", string.Join(' ', tags[..(int)count].ToArray()));

        Assert.IsTrue(hb_ot_layout_language_find_feature(font.Face, HB_OT_TAG_GSUB, script, language, HB_TAG('s', 's', '0', '1'), out var feature));
        Assert.IsTrue(hb_ot_layout_feature_get_name_ids(font.Face, HB_OT_TAG_GSUB, feature, out var label, out _, out _, out _, out _));
        Assert.AreEqual("Alternate", GetName(font.Face, label));

        // The tags of OpenType for a script and a language
        Span<hb_tag_t> languages = stackalloc hb_tag_t[4];
        hb_ot_tags_from_script_and_language(HB_SCRIPT_LATIN, hb_language_from_string("fr"u8), out var scriptCount, tags, out var languageCount, languages);
        Assert.AreEqual(("latn", "FRA "), (tags[(int)scriptCount - 1].ToString(), languages[(int)languageCount - 1].ToString()));
    }

    [TestMethod]
    public void Face_CanBeBuiltFromMemoryAndFromCallbacks()
    {
        using var font = new TestFont(TestFont.Test);

        // A copy of the bytes: the array can change after the call
        var bytes = File.ReadAllBytes(TestFont.GetPath(TestFont.Test));
        var blob = hb_blob_create(bytes);
        Assert.AreEqual(1u, hb_face_count(blob));
        bytes.AsSpan().Clear();
        var face = hb_face_create(blob, 0);
        hb_blob_destroy(blob);
        Assert.AreEqual(9u, hb_face_get_glyph_count(face));

        // A face that asks for its tables
        var destroyed = 0;
        var faceForTables = hb_face_create_for_tables(new(&GetTable), &face, default);
        Assert.AreEqual(9u, hb_face_get_glyph_count(faceForTables));
        hb_face_destroy(faceForTables);
        hb_face_destroy(face);

        // The data without a copy: HarfBuzz tells when it doesn't need it anymore
        fixed (byte* data = "abc"u8)
        {
            blob = hb_blob_create(data, 3, HB_MEMORY_MODE_READONLY, &destroyed, new(&Destroy));
            Assert.AreEqual((nint)data, (nint)hb_blob_get_data(blob, null));
            Assert.AreEqual(3u, hb_blob_get_length(blob));
            Assert.AreEqual(0, destroyed);
            hb_blob_destroy(blob);
            Assert.AreEqual(1, destroyed);
        }

        Assert.AreEqual(0, hb_blob_get_data(hb_blob_create([])).Length);
        Assert.AreEqual(default, hb_blob_create_from_file_or_fail("no such file.ttf"));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static hb_blob_t GetTable(hb_face_t face, hb_tag_t tag, void* data) => hb_face_reference_table(*(hb_face_t*)data, tag);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Destroy(void* data) => ++*(int*)data;

    [TestMethod]
    public void UserData_IsFoundWithItsKey()
    {
        var buffer = hb_buffer_create();
        var destroyed = 0;
        hb_user_data_key_t key, otherKey;
        Assert.IsTrue(hb_buffer_set_user_data(buffer, &key, &destroyed, new(&Destroy), true));
        Assert.AreEqual((nint)(&destroyed), (nint)hb_buffer_get_user_data(buffer, &key));
        Assert.AreEqual(0, (nint)hb_buffer_get_user_data(buffer, &otherKey));
        hb_buffer_destroy(buffer);
        Assert.AreEqual(1, destroyed);
    }
}

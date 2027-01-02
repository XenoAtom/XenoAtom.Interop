// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.harfbuzz;

[TestClass]
public class ShapingTests
{
    private const string LatinText = "AVoffice Tèst, World!";
    private const string LatinGlyphs = "[4=0+599|6=1+580|15=2+605|25=3+946|9=6+480|11=7+564|1=8+260|5=9+486|21=10+564|17=11+479|18=12+361|3=13+268|1=14+260|7=15+910|15=16+605|16=17+413|14=18+258|10=19+615|2=20+269]";

    private const string ArabicText = "السلام عليكم، مُحَمَّد";
    private const string ArabicGlyphs = "[15=21+532|47=18@120,104+0|46=18@128,-96+0|38=18+578|47=16@-6,-106+0|12=16+637|48=14@130,-100+0|39=14+525|1=13+260|42=12+328|37=11+562|26=10+508|44=9@39,-5+0|7=9+373|30=8+300|23=7+503|1=6+260|34=5+484|5=4+379|31=3+220|18=2+850|32=1+260|2=0+238]";

    [TestMethod]
    public void Shape_Latin_HasLigatureAndKerning()
    {
        using var font = new TestFont(TestFont.Latin);
        Assert.AreEqual(LatinGlyphs, font.Shape(LatinText));
    }

    [TestMethod]
    public void Shape_LatinWithoutFeatures_HasNoLigatureAndNoKerning()
    {
        using var font = new TestFont(TestFont.Latin);
        Assert.AreEqual(
            "[4=0+639|6=1+600|15=2+605|12=3+344|12=4+344|13=5+258|9=6+480|11=7+564|1=8+260|5=9+556|21=10+564|17=11+479|18=12+361|3=13+268|1=14+260|7=15+930|15=16+605|16=17+413|14=18+258|10=19+615|2=20+269]",
            font.Shape(LatinText, new hb_feature_t(HB_TAG('k', 'e', 'r', 'n'), 0), new hb_feature_t(HB_TAG('l', 'i', 'g', 'a'), 0)));
    }

    [TestMethod]
    public void Shape_Arabic_IsRightToLeftWithMarks()
    {
        using var font = new TestFont(TestFont.Arabic);
        Assert.AreEqual(ArabicGlyphs, font.Shape(ArabicText));
    }

    /// <summary>
    /// HarfBuzz 15.0 follows the ties between the glyphs of this font for ever, to find the place of the mark.
    /// </summary>
    [TestMethod]
    public void Shape_GlyphsTiedInACircle_ComesToAnEnd()
    {
        if (NativeLibraryHelper.Version < new Version(15, 1, 0))
        {
            Assert.Inconclusive($"HarfBuzz {NativeLibraryHelper.Version} never ends here.");
        }

        string? glyphs = null;
        // Nothing can stop a thread in native code. In the background, it ends with the process.
        var thread = new Thread(() =>
        {
            using var font = new TestFont(TestFont.CursiveCycle);
            glyphs = font.Shape("ABCD");
        }) { IsBackground = true };
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(60)), "HarfBuzz does not end.");
        Assert.AreEqual("[1=0+100|2=1@-100,0+0|3=2@-100,0+500|4=3@-600,0+0]", glyphs);
    }

    [TestMethod]
    public void Shape_FeatureWithRange_AppliesToItsClusters()
    {
        using var font = new TestFont(TestFont.Test);
        var kern = HB_TAG('k', 'e', 'r', 'n');
        Assert.AreEqual("[2=0+450|1=1+600|3=2+700|2=3+450|1=4+600]", font.Shape("BACBA"));
        Assert.AreEqual("[2=0+500|1=1+600|3=2+700|2=3+450|1=4+600]", font.Shape("BACBA", new hb_feature_t(kern, 0, start: 0, end: 1)));
        Assert.AreEqual("[2=0+450|1=1+600|3=2+700|2=3+500|1=4+600]", font.Shape("BACBA", new hb_feature_t(kern, 0, start: 3)));
        Assert.AreEqual("[8=0+1100|2=2+500|2=3+500]", font.Shape("ABBA", new hb_feature_t(HB_TAG('s', 's', '0', '1'))));
    }

    [TestMethod]
    public void Shape_WithScale_ScalesPositions()
    {
        using var font = new TestFont(TestFont.Test);
        hb_font_set_scale(font.Font, 2000, 2000);
        hb_font_get_scale(font.Font, out var x, out var y);
        Assert.AreEqual((2000, 2000), (x, y));
        Assert.AreEqual("[2=0+900|1=1+1200]", font.Shape("BA"));
    }

    [TestMethod]
    public void Shape_TopToBottom_AdvancesOnY()
    {
        using var font = new TestFont(TestFont.Latin);
        var buffer = hb_buffer_create();
        hb_buffer_add_utf16(buffer, "To");
        hb_buffer_set_direction(buffer, HB_DIRECTION_TTB);
        hb_buffer_guess_segment_properties(buffer);
        hb_shape(font.Font, buffer, []);
        Assert.AreEqual("[5=0@-278,-1038+0,-1362|15=1@-302,-949+0,-1362]", TestFont.GetGlyphs(buffer));
        hb_buffer_destroy(buffer);
    }

    [TestMethod]
    public void Shape_AllEncodings_GiveTheSameGlyphs()
    {
        using var font = new TestFont(TestFont.Latin);
        const string text = "AV Tèst";
        var expected = font.Shape(text);

        var buffer = hb_buffer_create();
        hb_buffer_add_utf32(buffer, [.. text.Select(x => (uint)x)]);
        Assert.AreEqual(expected, ShapeAndReset());

        hb_buffer_add_codepoints(buffer, [.. text.Select(x => (uint)x)]);
        Assert.AreEqual(expected, ShapeAndReset());

        hb_buffer_add_latin1(buffer, Encoding.Latin1.GetBytes(text));
        Assert.AreEqual(expected, ShapeAndReset());

        for (int i = 0; i < text.Length; i++)
        {
            hb_buffer_add(buffer, text[i], (uint)i);
        }
        hb_buffer_set_content_type(buffer, HB_BUFFER_CONTENT_TYPE_UNICODE);
        Assert.AreEqual(expected, ShapeAndReset());

        // The clusters are the indices of the bytes: è has two bytes
        hb_buffer_add_utf8(buffer, "Tèst"u8);
        hb_buffer_guess_segment_properties(buffer);
        CollectionAssert.AreEqual(new uint[] { 0, 1, 3, 4 }, hb_buffer_get_glyph_infos(buffer).ToArray().Select(x => x.cluster).ToArray());
        hb_buffer_destroy(buffer);

        string ShapeAndReset()
        {
            hb_buffer_guess_segment_properties(buffer);
            hb_shape(font.Font, buffer, []);
            var glyphs = TestFont.GetGlyphs(buffer);
            hb_buffer_reset(buffer);
            return glyphs;
        }
    }

    [TestMethod]
    public unsafe void ShapePlan_GivesTheSameGlyphs()
    {
        using var font = new TestFont(TestFont.Latin);
        var buffer = hb_buffer_create();
        hb_buffer_add_utf16(buffer, LatinText);
        hb_buffer_guess_segment_properties(buffer);
        hb_buffer_get_segment_properties(buffer, out var properties);
        Assert.AreEqual(HB_DIRECTION_LTR, properties.direction);
        Assert.AreEqual(HB_SCRIPT_LATIN, properties.script);
        Assert.IsTrue(hb_segment_properties_equal(properties, properties));
        Assert.IsFalse(hb_segment_properties_equal(properties, HB_SEGMENT_PROPERTIES_DEFAULT));

        var plan = hb_shape_plan_create_cached(font.Face, properties, [], null);
        Assert.IsTrue(hb_shape_plan_execute(plan, font.Font, buffer, []));
        Assert.AreEqual("ot", hb_shape_plan_get_shaper(plan));
        Assert.AreEqual(LatinGlyphs, TestFont.GetGlyphs(buffer));
        hb_shape_plan_destroy(plan);
        hb_buffer_destroy(buffer);
    }

    [TestMethod]
    public void GlyphFlags_TellWhereToBreak()
    {
        using var font = new TestFont(TestFont.Latin);
        var buffer = hb_buffer_create();
        hb_buffer_add_utf16(buffer, "AV e");
        hb_buffer_guess_segment_properties(buffer);
        hb_shape(font.Font, buffer, []);

        // The kerning between A and V is lost if the line is broken before V, not if it is broken at the space
        var infos = hb_buffer_get_glyph_infos(buffer);
        Assert.AreEqual(HB_GLYPH_FLAG_UNSAFE_TO_BREAK, hb_glyph_info_get_glyph_flags(infos[1]) & HB_GLYPH_FLAG_UNSAFE_TO_BREAK);
        Assert.AreEqual(default, hb_glyph_info_get_glyph_flags(infos[2]) & HB_GLYPH_FLAG_UNSAFE_TO_BREAK);
        hb_buffer_destroy(buffer);
    }
}

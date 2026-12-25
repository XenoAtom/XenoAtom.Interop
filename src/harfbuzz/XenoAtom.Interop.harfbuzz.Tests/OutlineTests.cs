// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.harfbuzz;

[TestClass]
public unsafe class OutlineTests
{
    private const uint GlyphA = 1;
    private const uint GlyphB = 2;

    [TestMethod]
    [DataRow(TestFont.Test, GlyphA, "M100,0 L500,0 L500,400 L100,400 L100,0 Z")]
    [DataRow(TestFont.Test, GlyphB, "M0,0 Q250,500,500,0 L0,0 Z")]
    [DataRow(TestFont.TestCff, GlyphA, "M0,0 C0,300,200,500,500,500 L500,0 L0,0 Z")]
    public void DrawGlyph_CallsTheDrawFunctions(string fontName, uint glyph, string expected)
    {
        using var font = new TestFont(fontName);
        using var recorder = new EventRecorder();
        Assert.IsTrue(hb_font_draw_glyph_or_fail(font.Font, glyph, recorder.DrawFuncs, recorder.Data));
        Assert.AreEqual(expected, recorder.Flush());

        // A glyph that doesn't exist
        Assert.IsFalse(hb_font_draw_glyph_or_fail(font.Font, 1000, recorder.DrawFuncs, recorder.Data));
        Assert.AreEqual("", recorder.Flush());
    }

    [TestMethod]
    [DataRow(100f, 500, "M100,0 L400,0 L400,400 L100,400 L100,0 Z")]
    [DataRow(250f, 550, "M100,0 L450,0 L450,400 L100,400 L100,0 Z")]
    [DataRow(400f, 600, "M100,0 L500,0 L500,400 L100,400 L100,0 Z")]
    [DataRow(650f, 700, "M100,0 L600,0 L600,400 L100,400 L100,0 Z")]
    [DataRow(900f, 800, "M100,0 L700,0 L700,400 L100,400 L100,0 Z")]
    public void Variations_ChangeTheOutlineAndTheAdvance(float weight, int advance, string outline)
    {
        using var font = new TestFont(TestFont.Test);
        using var recorder = new EventRecorder();

        hb_font_set_variations(font.Font, [new hb_variation_t(HB_TAG('w', 'g', 'h', 't'), weight)]);
        Check(font.Font);

        // The same with the coordinates of all axes, in another font
        var other = hb_font_create(font.Face);
        hb_font_set_var_coords_design(other, [weight]);
        CollectionAssert.AreEqual(new[] { weight }, hb_font_get_var_coords_design(other).ToArray());
        Check(other);
        hb_font_destroy(other);

        void Check(hb_font_t value)
        {
            Assert.AreEqual(advance, hb_font_get_glyph_h_advance(value, GlyphA));
            Assert.IsTrue(hb_font_draw_glyph_or_fail(value, GlyphA, recorder.DrawFuncs, recorder.Data));
            Assert.AreEqual(outline, recorder.Flush());
        }
    }

    [TestMethod]
    public void Variations_ChangeTheShapingOfNotoSans()
    {
        using var font = new TestFont(TestFont.Latin);
        hb_font_set_variations(font.Font, [new hb_variation_t(HB_TAG('w', 'g', 'h', 't'), 700)]);
        Assert.AreEqual(
            "[4=0+652|6=1+630|15=2+625|25=3+1071|9=6+516|11=7+597|1=8+260|5=9+507|21=10+597|17=11+502|18=12+434|3=13+285|1=14+260|7=15+947|15=16+625|16=17+447|14=18+298|10=19+632|2=20+282]",
            font.Shape("AVoffice Tèst, World!"));
    }

    [TestMethod]
    public void AxisInfos_DescribeTheAxes()
    {
        using var font = new TestFont(TestFont.Test);
        Assert.IsTrue(hb_ot_var_has_data(font.Face));
        Assert.AreEqual(1u, hb_ot_var_get_axis_count(font.Face));

        Span<hb_ot_var_axis_info_t> axes = stackalloc hb_ot_var_axis_info_t[4];
        Assert.AreEqual(1u, hb_ot_var_get_axis_infos(font.Face, 0, out var count, axes));
        Assert.AreEqual(1u, count);
        Assert.AreEqual("wght", axes[0].tag.ToString());
        Assert.AreEqual((100f, 400f, 900f), (axes[0].min_value, axes[0].default_value, axes[0].max_value));
        Assert.AreEqual("Weight", FontInformationTests.GetName(font.Face, axes[0].name_id));

        Assert.IsTrue(hb_ot_var_find_axis_info(font.Face, HB_TAG('w', 'g', 'h', 't'), out var axis));
        Assert.AreEqual(axes[0].name_id, axis.name_id);
        Assert.IsFalse(hb_ot_var_find_axis_info(font.Face, HB_TAG('w', 'd', 't', 'h'), out _));

        // From -1 to 1, with 14 bits of fraction
        Span<int> normalized = stackalloc int[1];
        hb_ot_var_normalize_coords(font.Face, [900], normalized);
        Assert.AreEqual(1 << 14, normalized[0]);
        hb_ot_var_normalize_variations(font.Face, [new hb_variation_t(HB_TAG('w', 'g', 'h', 't'), 250)], normalized);
        Assert.AreEqual(-(1 << 13), normalized[0]);
        Assert.ThrowsExactly<ArgumentException>(() => hb_ot_var_normalize_coords(font.Face, [900], default));

        // The named instances
        Assert.AreEqual(1u, hb_ot_var_get_named_instance_count(font.Face));
        Assert.AreEqual("Black", FontInformationTests.GetName(font.Face, hb_ot_var_named_instance_get_subfamily_name_id(font.Face, 0)));
        Span<float> coords = stackalloc float[2];
        Assert.AreEqual(1u, hb_ot_var_named_instance_get_design_coords(font.Face, 0, out count, coords));
        Assert.AreEqual((1u, 900f), (count, coords[0]));
    }

    [TestMethod]
    public void DrawState_IsKeptByHarfBuzz()
    {
        using var recorder = new EventRecorder();
        var state = HB_DRAW_STATE_DEFAULT;
        hb_draw_line_to(recorder.DrawFuncs, recorder.Data, &state, 10, 0);
        hb_draw_line_to(recorder.DrawFuncs, recorder.Data, &state, 10, 5.5f);
        Assert.IsTrue(state.path_open);
        Assert.AreEqual((10f, 5.5f), (state.current_x, state.current_y));
        hb_draw_close_path(recorder.DrawFuncs, recorder.Data, &state);
        Assert.IsFalse(state.path_open);
        Assert.AreEqual("M0,0 L10,0 L10,5.5 L0,0 Z", recorder.Flush());
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.harfbuzz;

[TestClass]
public unsafe class PaintTests
{
    private static readonly hb_color_t Foreground = HB_COLOR(b: 1, g: 2, r: 3, a: 200);

    [TestMethod]
    [DataRow(0u, "0000FFFF")]
    [DataRow(1u, "00FF00FF")]
    public void PaintGlyph_LayersTransformAndForeground(uint palette, string color)
        => Check('C', palette, $"""
            push_transform 1 0 0 1 0 0
            push_clip_rectangle 0 0 650 600
            push_transform 1 0 0 1 0 0
            push_clip_glyph 1
            color 0 {color}
            pop_clip
            pop_transform
            push_transform 1 0 0 1 100 50
            push_transform 1 0 0 1 0 0
            push_clip_glyph 2
            color 1 01020364
            pop_clip
            pop_transform
            pop_transform
            pop_clip
            pop_transform
            """);

    [TestMethod]
    public void PaintGlyph_Gradients()
        => Check('D', 0, """
            push_transform 1 0 0 1 0 0
            push_transform 1 0 0 1 0 0
            push_clip_glyph 1
            push_transform 1 0 0 1 0 0
            linear_gradient 0 10 100 20 30 200 HB_PAINT_EXTEND_PAD 2 [0 0 0000FFFF] [1 0 FF0000FF]
            pop_transform
            pop_clip
            pop_transform
            push_transform 1 0 0 1 0 0
            push_clip_glyph 1
            push_transform 1 0 0 1 0 0
            radial_gradient 1 2 3 4 5 6 HB_PAINT_EXTEND_REPEAT 2 [0.25 0 FF0000FF] [0.75 0 0000FF80]
            pop_transform
            pop_clip
            pop_transform
            push_transform 1 0 0 1 0 0
            push_clip_glyph 1
            push_transform 1 0 0 1 0 0
            sweep_gradient 7 8 0.0000 1.5708 HB_PAINT_EXTEND_REFLECT 3 [0 0 0000FFFF] [0.5 0 FF0000FF] [1 0 0000FFFF]
            pop_transform
            pop_clip
            pop_transform
            pop_transform
            """);

    [TestMethod]
    public void PaintGlyph_Composition()
        => Check('E', 0, """
            push_transform 1 0 0 1 0 0
            push_group
            push_transform 1 0 0 1 0 0
            push_clip_glyph 2
            color 0 FF0000FF
            pop_clip
            pop_transform
            push_group
            push_transform 1 0 0 1 0 0
            push_clip_glyph 1
            color 0 0000FFFF
            pop_clip
            pop_transform
            pop_group HB_PAINT_COMPOSITE_MODE_SRC_IN
            pop_group HB_PAINT_COMPOSITE_MODE_SRC_OVER
            pop_transform
            """);

    [TestMethod]
    public void PaintGlyph_Version0()
        => Check('F', 1, """
            push_clip_glyph 1
            color 0 00FF00FF
            pop_clip
            push_clip_glyph 2
            color 0 996633CC
            pop_clip
            """);

    [TestMethod]
    public void PaintGlyph_Image()
        => Check('G', 0, """
            image 0 0 svg  0 <svg xmlns="http://www.w3.org/2000/svg"><g id="glyph7"/></svg>
            """);

    [TestMethod]
    public void PaintGlyph_WithoutColor_Fails()
        => Check('A', 0, "", false);

    private static void Check(char character, uint palette, string expected, bool result = true)
    {
        using var font = new TestFont(TestFont.Test);
        using var recorder = new EventRecorder();
        Assert.IsTrue(hb_font_get_nominal_glyph(font.Font, character, out var glyph));
        Assert.AreEqual(result, (bool)hb_font_paint_glyph_or_fail(font.Font, glyph, recorder.PaintFuncs, recorder.Data, palette, Foreground));
        Assert.AreEqual(expected.ReplaceLineEndings("\n"), recorder.Flush());
    }

    [TestMethod]
    public void Palettes_HaveTheColorsOfTheFont()
    {
        using var font = new TestFont(TestFont.Test);
        Assert.IsTrue(hb_ot_color_has_palettes(font.Face));
        Assert.IsTrue(hb_ot_color_has_layers(font.Face));
        Assert.IsTrue(hb_ot_color_has_paint(font.Face));
        Assert.IsTrue(hb_ot_color_has_svg(font.Face));
        Assert.IsFalse(hb_ot_color_has_png(font.Face));
        Assert.AreEqual(2u, hb_ot_color_palette_get_count(font.Face));

        Span<hb_color_t> colors = stackalloc hb_color_t[4];
        Assert.AreEqual(2u, hb_ot_color_palette_get_colors(font.Face, 1, 0, out var count, colors));
        Assert.AreEqual(2u, count);
        Assert.AreEqual(HB_COLOR(0, 255, 0, 255), colors[0]);
        Assert.AreEqual((51, 102, 153, 204), (hb_color_get_red(colors[1]), hb_color_get_green(colors[1]), hb_color_get_blue(colors[1]), hb_color_get_alpha(colors[1])));

        // From the second color
        Assert.AreEqual(2u, hb_ot_color_palette_get_colors(font.Face, 0, 1, out count, colors));
        Assert.AreEqual((1u, HB_COLOR(255, 0, 0, 255)), (count, colors[0]));

        Span<hb_ot_color_layer_t> layers = stackalloc hb_ot_color_layer_t[2];
        Assert.AreEqual(2u, hb_ot_color_glyph_get_layers(font.Face, 6, 0, out count, layers));
        Assert.AreEqual((2u, 1u, 0u, 2u, 1u), (count, layers[0].glyph, layers[0].color_index, layers[1].glyph, layers[1].color_index));
    }

    [TestMethod]
    public void ColorOfTheUser_ReplacesTheColorOfThePalette()
    {
        using var font = new TestFont(TestFont.Test);
        using var recorder = new EventRecorder();
        hb_paint_funcs_t funcs = hb_paint_funcs_create();
        hb_paint_funcs_set_custom_palette_color_func(funcs, new(&GetColor), null, default);
        Assert.IsTrue(hb_paint_custom_palette_color(funcs, null, 1, out var color));
        Assert.AreEqual(HB_COLOR(9, 8, 7, 6), color);
        Assert.IsFalse(hb_paint_custom_palette_color(funcs, null, 0, out color));
        hb_paint_funcs_destroy(funcs);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static hb_bool_t GetColor(hb_paint_funcs_t funcs, void* data, uint index, hb_color_t* color, void* user)
    {
        if (index != 1)
        {
            return false;
        }

        *color = HB_COLOR(9, 8, 7, 6);
        return true;
    }
}

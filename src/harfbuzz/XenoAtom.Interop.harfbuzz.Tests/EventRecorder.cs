// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.harfbuzz;

/// <summary>
/// Records the calls of the draw and paint functions as text, in the format of the C program that gave the expected values.
/// </summary>
internal sealed unsafe class EventRecorder : IDisposable
{
    private readonly StringBuilder _builder = new();
    private GCHandle _handle;

    public EventRecorder()
    {
        _handle = GCHandle.Alloc(this);
        DrawFuncs = hb_draw_funcs_create();
        hb_draw_funcs_set_move_to_func(DrawFuncs, new(&MoveTo), null, default);
        hb_draw_funcs_set_line_to_func(DrawFuncs, new(&LineTo), null, default);
        hb_draw_funcs_set_quadratic_to_func(DrawFuncs, new(&QuadraticTo), null, default);
        hb_draw_funcs_set_cubic_to_func(DrawFuncs, new(&CubicTo), null, default);
        hb_draw_funcs_set_close_path_func(DrawFuncs, new(&ClosePath), null, default);
        hb_draw_funcs_make_immutable(DrawFuncs);

        PaintFuncs = hb_paint_funcs_create();
        hb_paint_funcs_set_push_transform_func(PaintFuncs, new(&PushTransform), null, default);
        hb_paint_funcs_set_pop_transform_func(PaintFuncs, new(&PopTransform), null, default);
        hb_paint_funcs_set_push_clip_glyph_func(PaintFuncs, new(&PushClipGlyph), null, default);
        hb_paint_funcs_set_push_clip_rectangle_func(PaintFuncs, new(&PushClipRectangle), null, default);
        hb_paint_funcs_set_pop_clip_func(PaintFuncs, new(&PopClip), null, default);
        hb_paint_funcs_set_color_func(PaintFuncs, new(&Color), null, default);
        hb_paint_funcs_set_image_func(PaintFuncs, new(&Image), null, default);
        hb_paint_funcs_set_linear_gradient_func(PaintFuncs, new(&LinearGradient), null, default);
        hb_paint_funcs_set_radial_gradient_func(PaintFuncs, new(&RadialGradient), null, default);
        hb_paint_funcs_set_sweep_gradient_func(PaintFuncs, new(&SweepGradient), null, default);
        hb_paint_funcs_set_push_group_func(PaintFuncs, new(&PushGroup), null, default);
        hb_paint_funcs_set_pop_group_func(PaintFuncs, new(&PopGroup), null, default);
        hb_paint_funcs_make_immutable(PaintFuncs);
    }

    public hb_draw_funcs_t DrawFuncs { get; }

    public hb_paint_funcs_t PaintFuncs { get; }

    /// <summary>The user data for the draw and paint functions.</summary>
    public void* Data => (void*)GCHandle.ToIntPtr(_handle);

    /// <summary>Gets the recorded calls, and starts again.</summary>
    public string Flush()
    {
        var text = _builder.ToString().TrimEnd();
        _builder.Clear();
        return text;
    }

    public void Dispose()
    {
        hb_draw_funcs_destroy(DrawFuncs);
        hb_paint_funcs_destroy(PaintFuncs);
        _handle.Free();
    }

    private static void Record(void* data, FormattableString text)
        => ((EventRecorder)GCHandle.FromIntPtr((nint)data).Target!)._builder.Append(text.ToString(CultureInfo.InvariantCulture));

    private static string GetColorLine(hb_color_line_t* line)
    {
        // The count can be asked first, or the first stops only
        var count = hb_color_line_get_color_stops(line, 0, out var written, []);
        Span<hb_color_stop_t> stops = stackalloc hb_color_stop_t[(int)count];
        hb_color_line_get_color_stops(line, 0, out written, stops);
        if (written != count)
        {
            // Let the test compare the recorded events. An assertion here would escape an unmanaged callback.
            return $"Expected {count} color stops, got {written}";
        }

        var builder = new StringBuilder($"{hb_color_line_get_extend(line)} {count}");
        foreach (ref var stop in stops)
        {
            builder.Append(CultureInfo.InvariantCulture, $" [{stop.offset} {stop.is_foreground.Value} {stop.color.Value:X8}]");
        }
        return builder.ToString();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MoveTo(hb_draw_funcs_t funcs, void* data, hb_draw_state_t* state, float x, float y, void* user)
        => Record(data, $"M{x},{y} ");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void LineTo(hb_draw_funcs_t funcs, void* data, hb_draw_state_t* state, float x, float y, void* user)
        => Record(data, $"L{x},{y} ");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void QuadraticTo(hb_draw_funcs_t funcs, void* data, hb_draw_state_t* state, float x1, float y1, float x, float y, void* user)
        => Record(data, $"Q{x1},{y1},{x},{y} ");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void CubicTo(hb_draw_funcs_t funcs, void* data, hb_draw_state_t* state, float x1, float y1, float x2, float y2, float x, float y, void* user)
        => Record(data, $"C{x1},{y1},{x2},{y2},{x},{y} ");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ClosePath(hb_draw_funcs_t funcs, void* data, hb_draw_state_t* state, void* user)
        => Record(data, $"Z ");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PushTransform(hb_paint_funcs_t funcs, void* data, float xx, float yx, float xy, float yy, float dx, float dy, void* user)
        => Record(data, $"push_transform {xx} {yx} {xy} {yy} {dx} {dy}\n");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PopTransform(hb_paint_funcs_t funcs, void* data, void* user)
        => Record(data, $"pop_transform\n");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PushClipGlyph(hb_paint_funcs_t funcs, void* data, uint glyph, hb_font_t font, void* user)
        => Record(data, $"push_clip_glyph {glyph}\n");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PushClipRectangle(hb_paint_funcs_t funcs, void* data, float xmin, float ymin, float xmax, float ymax, void* user)
        => Record(data, $"push_clip_rectangle {xmin} {ymin} {xmax} {ymax}\n");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PopClip(hb_paint_funcs_t funcs, void* data, void* user)
        => Record(data, $"pop_clip\n");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Color(hb_paint_funcs_t funcs, void* data, hb_bool_t is_foreground, hb_color_t color, void* user)
        => Record(data, $"color {is_foreground.Value} {color.Value:X8}\n");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static hb_bool_t Image(hb_paint_funcs_t funcs, void* data, hb_blob_t image, uint width, uint height, hb_tag_t format, float slant, hb_glyph_extents_t* extents, void* user)
    {
        Record(data, $"image {width} {height} {format} {slant} {Encoding.UTF8.GetString(hb_blob_get_data(image))}\n");
        return true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void LinearGradient(hb_paint_funcs_t funcs, void* data, hb_color_line_t* line, float x0, float y0, float x1, float y1, float x2, float y2, void* user)
        => Record(data, $"linear_gradient {x0} {y0} {x1} {y1} {x2} {y2} {GetColorLine(line)}\n");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void RadialGradient(hb_paint_funcs_t funcs, void* data, hb_color_line_t* line, float x0, float y0, float r0, float x1, float y1, float r1, void* user)
        => Record(data, $"radial_gradient {x0} {y0} {r0} {x1} {y1} {r1} {GetColorLine(line)}\n");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SweepGradient(hb_paint_funcs_t funcs, void* data, hb_color_line_t* line, float x0, float y0, float start, float end, void* user)
        => Record(data, $"sweep_gradient {x0} {y0} {start:F4} {end:F4} {GetColorLine(line)}\n");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PushGroup(hb_paint_funcs_t funcs, void* data, void* user)
        => Record(data, $"push_group\n");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PopGroup(hb_paint_funcs_t funcs, void* data, hb_paint_composite_mode_t mode, void* user)
        => Record(data, $"pop_group {mode}\n");
}

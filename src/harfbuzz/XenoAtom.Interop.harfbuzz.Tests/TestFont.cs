// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Globalization;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.harfbuzz;

/// <summary>
/// A font of the folder Fonts. The expected values of the tests come from the tool hb-shape and from a C program, with HarfBuzz 15.0.0.
/// </summary>
internal sealed class TestFont : IDisposable
{
    public const string Latin = "NotoSans-Latin.ttf";
    public const string Arabic = "NotoSansArabic.ttf";
    public const string Test = "XenoAtomTest.ttf";
    public const string TestCff = "XenoAtomTestCff.otf";
    public const string CursiveCycle = "XenoAtomTestCursiveCycle.ttf";

    public TestFont(string name)
    {
        var blob = hb_blob_create_from_file_or_fail(GetPath(name));
        Assert.AreNotEqual(default, blob, $"Cannot load the font {name}");
        Face = hb_face_create(blob, 0);
        hb_blob_destroy(blob);
        Font = hb_font_create(Face);
    }

    public hb_face_t Face { get; }

    public hb_font_t Font { get; }

    public static string GetPath(string name) => Path.Combine(AppContext.BaseDirectory, "Fonts", name);

    public string Shape(string text, params ReadOnlySpan<hb_feature_t> features)
    {
        var buffer = hb_buffer_create();
        try
        {
            hb_buffer_add_utf16(buffer, text);
            hb_buffer_guess_segment_properties(buffer);
            hb_shape(Font, buffer, features);
            return GetGlyphs(buffer);
        }
        finally
        {
            hb_buffer_destroy(buffer);
        }
    }

    /// <summary>
    /// Writes the glyphs of a buffer as the tool hb-shape does: <c>[glyph=cluster@x_offset,y_offset+x_advance,y_advance|...]</c>
    /// </summary>
    public static string GetGlyphs(hb_buffer_t buffer)
    {
        var infos = hb_buffer_get_glyph_infos(buffer);
        var positions = hb_buffer_get_glyph_positions(buffer);
        Assert.AreEqual(infos.Length, positions.Length);

        var builder = new StringBuilder("[");
        for (int i = 0; i < infos.Length; i++)
        {
            ref var position = ref positions[i];
            builder.Append(CultureInfo.InvariantCulture, $"{(i > 0 ? "|" : "")}{infos[i].codepoint}={infos[i].cluster}");
            if (position.x_offset != 0 || position.y_offset != 0)
            {
                builder.Append(CultureInfo.InvariantCulture, $"@{position.x_offset},{position.y_offset}");
            }
            builder.Append(CultureInfo.InvariantCulture, $"+{position.x_advance}");
            if (position.y_advance != 0)
            {
                builder.Append(CultureInfo.InvariantCulture, $",{position.y_advance}");
            }
        }

        return builder.Append(']').ToString();
    }

    public void Dispose()
    {
        hb_font_destroy(Font);
        hb_face_destroy(Face);
    }
}

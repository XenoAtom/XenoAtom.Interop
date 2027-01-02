using static XenoAtom.Interop.harfbuzz;

namespace Text;

public static class Shaper
{
    public static (string Version, string Glyphs) Shape(string fontPath, string text)
    {
        var blob = hb_blob_create_from_file_or_fail(fontPath);
        var face = hb_face_create(blob, 0);
        var font = hb_font_create(face);
        var buffer = hb_buffer_create();
        hb_buffer_add_utf16(buffer, text);
        hb_buffer_guess_segment_properties(buffer);
        hb_shape(font, buffer, []);

        var infos = hb_buffer_get_glyph_infos(buffer);
        var positions = hb_buffer_get_glyph_positions(buffer);
        var glyphs = new string[infos.Length];
        for (var i = 0; i < glyphs.Length; i++)
        {
            glyphs[i] = $"{infos[i].codepoint}+{positions[i].x_advance}";
        }

        hb_buffer_destroy(buffer);
        hb_font_destroy(font);
        hb_face_destroy(face);
        hb_blob_destroy(blob);
        return (hb_version_string(), string.Join(' ', glyphs));
    }
}

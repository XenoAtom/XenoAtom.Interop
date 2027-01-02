// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Reflection;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.harfbuzz;

[TestClass]
public class NativeFunctionTests
{
    /// <summary>
    /// The functions that came after the oldest version of the readme.
    /// </summary>
    private static readonly Dictionary<string, Version> NewerFunctions = new()
    {
        ["hb_buffer_deserialize_glyphs2"] = new(15, 1, 0),
        ["hb_buffer_deserialize_unicode2"] = new(15, 1, 0),
    };

    /// <summary>
    /// The functions that are written in C#, as they are macros in C. HarfBuzz exports them too.
    /// </summary>
    private static readonly string[] InlineFunctions = ["hb_color_get_alpha", "hb_color_get_blue", "hb_color_get_green", "hb_color_get_red", "hb_glyph_info_get_glyph_flags"];

    /// <summary>
    /// Gets the names of the native functions of the binding.
    /// </summary>
    internal static List<string> GetFunctions()
        // hb_version_string_ is the raw function of hb_version_string
        => typeof(harfbuzz).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Select(x => x.Name.TrimEnd('_'))
            .Where(x => x.StartsWith("hb_", StringComparison.Ordinal))
            .Distinct()
            .ToList();

    [TestMethod]
    public void AllFunctions_AreInTheLibrary()
    {
        var functions = GetFunctions();
        Assert.IsTrue(functions.Count >= 524, $"{functions.Count}");
        CollectionAssert.IsSubsetOf(InlineFunctions, functions);

        var missing = functions.Where(x => !NativeLibrary.TryGetExport(NativeLibraryHelper.Handle, x, out _)).Order().ToList();
        var expected = NewerFunctions.Where(x => x.Value > NativeLibraryHelper.Version).Select(x => x.Key).Order().ToList();
        CollectionAssert.AreEqual(expected, missing, $"The library {NativeLibraryHelper.Version} doesn't have: {string.Join(", ", missing)}");
    }

    [TestMethod]
    public void Resolver_IsAskedAndCanDecline()
    {
        var resolver = typeof(harfbuzz).GetMethod("ResolveLibrary", BindingFlags.NonPublic | BindingFlags.Static)!.CreateDelegate<DllImportResolver>();
        var assembly = typeof(harfbuzz).Assembly;
        var previous = HarfbuzzDllImporterResolver;
        try
        {
            string? requestedName = null;
            HarfbuzzDllImporterResolver = (name, _, _) =>
            {
                requestedName = name;
                return 123;
            };
            Assert.AreEqual(123, resolver("xenoatom_harfbuzz", assembly, null));
            Assert.AreEqual("harfbuzz", requestedName);

            // Not a library of this binding
            requestedName = null;
            Assert.AreEqual(0, resolver("other", assembly, null));
            Assert.IsNull(requestedName);

            // The default library after a function that returns nothing. It is not there if the tests run with the path of a library.
            HarfbuzzDllImporterResolver = (_, _, _) => 0;
            var library = resolver("xenoatom_harfbuzz", assembly, null);
            if (previous is null)
            {
                Assert.AreEqual(NativeLibraryHelper.Handle, library);
            }
        }
        finally
        {
            HarfbuzzDllImporterResolver = previous;
        }
    }

    /// <summary>
    /// The loop of a text renderer: nothing is allocated once the buffer and the font exist.
    /// </summary>
    [TestMethod]
    public void Calls_DoNotAllocate()
    {
        using var font = new TestFont(TestFont.Latin);
        using var testFont = new TestFont(TestFont.Test);
        var buffer = hb_buffer_create();
        Span<byte> bytes = stackalloc byte[128];
        Span<int> advances = stackalloc int[3];
        uint sum = 0;

        // The first calls allocate: the runtime prepares the methods
        for (int i = 0; i < 3; i++)
        {
            RunAll(bytes, advances);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            RunAll(bytes, advances);
        }
        Assert.AreEqual(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.AreNotEqual(0u, sum);
        hb_buffer_destroy(buffer);

        void RunAll(Span<byte> bytes, Span<int> advances)
        {
            hb_buffer_clear_contents(buffer);
            hb_buffer_add_utf16(buffer, "AVoffice");
            hb_buffer_add_utf8(buffer, "AVoffice"u8);
            hb_buffer_set_direction(buffer, HB_DIRECTION_LTR);
            hb_buffer_set_script(buffer, HB_SCRIPT_LATIN);
            hb_buffer_set_language(buffer, hb_language_from_string("en"));
            hb_shape(font.Font, buffer, [new hb_feature_t(HB_TAG('k', 'e', 'r', 'n'), 0)]);
            foreach (ref var info in hb_buffer_get_glyph_infos(buffer))
            {
                sum += info.codepoint;
            }
            sum += (uint)hb_buffer_get_glyph_positions(buffer)[0].x_advance;

            hb_font_get_glyph_h_advances(font.Font, [1, 2, 3], advances);
            hb_font_get_glyph_extents(font.Font, 4, out var extents);
            sum += (uint)extents.width;
            hb_font_set_variations(font.Font, [new hb_variation_t(HB_TAG('w', 'g', 'h', 't'), 400)]);
            hb_feature_from_string("kern=1", out var feature);
            hb_feature_to_string(feature, bytes);
            hb_font_get_glyph_from_name(testFont.Font, "A_B"u8, out var glyph);
            sum += glyph;
        }
    }
}

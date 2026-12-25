// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.harfbuzz;

[TestClass]
public class CommonTests
{
    [TestMethod]
    public void Version_IsTheOneOfTheLibrary()
    {
        hb_version(out var major, out var minor, out var micro);
        Assert.AreEqual($"{major}.{minor}.{micro}", hb_version_string());
        Assert.IsTrue(hb_version_atleast(major, minor, micro));
        Assert.IsFalse(hb_version_atleast(major, minor, micro + 1));
        Assert.IsTrue(hb_version_atleast(15, 0, 0), "The oldest version of the readme");

        if (TestPlatform.IsAlpineTestEnvironment)
        {
            Assert.AreEqual(HB_VERSION_STRING, hb_version_string(), "The binding is generated from the headers of Alpine");
        }
    }

    [TestMethod]
    public void Tag_HasFourCharacters()
    {
        var tag = HB_TAG('k', 'e', 'r', 'n');
        Assert.AreEqual(0x6B65726Eu, tag.Value);
        Assert.AreEqual("kern", tag.ToString());
        Assert.AreEqual(((byte)'k', (byte)'e', (byte)'r', (byte)'n'), HB_UNTAG(tag));
        Assert.AreEqual(tag, hb_tag_from_string("kern"));
        Assert.AreEqual(tag, hb_tag_from_string("kernel"u8));
        Assert.AreEqual("ab  ", hb_tag_from_string("ab").ToString());
        Assert.AreEqual("0x00000000", new hb_tag_t(HB_TAG_NONE).ToString());
        Assert.AreEqual(default, hb_tag_from_string(""));

        unsafe
        {
            var buffer = stackalloc byte[5];
            buffer[4] = 0xCC;
            hb_tag_to_string(tag, buffer);
            Assert.AreEqual("kern", Encoding.ASCII.GetString(buffer, 4));
            Assert.AreEqual(0xCC, buffer[4]);
        }
    }

    [TestMethod]
    public void Color_HasFourChannels()
    {
        var color = HB_COLOR(b: 1, g: 2, r: 3, a: 4);
        Assert.AreEqual(0x01020304u, color.Value);
        Assert.AreEqual((1, 2, 3, 4), (hb_color_get_blue(color), hb_color_get_green(color), hb_color_get_red(color), hb_color_get_alpha(color)));
    }

    [TestMethod]
    [DataRow(HB_DIRECTION_LTR, true, true, HB_DIRECTION_RTL, "ltr")]
    [DataRow(HB_DIRECTION_RTL, true, false, HB_DIRECTION_LTR, "rtl")]
    [DataRow(HB_DIRECTION_TTB, false, true, HB_DIRECTION_BTT, "ttb")]
    [DataRow(HB_DIRECTION_BTT, false, false, HB_DIRECTION_TTB, "btt")]
    public void Direction_Properties(hb_direction_t direction, bool isHorizontal, bool isForward, hb_direction_t reverse, string text)
    {
        Assert.IsTrue(HB_DIRECTION_IS_VALID(direction));
        Assert.AreEqual(isHorizontal, HB_DIRECTION_IS_HORIZONTAL(direction));
        Assert.AreEqual(!isHorizontal, HB_DIRECTION_IS_VERTICAL(direction));
        Assert.AreEqual(isForward, HB_DIRECTION_IS_FORWARD(direction));
        Assert.AreEqual(!isForward, HB_DIRECTION_IS_BACKWARD(direction));
        Assert.AreEqual(reverse, HB_DIRECTION_REVERSE(direction));
        Assert.AreEqual(text, hb_direction_to_string(direction));
        Assert.AreEqual(direction, hb_direction_from_string(text));
        Assert.AreEqual(direction, hb_direction_from_string(Encoding.UTF8.GetBytes(text)));
        Assert.IsFalse(HB_DIRECTION_IS_VALID(HB_DIRECTION_INVALID));
    }

    [TestMethod]
    [DataRow(HB_BUFFER_CLUSTER_LEVEL_MONOTONE_GRAPHEMES, true, true, false)]
    [DataRow(HB_BUFFER_CLUSTER_LEVEL_MONOTONE_CHARACTERS, true, false, true)]
    [DataRow(HB_BUFFER_CLUSTER_LEVEL_CHARACTERS, false, false, true)]
    [DataRow(HB_BUFFER_CLUSTER_LEVEL_GRAPHEMES, false, true, false)]
    public void ClusterLevel_Properties(hb_buffer_cluster_level_t level, bool isMonotone, bool isGraphemes, bool isCharacters)
    {
        Assert.AreEqual(isMonotone, HB_BUFFER_CLUSTER_LEVEL_IS_MONOTONE(level));
        Assert.AreEqual(isGraphemes, HB_BUFFER_CLUSTER_LEVEL_IS_GRAPHEMES(level));
        Assert.AreEqual(isCharacters, HB_BUFFER_CLUSTER_LEVEL_IS_CHARACTERS(level));
    }

    [TestMethod]
    public void LanguageAndScript_FromText()
    {
        var language = hb_language_from_string("zh-Hant");
        Assert.AreEqual(language, hb_language_from_string("zh-Hant"u8));
        Assert.AreEqual("zh-hant", hb_language_to_string(language));
        Assert.AreEqual(HB_LANGUAGE_INVALID, hb_language_from_string(""));
        Assert.IsNull(hb_language_to_string(HB_LANGUAGE_INVALID));
        Assert.IsTrue(hb_language_matches(hb_language_from_string("fa"), hb_language_from_string("fa-IR")));

        Assert.AreEqual(HB_SCRIPT_ARABIC, hb_script_from_string("Arab"));
        Assert.AreEqual(HB_SCRIPT_ARABIC, hb_script_from_iso15924_tag(HB_TAG('A', 'r', 'a', 'b')));
        Assert.AreEqual(HB_DIRECTION_RTL, hb_script_get_horizontal_direction(HB_SCRIPT_ARABIC));
    }

    [TestMethod]
    public void FeatureAndVariation_FromTextAndToText()
    {
        Assert.IsTrue(hb_feature_from_string("aalt[3:5]=2", out var feature));
        Assert.AreEqual(new hb_feature_t(HB_TAG('a', 'a', 'l', 't'), 2, 3, 5), feature);
        Assert.IsTrue(hb_feature_from_string("-liga"u8, out feature));
        Assert.AreEqual(new hb_feature_t(HB_TAG('l', 'i', 'g', 'a'), 0), feature);
        Assert.IsFalse(hb_feature_from_string("this is not a feature", out feature));
        Assert.AreEqual(default(hb_tag_t), feature.tag);

        Span<byte> text = stackalloc byte[128];
        hb_feature_to_string(new hb_feature_t(HB_TAG('k', 'e', 'r', 'n')), text);
        Assert.AreEqual("kern", GetText(text));

        Assert.IsTrue(hb_variation_from_string("wght=650.5", out var variation));
        Assert.AreEqual(new hb_variation_t(HB_TAG('w', 'g', 'h', 't'), 650.5f), variation);
        hb_variation_to_string(variation, text);
        Assert.AreEqual("wght=650.5", GetText(text));

        // The end of the text is the one of the span
        Assert.IsTrue(hb_variation_from_string("wght=650"u8[..7], out variation));
        Assert.AreEqual(65f, variation.value);

        // Longer than the buffer on the stack
        Assert.IsTrue(hb_feature_from_string(new string(' ', 1000) + "kern" + new string(' ', 1000), out feature));
        Assert.AreEqual("kern", feature.tag.ToString());

        static string GetText(ReadOnlySpan<byte> text) => Encoding.UTF8.GetString(text[..text.IndexOf((byte)0)]);
    }

    [TestMethod]
    public void Set_IsEnumerated()
    {
        var set = hb_set_create();
        hb_set_add_sorted_array(set, [3, 5, 8]);
        hb_set_add_range(set, 20, 22);
        Assert.AreEqual(6u, hb_set_get_population(set));
        Assert.IsTrue(hb_set_has(set, 21));
        Assert.IsFalse(hb_set_has(set, 4));

        var values = new List<uint>();
        var value = HB_SET_VALUE_INVALID;
        while (hb_set_next(set, ref value))
        {
            values.Add(value);
        }
        CollectionAssert.AreEqual(new uint[] { 3, 5, 8, 20, 21, 22 }, values);

        var last = 8u;
        Assert.IsTrue(hb_set_next_range(set, out var first, ref last));
        Assert.AreEqual((20u, 22u), (first, last));

        Span<uint> many = stackalloc uint[4];
        Assert.AreEqual(4u, hb_set_next_many(set, 3, many));
        CollectionAssert.AreEqual(new uint[] { 5, 8, 20, 21 }, many.ToArray());
        hb_set_destroy(set);
    }

    [TestMethod]
    public void Map_IsEnumerated()
    {
        var map = hb_map_create();
        hb_map_set(map, 1, 10);
        hb_map_set(map, 2, 20);
        Assert.AreEqual(20u, hb_map_get(map, 2));
        Assert.AreEqual(HB_MAP_VALUE_INVALID, hb_map_get(map, 3));

        var sum = (Key: 0u, Value: 0u);
        var index = -1;
        while (hb_map_next(map, ref index, out var key, out var value))
        {
            sum = (sum.Key + key, sum.Value + value);
        }
        Assert.AreEqual((3u, 30u), sum);
        hb_map_destroy(map);
    }

    [TestMethod]
    public void Unicode_Properties()
    {
        var funcs = hb_unicode_funcs_get_default();
        Assert.AreEqual(HB_UNICODE_GENERAL_CATEGORY_UPPERCASE_LETTER, hb_unicode_general_category(funcs, 'A'));
        Assert.AreEqual(HB_SCRIPT_ARABIC, hb_unicode_script(funcs, 0x0645));
        Assert.AreEqual((uint)')', hb_unicode_mirroring(funcs, '('));
        Assert.IsTrue(hb_unicode_compose(funcs, 'e', 0x0300, out var composed));
        Assert.AreEqual((uint)'è', composed);
        Assert.IsTrue(hb_unicode_decompose(funcs, 'è', out var a, out var b));
        Assert.AreEqual(((uint)'e', 0x0300u), (a, b));
        Assert.IsFalse(hb_unicode_compose(funcs, 'A', 'B', out composed));
    }
}

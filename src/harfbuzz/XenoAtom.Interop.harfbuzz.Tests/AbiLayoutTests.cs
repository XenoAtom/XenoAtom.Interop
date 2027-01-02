// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.harfbuzz;

[TestClass]
public class AbiLayoutTests
{
    [TestMethod]
    public unsafe void Allocators_UsePointerSizedLengths()
    {
        // size_t is pointer-sized even on Windows, where C unsigned long is always 32 bits.
        Assert.IsNotNull(typeof(harfbuzz).GetMethod(nameof(hb_malloc), [typeof(nuint)]));
        Assert.IsNotNull(typeof(harfbuzz).GetMethod(nameof(hb_calloc), [typeof(nuint), typeof(nuint)]));
        Assert.IsNotNull(typeof(harfbuzz).GetMethod(nameof(hb_realloc), [typeof(void*), typeof(nuint)]));
    }

    /// <summary>
    /// The sizes on 32- and 64-bit platforms without a C compiler and the headers of HarfBuzz.
    /// </summary>
    [TestMethod]
    public void Structs_HaveTheNativeSize()
    {
        Assert.AreEqual(4, Unsafe.SizeOf<hb_bool_t>());
        Assert.AreEqual(4, Unsafe.SizeOf<hb_tag_t>());
        Assert.AreEqual(4, Unsafe.SizeOf<hb_color_t>());
        Assert.AreEqual(4, Unsafe.SizeOf<hb_var_int_t>());
        Assert.AreEqual(4, Unsafe.SizeOf<hb_var_num_t>());
        Assert.AreEqual(1, Unsafe.SizeOf<hb_user_data_key_t>());
        Assert.AreEqual(16, Unsafe.SizeOf<hb_feature_t>());
        Assert.AreEqual(8, Unsafe.SizeOf<hb_variation_t>());
        Assert.AreEqual(20, Unsafe.SizeOf<hb_glyph_info_t>());
        Assert.AreEqual(20, Unsafe.SizeOf<hb_glyph_position_t>());
        Assert.AreEqual(16, Unsafe.SizeOf<hb_glyph_extents_t>());
        Assert.AreEqual(48, Unsafe.SizeOf<hb_font_extents_t>());
        Assert.AreEqual(8 + 3 * nint.Size, Unsafe.SizeOf<hb_segment_properties_t>());
        Assert.AreEqual(48, Unsafe.SizeOf<hb_draw_state_t>());
        Assert.AreEqual(12, Unsafe.SizeOf<hb_color_stop_t>());
        Assert.AreEqual(8, Unsafe.SizeOf<hb_ot_color_layer_t>());
        Assert.AreEqual(32, Unsafe.SizeOf<hb_ot_var_axis_info_t>());
        Assert.AreEqual(8 + nint.Size, Unsafe.SizeOf<hb_ot_name_entry_t>());
        Assert.AreEqual(nint.Size, Unsafe.SizeOf<hb_font_t>());
        Assert.AreEqual(nint.Size, Unsafe.SizeOf<hb_language_t>());
        Assert.AreEqual(nint.Size, Unsafe.SizeOf<hb_draw_move_to_func_t>());
    }

    /// <summary>
    /// Compares all the structures, enums and constants of the binding with a C program compiled with the headers of HarfBuzz.
    /// </summary>
    [TestMethod]
    public void StructsEnumsAndConstants_AreTheOnesOfTheHeaders()
    {
        string[] includeFolders = ["/usr/include/harfbuzz", "/opt/homebrew/include/harfbuzz", "/usr/local/include/harfbuzz"];
        var includeFolder = Environment.GetEnvironmentVariable("XENOATOM_HARFBUZZ_INCLUDE") ?? includeFolders.FirstOrDefault(HasHeaders);
        if (includeFolder is null || OperatingSystem.IsWindows())
        {
            const string message = "The headers of this version of HarfBuzz are not installed.";
            if (TestPlatform.IsAlpineTestEnvironment)
            {
                Assert.Fail(message);
            }
            Assert.Inconclusive(message);
        }

        // Name of the metric, C expression, value in C#
        var metrics = new List<(string Name, string Expression, long Value)>();
        var types = typeof(harfbuzz).GetNestedTypes(BindingFlags.Public);
        foreach (var type in types.Where(x => x.IsValueType))
        {
            // The structure of a handle is private in C
            var isHandle = type.GetProperty("Handle") != null && type != typeof(hb_language_t);
            metrics.Add(($"sizeof({type.Name})", $"sizeof({type.Name}{(isHandle ? "*" : "")})", SizeOf(type)));

            if (type.IsEnum)
            {
                foreach (var name in Enum.GetNames(type))
                {
                    metrics.Add(($"{type.Name}.{name}", $"(unsigned){name}", (uint)Enum.Parse(type, name)));
                }
            }
            else if (!isHandle)
            {
                // The fields of a record or of a callback are private: the C type is not a structure
                foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    metrics.Add(($"offsetof({type.Name}, {field.Name})", $"offsetof({type.Name}, {field.Name})", (long)Marshal.OffsetOf(type, field.Name)));
                }
            }
        }

        foreach (var field in typeof(harfbuzz).GetFields(BindingFlags.Public | BindingFlags.Static).Where(x => x.IsLiteral && x.FieldType != typeof(string)))
        {
            // The version can be another one
            if (!field.Name.StartsWith("HB_VERSION_", StringComparison.Ordinal))
            {
                metrics.Add((field.Name, field.Name, field.GetRawConstantValue() is long value ? value : Convert.ToUInt32(field.GetRawConstantValue(), CultureInfo.InvariantCulture)));
            }
        }

        // At least what the binding has today: a filter that finds nothing would check nothing
        Assert.IsTrue(metrics.Count(x => x.Name.StartsWith("sizeof", StringComparison.Ordinal)) >= 110, "sizes");
        Assert.IsTrue(metrics.Count(x => x.Name.StartsWith("offsetof", StringComparison.Ordinal)) >= 80, "fields");
        Assert.IsTrue(metrics.Count >= 1200, "all");

        var nativeValues = CompileAndRun(includeFolder, metrics.Select(x => x.Expression));
        Assert.AreEqual(metrics.Count, nativeValues.Length);
        var failures = metrics.Zip(nativeValues).Where(x => x.First.Value != x.Second).Select(x => $"{x.First.Name}: C={x.Second}, C#={x.First.Value}").ToList();
        Assert.AreEqual(0, failures.Count, string.Join('\n', failures));
    }

    /// <summary>
    /// Older headers don't have all the types of the binding.
    /// </summary>
    private static bool HasHeaders(string folder)
    {
        var file = Path.Combine(folder, "hb-version.h");
        return File.Exists(file)
            && Regex.Match(File.ReadAllText(file), @"#define HB_VERSION_STRING ""([\d.]+)""") is { Success: true } match
            && Version.Parse(match.Groups[1].Value) >= Version.Parse(HB_VERSION_STRING);
    }

    private static int SizeOf(Type type)
        => (int)typeof(Unsafe).GetMethod(nameof(Unsafe.SizeOf))!.MakeGenericMethod(type).Invoke(null, null)!;

    private static long[] CompileAndRun(string includeFolder, IEnumerable<string> expressions)
    {
        var folder = TestPlatform.CreateTempDirectory("harfbuzz-abi");
        try
        {
            var source = new StringBuilder("""
                #include <stddef.h>
                #include <stdio.h>
                #include <hb.h>
                #include <hb-ot.h>

                static const long long values[] = {

                """);
            foreach (var expression in expressions)
            {
                source.Append($"  (long long)({expression}),\n");
            }
            source.Append("""
                };

                int main(void) {
                  for (size_t i = 0; i < sizeof(values) / sizeof(values[0]); i++) printf("%lld\n", values[i]);
                  return 0;
                }
                """);

            var sourcePath = Path.Combine(folder, "abi.c");
            var programPath = Path.Combine(folder, "abi");
            File.WriteAllText(sourcePath, source.ToString());
            Run("cc", "-I", includeFolder, "-o", programPath, sourcePath);
            return [.. Run(programPath).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => long.Parse(x, CultureInfo.InvariantCulture))];
        }
        finally
        {
            TestPlatform.TryDeleteDirectory(folder);
        }
    }

    private static string Run(string fileName, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(fileName, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.AreEqual(0, process.ExitCode, $"{fileName} failed: {error.Result}");
        return output;
    }
}

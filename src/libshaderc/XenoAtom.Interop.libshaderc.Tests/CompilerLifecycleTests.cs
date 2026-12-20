// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libshaderc;

[TestClass]
public class CompilerLifecycleTests
{
    [TestMethod]
    public void TestCompilerInitializeAndRelease()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        Assert.AreNotEqual(nint.Zero, compiler.Handle.Value.Handle);
        Assert.IsTrue(compiler.Handle.ToString().StartsWith("0x", StringComparison.Ordinal));
    }

    [TestMethod]
    public void TestCompileOptionsLifecycleAndCloneIndependence()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        using var original = ShadercTestHelper.CreateOptions();

        Assert.AreNotEqual(nint.Zero, original.Handle.Value.Handle);
        shaderc_compile_options_add_macro_definition(original, "COLOR_VALUE", "vec4(1.0, 0.0, 0.0, 1.0)");

        using var cloned = ShadercTestHelper.CloneOptions(original);
        Assert.AreNotEqual(original.Handle, cloned.Handle);

        // Mutate only the clone to verify original options remain untouched.
        shaderc_compile_options_add_macro_definition(cloned, "COLOR_VALUE", "vec4(0.0, 1.0, 0.0, 1.0)");

        const string source = """
            #version 450
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = COLOR_VALUE;
            }
            """;

        using var originalResult = ShadercTestHelper.CheckResult(
            shaderc_compile_into_preprocessed_text(
                compiler, source, shaderc_glsl_fragment_shader, "orig.frag", "main", original),
            "original options");
        using var clonedResult = ShadercTestHelper.CheckResult(
            shaderc_compile_into_preprocessed_text(
                compiler, source, shaderc_glsl_fragment_shader, "clone.frag", "main", cloned),
            "cloned options");

        var originalText = ShadercTestHelper.AssertValidTextResult(originalResult, "original options");
        var clonedText = ShadercTestHelper.AssertValidTextResult(clonedResult, "cloned options");

        StringAssert.Contains(originalText, "vec4(1.0, 0.0, 0.0, 1.0)");
        StringAssert.Contains(clonedText, "vec4(0.0, 1.0, 0.0, 1.0)");
        Assert.AreNotEqual(originalText, clonedText);

        // Per shaderc.h: cloning NULL returns a default-initialized options object.
        using var clonedFromNull = ShadercTestHelper.CloneOptions(default);
        Assert.AreNotEqual(default, clonedFromNull.Handle);

        // Per shaderc.h: releasing NULL is safe and has no effect.
        shaderc_compile_options_release(default);
    }

    [TestMethod]
    public void TestGetSpvVersion()
    {
        shaderc_get_spv_version(out var version, out var revision);

        // SPIR-V version encoding: bits 16..23 major, bits 8..15 minor, bits 0..7 and 24..31 zero.
        var major = (version >> 16) & 0xFFu;
        var minor = (version >> 8) & 0xFFu;

        Assert.IsTrue(major >= 1, $"Expected SPIR-V major >= 1, got {major} (raw 0x{version:X8}).");
        Assert.AreEqual(0u, version & 0xFF0000FFu, $"Unexpected reserved bits in SPIR-V version 0x{version:X8}.");
        Assert.IsTrue(minor <= 16, $"Unexpected SPIR-V minor version: {minor}.");
        Assert.IsTrue(revision >= 1, $"Expected SPIR-V revision >= 1, got {revision}.");
    }

    [TestMethod]
    [DataRow("460core", 460, shaderc_profile.shaderc_profile_core)]
    [DataRow("450core", 450, shaderc_profile.shaderc_profile_core)]
    [DataRow("450 core", 450, shaderc_profile.shaderc_profile_core)]
    [DataRow("310es", 310, shaderc_profile.shaderc_profile_es)]
    [DataRow("300es", 300, shaderc_profile.shaderc_profile_es)]
    [DataRow("110", 110, shaderc_profile.shaderc_profile_none)]
    [DataRow("450", 450, shaderc_profile.shaderc_profile_none)]
    [DataRow("450compatibility", 450, shaderc_profile.shaderc_profile_compatibility)]
    public void TestParseVersionProfileValid(string input, int expectedVersion, shaderc_profile expectedProfile)
    {
        var ok = shaderc_parse_version_profile(input, out var version, out var profile);
        Assert.IsTrue(ok, $"Expected '{input}' to parse successfully.");
        Assert.AreEqual(expectedVersion, version);
        Assert.AreEqual(expectedProfile, profile);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("invalid")]
    [DataRow("999core")]
    [DataRow("450unknown")]
    [DataRow("450cor")]
    [DataRow("0core")]
    [DataRow("core450")]
    [DataRow("-450core")]
    public void TestParseVersionProfileInvalid(string input)
    {
        var ok = shaderc_parse_version_profile(input, out _, out _);
        Assert.IsFalse(ok, $"Expected '{input}' to fail version/profile parsing.");
    }

    [TestMethod]
    public void TestParseVersionProfileDefaultEmptySpanDoesNotCrash()
    {
        // Regression test: ReadOnlySpan<char>.Empty has a null reference, which must be normalized
        // to an empty C string instead of passing NULL to native strlen().
        var okEmpty = shaderc_parse_version_profile(ReadOnlySpan<char>.Empty, out _, out _);
        Assert.IsFalse(okEmpty);

        var okDefault = shaderc_parse_version_profile(default(ReadOnlySpan<char>), out _, out _);
        Assert.IsFalse(okDefault);
    }

    [TestMethod]
    public unsafe void TestParseVersionProfileRawUtf8Pointer()
    {
        var utf8 = Encoding.UTF8.GetBytes("460core\0");
        fixed (byte* ptr = utf8)
        {
            var ok = shaderc_parse_version_profile(ptr, out var version, out var profile);
            Assert.IsTrue(ok);
            Assert.AreEqual(460, version);
            Assert.AreEqual(shaderc_profile_core, profile);
        }
    }

    [TestMethod]
    public unsafe void TestAbiStructLayoutAndCdeclCallbackSignatures()
    {
        Assert.AreEqual(5 * nint.Size, sizeof(shaderc_include_result));
        Assert.AreEqual(0, (int)Marshal.OffsetOf<shaderc_include_result>(nameof(shaderc_include_result.source_name)));
        Assert.AreEqual(nint.Size, (int)Marshal.OffsetOf<shaderc_include_result>(nameof(shaderc_include_result.source_name_length)));
        Assert.AreEqual(2 * nint.Size, (int)Marshal.OffsetOf<shaderc_include_result>(nameof(shaderc_include_result.content)));
        Assert.AreEqual(3 * nint.Size, (int)Marshal.OffsetOf<shaderc_include_result>(nameof(shaderc_include_result.content_length)));
        Assert.AreEqual(4 * nint.Size, (int)Marshal.OffsetOf<shaderc_include_result>(nameof(shaderc_include_result.user_data)));

        Assert.AreEqual(nint.Size, sizeof(shaderc_compiler_t));
        Assert.AreEqual(nint.Size, sizeof(shaderc_compile_options_t));
        Assert.AreEqual(nint.Size, sizeof(shaderc_compilation_result_t));

        // Compile-time & runtime regression check: callback wrapper structs use unmanaged[Cdecl].
        delegate* unmanaged[Cdecl]<void*, byte*, int, byte*, nuint, shaderc_include_result*> resolvePtr = &DummyResolve;
        delegate* unmanaged[Cdecl]<void*, shaderc_include_result*, void> releasePtr = &DummyRelease;
        shaderc_include_resolve_fn resolveFn = resolvePtr;
        shaderc_include_result_release_fn releaseFn = releasePtr;
        Assert.AreEqual((nint)(void*)resolvePtr, (nint)(void*)resolveFn.Value);
        Assert.AreEqual((nint)(void*)releasePtr, (nint)(void*)releaseFn.Value);
        Assert.AreNotEqual(nint.Zero, (nint)(void*)resolveFn.Value);
        Assert.AreNotEqual(nint.Zero, (nint)(void*)releaseFn.Value);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe shaderc_include_result* DummyResolve(void* userData, byte* requested, int type, byte* requesting, nuint depth) => null;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void DummyRelease(void* userData, shaderc_include_result* result) { }

    [TestMethod]
    public void TestConcurrentCompilationOnSharedCompiler()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();

        const int laneCount = 4;
        const string source = """
            #version 450
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = vec4(float(LANE_ID), 0.5, 1.0, 1.0);
            }
            """;

        byte[] CompileLane(int laneId)
        {
            using var options = ShadercTestHelper.CreateOptions();
            shaderc_compile_options_add_macro_definition(options, "LANE_ID", laneId.ToString());
            using var result = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv(
                    compiler, source, shaderc_glsl_fragment_shader, $"thread_{laneId}.frag", "main", options),
                $"lane {laneId}");
            return ShadercTestHelper.AssertValidSpirv(result, $"lane {laneId}");
        }

        // Compute deterministic sequential reference binaries for each lane.
        var referenceSpv = new byte[laneCount][];
        for (var i = 0; i < laneCount; i++)
        {
            referenceSpv[i] = CompileLane(i);
        }

        // Verify concurrent compilations produce byte-identical output to their sequential lane references.
        var parallelSpv = new byte[laneCount][];
        Parallel.For(0, laneCount, i =>
        {
            parallelSpv[i] = CompileLane(i);
        });

        for (var i = 0; i < laneCount; i++)
        {
            CollectionAssert.AreEqual(referenceSpv[i], parallelSpv[i], $"Concurrent output for lane {i} diverged from sequential reference.");
            if (i > 0)
            {
                Assert.IsFalse(parallelSpv[i].AsSpan().SequenceEqual(parallelSpv[0]),
                    $"Expected lane {i} SPIR-V to differ from lane 0 SPIR-V.");
            }
        }
    }
}

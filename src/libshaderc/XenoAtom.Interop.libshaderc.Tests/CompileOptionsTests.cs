// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libshaderc;

[TestClass]
public class CompileOptionsTests
{
    [TestMethod]
    public void TestOptimizationLevels()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();

        const string deadCodeShader = """
            #version 450
            layout(location = 0) in vec4 inVal;
            layout(location = 0) out vec4 outColor;

            vec4 unusedHelper(vec4 v) {
                vec4 acc = v;
                for (int i = 0; i < 8; ++i) {
                    acc = acc * 1.1 + vec4(0.1, 0.2, 0.3, 0.4);
                }
                return acc;
            }

            void main() {
                float deadA = sin(1.234) + cos(5.678);
                float deadB = deadA * deadA + sqrt(abs(deadA));
                vec4 deadVec = vec4(deadA, deadB, deadA - deadB, deadA + deadB);
                float constantFold = (2.0 + 3.0) * (4.0 - 1.0);
                outColor = inVal + vec4(constantFold) + (deadVec * 0.0);
            }
            """;

        (byte[] Spv, string Asm) CompileWith(shaderc_optimization_level level)
        {
            using var options = ShadercTestHelper.CreateOptions();
            shaderc_compile_options_set_optimization_level(options, level);

            using var spvResult = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv(
                    compiler, deadCodeShader, shaderc_glsl_fragment_shader, "opt.frag", "main", options),
                $"optimization {level} SPV");
            var spv = ShadercTestHelper.AssertValidSpirv(spvResult, $"optimization {level} SPV");

            using var asmResult = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv_assembly(
                    compiler, deadCodeShader, shaderc_glsl_fragment_shader, "opt.frag", "main", options),
                $"optimization {level} ASM");
            var asm = ShadercTestHelper.AssertValidTextResult(asmResult, $"optimization {level} ASM");

            return (spv, asm);
        }

        var zero = CompileWith(shaderc_optimization_level_zero);
        var size = CompileWith(shaderc_optimization_level_size);
        var perf = CompileWith(shaderc_optimization_level_performance);

        Assert.IsTrue(size.Spv.Length < zero.Spv.Length,
            $"Expected size-optimized SPIR-V ({size.Spv.Length} B) to be smaller than unoptimized ({zero.Spv.Length} B).");
        Assert.IsFalse(zero.Spv.AsSpan().SequenceEqual(size.Spv));
        Assert.IsFalse(zero.Spv.AsSpan().SequenceEqual(perf.Spv));

        // Verify optimizer eliminated dead function-scope locals and dead math (mem2reg + DCE)
        // in both size and performance optimization levels.
        StringAssert.Contains(zero.Asm, "OpVariable %_ptr_Function_");
        Assert.IsFalse(size.Asm.Contains("OpVariable %_ptr_Function_", StringComparison.Ordinal),
            "Expected function-scope temporary variables to be eliminated under size optimization.");
        Assert.IsFalse(perf.Asm.Contains("OpVariable %_ptr_Function_", StringComparison.Ordinal),
            "Expected function-scope temporary variables to be eliminated under performance optimization.");
    }

    [TestMethod]
    public unsafe void TestMacroDefinitionsWithAndWithoutValues()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        using var options = ShadercTestHelper.CreateOptions();

        // Macro with value, then overridden with a new value
        shaderc_compile_options_add_macro_definition(options, "SCALE_FACTOR", "1.0");
        shaderc_compile_options_add_macro_definition(options, "SCALE_FACTOR", "4.25");

        // Valueless macro via default (null) ReadOnlySpan<char>
        shaderc_compile_options_add_macro_definition(options, "FLAG_DEFAULT", default);

        // Valueless macro via empty string
        shaderc_compile_options_add_macro_definition(options, "FLAG_EMPTY", "");

        // Valueless macro via raw byte* overload with explicit null pointer and 0 length
        var rawName = Encoding.UTF8.GetBytes("FLAG_RAW");
        fixed (byte* rawNamePtr = rawName)
        {
            shaderc_compile_options_add_macro_definition(options, rawNamePtr, (nuint)rawName.Length, null, 0);
        }

        const string source = """
            #version 450
            layout(location = 0) out vec4 outColor;
            void main() {
                float v = 0.0;
            #ifdef FLAG_DEFAULT
                v += SCALE_FACTOR;
            #endif
            #ifdef FLAG_EMPTY
                v += 10.0;
            #endif
            #ifdef FLAG_RAW
                v += 100.0;
            #endif
                outColor = vec4(v);
            }
            """;

        using (var preproc = ShadercTestHelper.CheckResult(
            shaderc_compile_into_preprocessed_text(
                compiler, source, shaderc_glsl_fragment_shader, "macros.frag", "main", options),
            "macro preprocessing"))
        {
            var text = ShadercTestHelper.AssertValidTextResult(preproc, "macro preprocessing");
            StringAssert.Contains(text, "v += 4.25;");
            StringAssert.Contains(text, "v += 10.0;");
            StringAssert.Contains(text, "v += 100.0;");
        }

        using var spv = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, source, shaderc_glsl_fragment_shader, "macros.frag", "main", options),
            "macro compilation");
        ShadercTestHelper.AssertValidSpirv(spv, "macro compilation");
    }

    [TestMethod]
    public void TestTargetEnvironmentsAndSpirvVersions()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();

        const string vulkanShader = """
            #version 450
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = vec4(1.0);
            }
            """;

        (shaderc_env_version EnvVersion, shaderc_spirv_version ExpectedDefaultSpv)[] vulkanEnvs =
        [
            (shaderc_env_version_vulkan_1_0, shaderc_spirv_version_1_0),
            (shaderc_env_version_vulkan_1_1, shaderc_spirv_version_1_3),
            (shaderc_env_version_vulkan_1_2, shaderc_spirv_version_1_5),
            (shaderc_env_version_vulkan_1_3, shaderc_spirv_version_1_6),
        ];

        foreach (var (envVersion, expectedDefaultSpv) in vulkanEnvs)
        {
            using var options = ShadercTestHelper.CreateOptions();
            shaderc_compile_options_set_target_env(options, shaderc_target_env_vulkan, (uint)envVersion);
            using var result = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv(
                    compiler, vulkanShader, shaderc_glsl_fragment_shader, "vk.frag", "main", options),
                $"target env {envVersion}");
            var spv = ShadercTestHelper.AssertValidSpirv(result, $"target env {envVersion}");
            Assert.AreEqual((uint)expectedDefaultSpv, ShadercTestHelper.ReadSpirvVersion(spv),
                $"Unexpected default SPIR-V version for {envVersion}.");
        }

        // OpenGL 4.5 target environment (uses OpenGL gl_VertexID rather than Vulkan gl_VertexIndex)
        const string openglVertex = """
            #version 450
            void main() {
                gl_Position = vec4(float(gl_VertexID), 0.0, 0.0, 1.0);
            }
            """;

        using (var glOptions = ShadercTestHelper.CreateOptions())
        {
            shaderc_compile_options_set_target_env(glOptions, shaderc_target_env_opengl, (uint)shaderc_env_version_opengl_4_5);
            using var glResult = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv(
                    compiler, openglVertex, shaderc_glsl_vertex_shader, "gl.vert", "main", glOptions),
                "OpenGL 4.5 target env");
            ShadercTestHelper.AssertValidSpirv(glResult, "OpenGL 4.5 target env");
        }

        // Explicit target SPIR-V versions 1.0 through 1.6 under Vulkan 1.3
        shaderc_spirv_version[] spirvVersions =
        [
            shaderc_spirv_version_1_0,
            shaderc_spirv_version_1_1,
            shaderc_spirv_version_1_2,
            shaderc_spirv_version_1_3,
            shaderc_spirv_version_1_4,
            shaderc_spirv_version_1_5,
            shaderc_spirv_version_1_6,
        ];

        foreach (var spvVersion in spirvVersions)
        {
            using var options = ShadercTestHelper.CreateOptions();
            shaderc_compile_options_set_target_env(options, shaderc_target_env_vulkan, (uint)shaderc_env_version_vulkan_1_3);
            shaderc_compile_options_set_target_spirv(options, spvVersion);
            using var result = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv(
                    compiler, vulkanShader, shaderc_glsl_fragment_shader, "spv_ver.frag", "main", options),
                $"SPIR-V {spvVersion}");
            var spv = ShadercTestHelper.AssertValidSpirv(result, $"SPIR-V {spvVersion}");
            Assert.AreEqual((uint)spvVersion, ShadercTestHelper.ReadSpirvVersion(spv),
                $"Expected SPIR-V header version {spvVersion}.");
        }
    }

    [TestMethod]
    public void TestGenerateDebugInfo()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        using var plainOptions = ShadercTestHelper.CreateOptions();
        using var debugOptions = ShadercTestHelper.CreateOptions();
        shaderc_compile_options_set_generate_debug_info(debugOptions);

        const string source = """
            #version 450
            layout(location = 0) out vec4 customFragmentOutput;
            vec4 myDebugHelperFunc(float x) {
                return vec4(x, x, x, 1.0);
            }
            void main() {
                float localDebugVar = 0.75;
                customFragmentOutput = myDebugHelperFunc(localDebugVar);
            }
            """;

        using var plainResult = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv_assembly(
                compiler, source, shaderc_glsl_fragment_shader, "debug_test.frag", "main", plainOptions),
            "plain assembly");
        using var debugResult = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv_assembly(
                compiler, source, shaderc_glsl_fragment_shader, "debug_test.frag", "main", debugOptions),
            "debug assembly");

        var plainAsm = ShadercTestHelper.AssertValidTextResult(plainResult, "plain assembly");
        var debugAsm = ShadercTestHelper.AssertValidTextResult(debugResult, "debug assembly");

        StringAssert.Contains(debugAsm, "OpSource GLSL");
        StringAssert.Contains(debugAsm, "OpName ");
        StringAssert.Contains(debugAsm, "OpLine ");
        StringAssert.Contains(debugAsm, "debug_test.frag");
        StringAssert.Contains(debugAsm, "customFragmentOutput");
        StringAssert.Contains(debugAsm, "localDebugVar");
        Assert.IsFalse(plainAsm.Contains("OpLine ", StringComparison.Ordinal),
            "Expected OpLine debug info to be omitted when debug info is disabled.");
    }

    [TestMethod]
    public void TestWarningsSuppressAndWarningsAsErrors()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();

        // Unknown extension with : warn reliably emits a preprocessor/compiler warning in glslang/shaderc.
        const string warningShader = """
            #version 450
            #extension GL_NONEXISTENT_TEST_EXTENSION : warn
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = vec4(1.0);
            }
            """;

        // 1. Default options: succeeds with >= 1 warning
        using (var defaultOptions = ShadercTestHelper.CreateOptions())
        using (var res = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, warningShader, shaderc_glsl_fragment_shader, "warn.frag", "main", defaultOptions),
            "default warnings"))
        {
            ShadercTestHelper.AssertValidSpirv(res, "default warnings");
            Assert.IsTrue(shaderc_result_get_num_warnings(res) >= 1,
                "Expected at least 1 warning for unsupported : warn extension.");
            var msg = shaderc_result_get_error_message(res);
            Assert.IsFalse(string.IsNullOrWhiteSpace(msg), "Expected warning message text.");
        }

        // 2. Warnings as errors: fails compilation
        using (var werrorOptions = ShadercTestHelper.CreateOptions())
        {
            shaderc_compile_options_set_warnings_as_errors(werrorOptions);
            using var res = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv(
                    compiler, warningShader, shaderc_glsl_fragment_shader, "warn.frag", "main", werrorOptions),
                "warnings as errors");
            Assert.AreEqual(shaderc_compilation_status_compilation_error, shaderc_result_get_compilation_status(res));
            Assert.IsTrue(shaderc_result_get_num_errors(res) >= 1);
            Assert.IsFalse(string.IsNullOrWhiteSpace(shaderc_result_get_error_message(res)));
        }

        // 3. Suppress warnings overrides warnings-as-errors (per shaderc.h)
        using (var suppressOptions = ShadercTestHelper.CreateOptions())
        {
            shaderc_compile_options_set_warnings_as_errors(suppressOptions);
            shaderc_compile_options_set_suppress_warnings(suppressOptions);
            using var res = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv(
                    compiler, warningShader, shaderc_glsl_fragment_shader, "warn.frag", "main", suppressOptions),
                "suppress warnings");
            ShadercTestHelper.AssertValidSpirv(res, "suppress warnings");
            Assert.AreEqual((nuint)0, shaderc_result_get_num_warnings(res));
            Assert.AreEqual((nuint)0, shaderc_result_get_num_errors(res));
        }
    }

    [TestMethod]
    public void TestBindingBaseAutoBindAutoMapAndPreserveBindings()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();

        // Auto-bind uniforms + binding base (global and per-stage) + auto-map locations
        const string unboundShader = """
            #version 450
            in vec4 inColor;
            out vec4 outColor;
            uniform UBO {
                vec4 multiplier;
            } ubo;
            layout(std430) buffer SSBO {
                vec4 bias;
            } ssbo;
            void main() {
                outColor = inColor * ubo.multiplier + ssbo.bias;
            }
            """;

        using (var options = ShadercTestHelper.CreateOptions())
        {
            shaderc_compile_options_set_auto_bind_uniforms(options, true);
            shaderc_compile_options_set_auto_map_locations(options, true);
            shaderc_compile_options_set_binding_base(options, shaderc_uniform_kind_buffer, 10);
            shaderc_compile_options_set_binding_base_for_stage(options, shaderc_glsl_fragment_shader, shaderc_uniform_kind_storage_buffer, 20);

            using var asmResult = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv_assembly(
                    compiler, unboundShader, shaderc_glsl_fragment_shader, "autobind.frag", "main", options),
                "auto-bind/auto-map");
            var asm = ShadercTestHelper.AssertValidTextResult(asmResult, "auto-bind/auto-map");
            StringAssert.Contains(asm, "Binding 10");
            StringAssert.Contains(asm, "Binding 20");
            StringAssert.Contains(asm, "Location 0");
        }

        // Preserve bindings keeps unused bindings intact under optimization
        const string unusedBindingShader = """
            #version 450
            layout(set = 0, binding = 7) uniform UnusedBlock {
                vec4 ignored;
            } unusedUbo;
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = vec4(1.0);
            }
            """;

        using (var preserveOptions = ShadercTestHelper.CreateOptions())
        {
            shaderc_compile_options_set_optimization_level(preserveOptions, shaderc_optimization_level_performance);
            shaderc_compile_options_set_preserve_bindings(preserveOptions, true);

            using var asmResult = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv_assembly(
                    compiler, unusedBindingShader, shaderc_glsl_fragment_shader, "preserve.frag", "main", preserveOptions),
                "preserve bindings");
            var asm = ShadercTestHelper.AssertValidTextResult(asmResult, "preserve bindings");
            StringAssert.Contains(asm, "Binding 7");
        }
    }

    [TestMethod]
    public void TestVulkanRulesRelaxedAndAutoCombinedImageSampler()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();

        // OpenGL-style shader using gl_VertexID under Vulkan target env:
        // fails under strict Vulkan rules, succeeds with relaxed Vulkan rules.
        const string glVertexIdShader = """
            #version 450
            void main() {
                gl_Position = vec4(float(gl_VertexID), 0.0, 0.0, 1.0);
            }
            """;

        using (var strictOptions = ShadercTestHelper.CreateOptions())
        {
            shaderc_compile_options_set_vulkan_rules_relaxed(strictOptions, false);
            using var strictResult = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv(
                    compiler, glVertexIdShader, shaderc_glsl_vertex_shader, "strict.vert", "main", strictOptions),
                "strict Vulkan rules");
            Assert.AreEqual(shaderc_compilation_status_compilation_error, shaderc_result_get_compilation_status(strictResult));
            Assert.IsTrue(shaderc_result_get_num_errors(strictResult) > 0);
        }

        using (var relaxedOptions = ShadercTestHelper.CreateOptions())
        {
            shaderc_compile_options_set_vulkan_rules_relaxed(relaxedOptions, true);
            using var relaxedResult = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv(
                    compiler, glVertexIdShader, shaderc_glsl_vertex_shader, "relaxed.vert", "main", relaxedOptions),
                "relaxed Vulkan rules");
            ShadercTestHelper.AssertValidSpirv(relaxedResult, "relaxed Vulkan rules");
        }

        // Auto combined image sampler upgrades separate texture + sampler into OpTypeSampledImage.
        const string separateSamplerShader = """
            #version 450
            layout(set = 0, binding = 0) uniform texture2D tex;
            layout(set = 0, binding = 1) uniform sampler samp;
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = texture(sampler2D(tex, samp), vec2(0.5));
            }
            """;

        using var combinedOptions = ShadercTestHelper.CreateOptions();
        shaderc_compile_options_set_auto_combined_image_sampler(combinedOptions, true);
        using var combinedAsmResult = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv_assembly(
                compiler, separateSamplerShader, shaderc_glsl_fragment_shader, "combined.frag", "main", combinedOptions),
            "auto combined image sampler");
        var combinedAsm = ShadercTestHelper.AssertValidTextResult(combinedAsmResult, "auto combined image sampler");
        StringAssert.Contains(combinedAsm, "OpTypeSampledImage");
        Assert.IsFalse(combinedAsm.Contains("OpTypeSampler", StringComparison.Ordinal),
            "Expected OpTypeSampler to be eliminated when auto_combined_image_sampler is enabled.");
    }

    [TestMethod]
    public void TestMaxIdBoundOption()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        using var options = ShadercTestHelper.CreateOptions();

        try
        {
            // Set a non-default ID bound with optimization enabled so SPIRV-Tools consumes it.
            shaderc_compile_options_set_optimization_level(options, shaderc_optimization_level_performance);
            shaderc_compile_options_set_max_id_bound(options, 1024u);
        }
        catch (EntryPointNotFoundException) when (OperatingSystem.IsWindows() && !TestPlatform.IsAlpineTestEnvironment)
        {
            // Older Windows Silk.NET.Shaderc.Native binaries do not export shaderc_compile_options_set_max_id_bound.
            Assert.Inconclusive("The bundled Windows shaderc_shared.dll does not export shaderc_compile_options_set_max_id_bound.");
        }

        const string source = """
            #version 450
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = vec4(1.0);
            }
            """;

        using var result = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, source, shaderc_glsl_fragment_shader, "max_id.frag", "main", options),
            "max_id_bound");
        var spv = ShadercTestHelper.AssertValidSpirv(result, "max_id_bound");
        var idBound = ShadercTestHelper.ReadSpirvIdBound(spv);
        Assert.IsTrue(idBound > 0 && idBound <= 1024u, $"Expected SPIR-V ID bound in (0, 1024], got {idBound}.");
    }

    [TestMethod]
    public void TestInvertYOption()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        using var normalOptions = ShadercTestHelper.CreateOptions();
        using var invertOptions = ShadercTestHelper.CreateOptions();

        // Verify invert_y option works on GLSL vertex shaders and produces OpFNegate on HLSL vertex SV_Position.
        shaderc_compile_options_set_invert_y(normalOptions, false);
        shaderc_compile_options_set_invert_y(invertOptions, true);

        const string glslVert = """
            #version 450
            layout(location = 0) in vec4 inPos;
            void main() {
                gl_Position = inPos;
            }
            """;
        using (var glslInvertResult = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, glslVert, shaderc_glsl_vertex_shader, "invert.vert", "main", invertOptions),
            "GLSL invert_y"))
        {
            ShadercTestHelper.AssertValidSpirv(glslInvertResult, "GLSL invert_y");
        }

        shaderc_compile_options_set_source_language(normalOptions, shaderc_source_language_hlsl);
        shaderc_compile_options_set_source_language(invertOptions, shaderc_source_language_hlsl);

        const string hlslVert = """
            float4 VSMain(float4 pos : POSITION) : SV_Position {
                return pos;
            }
            """;

        using var normalResult = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv_assembly(
                compiler, hlslVert, shaderc_vertex_shader, "invert.vs.hlsl", "VSMain", normalOptions),
            "normal Y");
        using var invertResult = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv_assembly(
                compiler, hlslVert, shaderc_vertex_shader, "invert.vs.hlsl", "VSMain", invertOptions),
            "inverted Y");

        var normalAsm = ShadercTestHelper.AssertValidTextResult(normalResult, "normal Y");
        var invertAsm = ShadercTestHelper.AssertValidTextResult(invertResult, "inverted Y");

        Assert.IsFalse(normalAsm.Contains("OpFNegate", StringComparison.Ordinal),
            "Did not expect OpFNegate when invert_y is false.");
        StringAssert.Contains(invertAsm, "OpFNegate");
    }

    [TestMethod]
    public void TestNanClampOption()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        using var defaultOptions = ShadercTestHelper.CreateOptions();
        using var nanClampOptions = ShadercTestHelper.CreateOptions();

        shaderc_compile_options_set_nan_clamp(defaultOptions, false);
        shaderc_compile_options_set_nan_clamp(nanClampOptions, true);

        const string clampShader = """
            #version 450
            layout(location = 0) in float x;
            layout(location = 0) out vec4 outColor;
            void main() {
                float a = min(x, 1.0);
                float b = max(a, 0.0);
                float c = clamp(x, 0.0, 1.0);
                outColor = vec4(a, b, c, 1.0);
            }
            """;

        using var defaultRes = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv_assembly(
                compiler, clampShader, shaderc_glsl_fragment_shader, "nan.frag", "main", defaultOptions),
            "default min/max/clamp");
        using var nanRes = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv_assembly(
                compiler, clampShader, shaderc_glsl_fragment_shader, "nan.frag", "main", nanClampOptions),
            "nan_clamp min/max/clamp");

        var defaultAsm = ShadercTestHelper.AssertValidTextResult(defaultRes, "default min/max/clamp");
        var nanAsm = ShadercTestHelper.AssertValidTextResult(nanRes, "nan_clamp min/max/clamp");

        StringAssert.Contains(defaultAsm, "FMin");
        StringAssert.Contains(defaultAsm, "FMax");
        StringAssert.Contains(defaultAsm, "FClamp");

        StringAssert.Contains(nanAsm, "NMin");
        StringAssert.Contains(nanAsm, "NMax");
        StringAssert.Contains(nanAsm, "NClamp");
    }

    [TestMethod]
    public void TestResourceLimitOption()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        using var tightOptions = ShadercTestHelper.CreateOptions();
        using var roomyOptions = ShadercTestHelper.CreateOptions();

        shaderc_compile_options_set_limit(tightOptions, shaderc_limit_max_compute_work_group_size_x, 16);
        shaderc_compile_options_set_limit(roomyOptions, shaderc_limit_max_compute_work_group_size_x, 64);

        const string computeShader = """
            #version 450
            layout(local_size_x = 32, local_size_y = 1, local_size_z = 1) in;
            void main() {
            }
            """;

        using (var tightResult = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, computeShader, shaderc_glsl_compute_shader, "limit.comp", "main", tightOptions),
            "tight compute limit"))
        {
            Assert.AreEqual(shaderc_compilation_status_compilation_error, shaderc_result_get_compilation_status(tightResult));
            Assert.IsTrue(shaderc_result_get_num_errors(tightResult) > 0);
            Assert.IsFalse(string.IsNullOrWhiteSpace(shaderc_result_get_error_message(tightResult)));
        }

        using var roomyResult = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, computeShader, shaderc_glsl_compute_shader, "limit.comp", "main", roomyOptions),
            "roomy compute limit");
        ShadercTestHelper.AssertValidSpirv(roomyResult, "roomy compute limit");
    }

    [TestMethod]
    public void TestForcedVersionProfile()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        using var options = ShadercTestHelper.CreateOptions();
        shaderc_compile_options_set_forced_version_profile(options, 450, shaderc_profile_core);

        // Shader without #version directive compiles cleanly because 450 core is forced.
        const string noVersionShader = """
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = vec4(0.5, 0.25, 1.0, 1.0);
            }
            """;

        using var result = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, noVersionShader, shaderc_glsl_fragment_shader, "forced.frag", "main", options),
            "forced version 450 core");
        ShadercTestHelper.AssertValidSpirv(result, "forced version 450 core");
    }
}

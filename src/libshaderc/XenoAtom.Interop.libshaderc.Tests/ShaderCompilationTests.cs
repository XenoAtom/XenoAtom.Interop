// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Text;
using System.Text.RegularExpressions;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libshaderc;

[TestClass]
public class ShaderCompilationTests
{
    private const string VertexShaderGlsl = """
        #version 450
        layout(location = 0) in vec3 inPos;
        layout(location = 1) in vec3 inColor;
        layout(location = 0) out vec3 fragColor;
        layout(binding = 0) uniform UBO {
            mat4 mvp;
        } ubo;
        void main() {
            gl_Position = ubo.mvp * vec4(inPos, 1.0);
            fragColor = inColor;
        }
        """;

    private const string FragmentShaderGlsl = """
        #version 450
        layout(location = 0) in vec3 fragColor;
        layout(location = 0) out vec4 outColor;
        void main() {
            outColor = vec4(fragColor, 1.0);
        }
        """;

    private const string ComputeShaderGlsl = """
        #version 450
        layout(local_size_x = 8, local_size_y = 8, local_size_z = 1) in;
        layout(std430, binding = 0) buffer DataBuffer {
            float values[];
        } buf;
        void main() {
            uint idx = gl_GlobalInvocationID.x + gl_GlobalInvocationID.y * 64u;
            buf.values[idx] = buf.values[idx] * 2.0 + 1.0;
        }
        """;

    private const string GeometryShaderGlsl = """
        #version 450
        layout(points) in;
        layout(triangle_strip, max_vertices = 3) out;
        void main() {
            for (int i = 0; i < 3; ++i) {
                gl_Position = gl_in[0].gl_Position + vec4(float(i) * 0.1, 0.0, 0.0, 0.0);
                EmitVertex();
            }
            EndPrimitive();
        }
        """;

    private const string TessControlShaderGlsl = """
        #version 450
        layout(vertices = 3) out;
        void main() {
            if (gl_InvocationID == 0) {
                gl_TessLevelOuter[0] = 2.0;
                gl_TessLevelOuter[1] = 2.0;
                gl_TessLevelOuter[2] = 2.0;
                gl_TessLevelInner[0] = 2.0;
            }
            gl_out[gl_InvocationID].gl_Position = gl_in[gl_InvocationID].gl_Position;
        }
        """;

    private const string TessEvalShaderGlsl = """
        #version 450
        layout(triangles, equal_spacing, cw) in;
        void main() {
            gl_Position = gl_TessCoord.x * gl_in[0].gl_Position
                        + gl_TessCoord.y * gl_in[1].gl_Position
                        + gl_TessCoord.z * gl_in[2].gl_Position;
        }
        """;

    [TestMethod]
    public void TestCompileGlslStagesToSpv()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        using var options = ShadercTestHelper.CreateOptions();

        (string Name, shaderc_shader_kind Kind, string Source)[] stages =
        [
            ("vertex.vert", shaderc_glsl_vertex_shader, VertexShaderGlsl),
            ("fragment.frag", shaderc_glsl_fragment_shader, FragmentShaderGlsl),
            ("compute.comp", shaderc_glsl_compute_shader, ComputeShaderGlsl),
            ("geometry.geom", shaderc_glsl_geometry_shader, GeometryShaderGlsl),
            ("tess.tesc", shaderc_glsl_tess_control_shader, TessControlShaderGlsl),
            ("tess.tese", shaderc_glsl_tess_evaluation_shader, TessEvalShaderGlsl),
        ];

        foreach (var (name, kind, source) in stages)
        {
            using var result = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv(compiler, source, kind, name, "main", options),
                name);
            var spirv = ShadercTestHelper.AssertValidSpirv(result, name);
            Assert.AreEqual((nuint)0, shaderc_result_get_num_warnings(result), $"Unexpected warnings for {name}.");
            Assert.IsTrue(spirv.Length > 100, $"Expected non-trivial SPIR-V module for {name}, got {spirv.Length} bytes.");
        }
    }

    [TestMethod]
    public void TestCompileWithNullOptions()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        using var result = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, FragmentShaderGlsl, shaderc_glsl_fragment_shader, "null_opts.frag", "main", default),
            "null options");
        ShadercTestHelper.AssertValidSpirv(result, "null options");
    }

    [TestMethod]
    public void TestInferStageFromPragmaAndDefaultFallback()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();

        const string pragmaVertex = """
            #version 450
            #pragma shader_stage(vertex)
            void main() {
                gl_Position = vec4(0.0, 0.0, 0.0, 1.0);
            }
            """;

        using var inferred = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv_assembly(
                compiler, pragmaVertex, shaderc_glsl_infer_from_source, "inferred.glsl", "main", default),
            "infer from pragma");
        var inferredAsm = ShadercTestHelper.AssertValidTextResult(inferred, "infer from pragma");
        StringAssert.Contains(inferredAsm, "OpEntryPoint Vertex");

        using var fallback = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv_assembly(
                compiler, FragmentShaderGlsl, shaderc_glsl_default_fragment_shader, "fallback.glsl", "main", default),
            "default fragment fallback");
        var fallbackAsm = ShadercTestHelper.AssertValidTextResult(fallback, "default fragment fallback");
        StringAssert.Contains(fallbackAsm, "OpEntryPoint Fragment");
    }

    [TestMethod]
    public void TestCompileIntoSpvAssemblyAndAssembleRoundTrip()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        using var options = ShadercTestHelper.CreateOptions();

        string assembly;
        using (var asmResult = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv_assembly(
                compiler, VertexShaderGlsl, shaderc_glsl_vertex_shader, "vert.glsl", "main", options),
            "SPIR-V assembly"))
        {
            assembly = ShadercTestHelper.AssertValidTextResult(asmResult, "SPIR-V assembly");
            StringAssert.Contains(assembly, "OpCapability");
            StringAssert.Contains(assembly, "OpEntryPoint Vertex");
            StringAssert.Contains(assembly, "OpFunction ");
            StringAssert.Contains(assembly, "OpFunctionEnd");
        }

        using var assembled = ShadercTestHelper.CheckResult(
            shaderc_assemble_into_spv(compiler, assembly, options),
            "assemble SPIR-V");
        var spvBytes = ShadercTestHelper.AssertValidSpirv(assembled, "assemble SPIR-V");
        Assert.IsTrue(spvBytes.Length >= 20);
    }

    [TestMethod]
    public void TestCompileIntoPreprocessedText()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        using var options = ShadercTestHelper.CreateOptions();

        shaderc_compile_options_add_macro_definition(options, "GAIN", "3.5");
        shaderc_compile_options_add_macro_definition(options, "ENABLE_TINT", default);

        const string source = """
            #version 450
            #define MULTIPLY(a, b) ((a) * (b))
            layout(location = 0) out vec4 outColor;
            void main() {
            #ifdef ENABLE_TINT
                float s = MULTIPLY(0.25, GAIN);
            #else
                float s = 0.0;
            #endif
                outColor = vec4(s, s, s, 1.0);
            }
            """;

        using var result = ShadercTestHelper.CheckResult(
            shaderc_compile_into_preprocessed_text(
                compiler, source, shaderc_glsl_fragment_shader, "preproc.frag", "main", options),
            "preprocessed text");
        var text = ShadercTestHelper.AssertValidTextResult(result, "preprocessed text");
        var normalized = text.Replace(" ", string.Empty);
        StringAssert.Contains(normalized, "((0.25)*(3.5))");
        Assert.IsFalse(text.Contains("#ifdef", StringComparison.Ordinal), "Expected #ifdef directive to be stripped.");
        Assert.IsFalse(text.Contains("float s = 0.0;", StringComparison.Ordinal), "Expected inactive #else branch to be stripped.");
    }

    [TestMethod]
    public void TestCompileHlslStagesWithCustomEntryPoints()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        using var options = ShadercTestHelper.CreateOptions();
        shaderc_compile_options_set_source_language(options, shaderc_source_language_hlsl);

        const string hlslVertex = """
            struct VSInput {
                float3 pos : POSITION;
                float2 uv : TEXCOORD0;
            };
            struct VSOutput {
                float4 pos : SV_Position;
                float2 uv : TEXCOORD0;
            };
            VSOutput VSMain(VSInput input) {
                VSOutput output;
                output.pos = float4(input.pos, 1.0);
                output.uv = input.uv;
                return output;
            }
            """;

        const string hlslPixel = """
            struct PSInput {
                float4 pos : SV_Position;
                float2 uv : TEXCOORD0;
            };
            float4 PSMain(PSInput input) : SV_Target {
                return float4(input.uv, 0.5, 1.0);
            }
            """;

        const string hlslCompute = """
            RWStructuredBuffer<float> outputBuf : register(u0);
            [numthreads(8, 1, 1)]
            void CSMain(uint3 id : SV_DispatchThreadID) {
                outputBuf[id.x] = float(id.x) * 2.0;
            }
            """;

        (string FileName, shaderc_shader_kind Kind, string EntryPoint, string ExpectedExecModel, string Source)[] cases =
        [
            ("shader.vs.hlsl", shaderc_vertex_shader, "VSMain", "Vertex", hlslVertex),
            ("shader.ps.hlsl", shaderc_fragment_shader, "PSMain", "Fragment", hlslPixel),
            ("shader.cs.hlsl", shaderc_compute_shader, "CSMain", "GLCompute", hlslCompute),
        ];

        foreach (var (fileName, kind, entryPoint, expectedExecModel, source) in cases)
        {
            using var spvResult = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv(compiler, source, kind, fileName, entryPoint, options),
                $"HLSL {entryPoint} SPV");
            ShadercTestHelper.AssertValidSpirv(spvResult, $"HLSL {entryPoint} SPV");

            using var asmResult = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv_assembly(compiler, source, kind, fileName, entryPoint, options),
                $"HLSL {entryPoint} ASM");
            var asm = ShadercTestHelper.AssertValidTextResult(asmResult, $"HLSL {entryPoint} ASM");
            StringAssert.Contains(asm, $"OpEntryPoint {expectedExecModel}");
            StringAssert.Contains(asm, $"\"{entryPoint}\"");
        }
    }

    [TestMethod]
    public void TestHlslRegisterSetAndBindingOptions()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        using var options = ShadercTestHelper.CreateOptions();

        shaderc_compile_options_set_source_language(options, shaderc_source_language_hlsl);
        shaderc_compile_options_set_hlsl_io_mapping(options, true);
        shaderc_compile_options_set_hlsl_offsets(options, true);
        shaderc_compile_options_set_hlsl_functionality1(options, true);
        shaderc_compile_options_set_hlsl_16bit_types(options, false);
        shaderc_compile_options_set_hlsl_register_set_and_binding(options, "b0", "2", "5");
        shaderc_compile_options_set_hlsl_register_set_and_binding_for_stage(options, shaderc_fragment_shader, "b1", "3", "7");

        const string hlslPixel = """
            cbuffer Params0 : register(b0) {
                float4 tint0;
            };
            cbuffer Params1 : register(b1) {
                float4 tint1;
            };
            float4 PSMain() : SV_Target {
                return tint0 + tint1;
            }
            """;

        using var asmResult = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv_assembly(
                compiler, hlslPixel, shaderc_fragment_shader, "reg.ps.hlsl", "PSMain", options),
            "HLSL register set/binding");
        var asm = ShadercTestHelper.AssertValidTextResult(asmResult, "HLSL register set/binding");

        // Parse OpDecorate lines by SPIR-V variable ID to ensure DescriptorSet and Binding pairs match the same variable.
        var setsById = new Dictionary<string, int>(StringComparer.Ordinal);
        var bindingsById = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(asm, @"OpDecorate\s+(%\S+)\s+(DescriptorSet|Binding)\s+(\d+)"))
        {
            var id = m.Groups[1].Value;
            var kind = m.Groups[2].Value;
            var val = int.Parse(m.Groups[3].Value);
            if (kind == "DescriptorSet")
            {
                setsById[id] = val;
            }
            else
            {
                bindingsById[id] = val;
            }
        }

        var pairs = setsById
            .Where(kv => bindingsById.ContainsKey(kv.Key))
            .Select(kv => (Id: kv.Key, Set: kv.Value, Binding: bindingsById[kv.Key]))
            .ToList();

        Assert.IsTrue(pairs.Any(p => p.Set == 2 && p.Binding == 5),
            $"Expected a variable decorated with DescriptorSet 2 and Binding 5. Assembly:\n{asm}");
        Assert.IsTrue(pairs.Any(p => p.Set == 3 && p.Binding == 7),
            $"Expected a variable decorated with DescriptorSet 3 and Binding 7. Assembly:\n{asm}");
    }

    [TestMethod]
    public unsafe void TestRawUtf8OverloadAndLargeMultibyteShader()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();
        using var options = ShadercTestHelper.CreateOptions();

        // Build a shader well over 256 bytes (forcing Utf8CustomMarshaller heap allocation)
        // with multi-byte UTF-8 comments to verify byte length vs char length handling.
        var sb = new StringBuilder();
        sb.AppendLine("#version 450");
        sb.AppendLine("// Multi-byte UTF-8 comment: café résumé 日本語 シェーダー");
        for (var i = 0; i < 12; i++)
        {
            sb.AppendLine($"// Padding comment line {i}: verifying heap path > 256 bytes in Utf8CustomMarshaller — αβγδ");
        }
        sb.AppendLine("layout(location = 0) out vec4 outColor;");
        sb.AppendLine("void main() {");
        sb.AppendLine("    outColor = vec4(0.25, 0.5, 0.75, 1.0);");
        sb.AppendLine("}");

        var source = sb.ToString();
        Assert.IsTrue(Encoding.UTF8.GetByteCount(source) > source.Length, "Expected UTF-8 byte count to exceed UTF-16 char count.");
        Assert.IsTrue(Encoding.UTF8.GetByteCount(source) > 512, "Expected source to exceed 256-byte stack buffer.");

        // Managed ReadOnlySpan<char> overload
        byte[] managedSpv;
        using (var managedResult = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, source, shaderc_glsl_fragment_shader, "utf8.frag", "main", options),
            "managed UTF-8 shader"))
        {
            managedSpv = ShadercTestHelper.AssertValidSpirv(managedResult, "managed UTF-8 shader");
        }

        // Raw byte* + nuint overload
        var sourceBytes = Encoding.UTF8.GetBytes(source);
        var fileNameBytes = Encoding.UTF8.GetBytes("utf8.frag\0");
        var entryPointBytes = Encoding.UTF8.GetBytes("main\0");
        fixed (byte* srcPtr = sourceBytes)
        fixed (byte* filePtr = fileNameBytes)
        fixed (byte* entryPtr = entryPointBytes)
        {
            using var rawResult = ShadercTestHelper.CheckResult(
                shaderc_compile_into_spv(
                    compiler, srcPtr, (nuint)sourceBytes.Length, shaderc_glsl_fragment_shader, filePtr, entryPtr, options),
                "raw UTF-8 shader");
            var rawSpv = ShadercTestHelper.AssertValidSpirv(rawResult, "raw UTF-8 shader");
            CollectionAssert.AreEqual(managedSpv, rawSpv);
        }
    }
}

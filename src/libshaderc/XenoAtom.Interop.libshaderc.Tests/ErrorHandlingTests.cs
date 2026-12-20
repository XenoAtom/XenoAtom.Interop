// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libshaderc;

[TestClass]
public class ErrorHandlingTests
{
    [TestMethod]
    public void TestSyntaxError()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();

        const string badSyntax = """
            #version 450
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = vec4(1.0, 2.0, ;
            }
            """;

        using var result = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, badSyntax, shaderc_glsl_fragment_shader, "syntax_err.frag", "main", default),
            "syntax error");

        Assert.AreEqual(shaderc_compilation_status_compilation_error, shaderc_result_get_compilation_status(result));
        Assert.IsTrue(shaderc_result_get_num_errors(result) > 0);
        var msg = shaderc_result_get_error_message(result);
        Assert.IsFalse(string.IsNullOrWhiteSpace(msg));
        StringAssert.Contains(msg, "syntax_err.frag");
        Assert.AreEqual((nuint)0, shaderc_result_get_length(result));
    }

    [TestMethod]
    public void TestTypeError()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();

        const string typeError = """
            #version 450
            layout(location = 0) out vec4 outColor;
            void main() {
                vec3 rgb = vec3(1.0, 0.5, 0.25);
                outColor = rgb;
            }
            """;

        using var result = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, typeError, shaderc_glsl_fragment_shader, "type_err.frag", "main", default),
            "type error");

        Assert.AreEqual(shaderc_compilation_status_compilation_error, shaderc_result_get_compilation_status(result));
        Assert.IsTrue(shaderc_result_get_num_errors(result) > 0);
        var msg = shaderc_result_get_error_message(result);
        Assert.IsFalse(string.IsNullOrWhiteSpace(msg));
        StringAssert.Contains(msg, "type_err.frag");
    }

    [TestMethod]
    public void TestUndeclaredIdentifierError()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();

        const string undeclared = """
            #version 450
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = vec4(completelyUndefinedSymbol, 0.0, 0.0, 1.0);
            }
            """;

        using var result = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, undeclared, shaderc_glsl_fragment_shader, "undeclared.frag", "main", default),
            "undeclared identifier");

        Assert.AreEqual(shaderc_compilation_status_compilation_error, shaderc_result_get_compilation_status(result));
        Assert.IsTrue(shaderc_result_get_num_errors(result) > 0);
        var msg = shaderc_result_get_error_message(result);
        StringAssert.Contains(msg, "completelyUndefinedSymbol");
    }

    [TestMethod]
    public void TestInvalidStageInference()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();

        // No #pragma shader_stage(...) annotation while requesting infer_from_source
        const string noStagePragma = """
            #version 450
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = vec4(1.0);
            }
            """;

        using var result = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, noStagePragma, shaderc_glsl_infer_from_source, "no_stage.glsl", "main", default),
            "invalid stage");

        Assert.AreEqual(shaderc_compilation_status_invalid_stage, shaderc_result_get_compilation_status(result));
        Assert.AreEqual((nuint)0, shaderc_result_get_length(result));
        Assert.IsNotNull(shaderc_result_get_error_message(result));
    }

    [TestMethod]
    public void TestInvalidSpirvAssembly()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();

        const string badAsm = "OpNotARealInstruction %1 %2\n";
        using var result = ShadercTestHelper.CheckResult(
            shaderc_assemble_into_spv(compiler, badAsm, default),
            "invalid SPIR-V assembly");

        Assert.AreEqual(shaderc_compilation_status_invalid_assembly, shaderc_result_get_compilation_status(result));
        Assert.IsTrue(shaderc_result_get_num_errors(result) > 0);
        var msg = shaderc_result_get_error_message(result);
        Assert.IsFalse(string.IsNullOrWhiteSpace(msg));
    }

    [TestMethod]
    public void TestEmptyDefaultSpanInputsDoNotCrash()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();

        // Regression test: ReadOnlySpan<char>.Empty for source/file/entry must not pass NULL to C strings.
        using var result = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, ReadOnlySpan<char>.Empty, shaderc_glsl_fragment_shader, ReadOnlySpan<char>.Empty, "main", default),
            "empty default span source");

        Assert.AreEqual(shaderc_compilation_status_compilation_error, shaderc_result_get_compilation_status(result));
        Assert.IsTrue(shaderc_result_get_num_errors(result) > 0);
    }

    [TestMethod]
    public unsafe void TestErrorMessageRawPointerMatchesManagedString()
    {
        using var compiler = ShadercTestHelper.CreateCompiler();

        const string broken = "#version 450\nvoid main() { missing_var = 1; }\n";
        using var result = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, broken, shaderc_glsl_vertex_shader, "raw_err.vert", "main", default),
            "raw error pointer");

        Assert.AreEqual(shaderc_compilation_status_compilation_error, shaderc_result_get_compilation_status(result));
        var managedMsg = shaderc_result_get_error_message(result);
        var rawPtr = shaderc_result_get_error_message_(result);
        Assert.IsTrue(rawPtr != null);
        var rawMsg = Marshal.PtrToStringUTF8((nint)rawPtr);
        Assert.AreEqual(managedMsg, rawMsg);
        StringAssert.Contains(managedMsg, "missing_var");
    }
}

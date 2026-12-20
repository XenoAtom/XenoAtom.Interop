// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libshaderc;

internal static unsafe class ShadercTestHelper
{
    public const uint SpirvMagicNumber = 0x07230203u;

    public sealed class CheckedCompiler : IDisposable
    {
        private shaderc_compiler_t _handle;

        public CheckedCompiler()
        {
            _handle = shaderc_compiler_initialize();
            Assert.AreNotEqual(default, _handle, "shaderc_compiler_initialize returned a null handle.");
        }

        public shaderc_compiler_t Handle => _handle;

        public static implicit operator shaderc_compiler_t(CheckedCompiler wrapper) => wrapper._handle;

        public void Dispose()
        {
            if (_handle != default)
            {
                shaderc_compiler_release(_handle);
                _handle = default;
            }
        }
    }

    public sealed class CheckedOptions : IDisposable
    {
        private shaderc_compile_options_t _handle;

        public CheckedOptions(shaderc_compile_options_t handle)
        {
            Assert.AreNotEqual(default, handle, "shaderc compile options handle was null.");
            _handle = handle;
        }

        public shaderc_compile_options_t Handle => _handle;

        public static implicit operator shaderc_compile_options_t(CheckedOptions wrapper) => wrapper._handle;

        public void Dispose()
        {
            if (_handle != default)
            {
                shaderc_compile_options_release(_handle);
                _handle = default;
            }
        }
    }

    public sealed class CheckedResult : IDisposable
    {
        private shaderc_compilation_result_t _handle;

        public CheckedResult(shaderc_compilation_result_t handle, string? context = null)
        {
            Assert.AreNotEqual(default, handle, $"{context ?? "shaderc compilation"} returned a null result handle.");
            _handle = handle;
        }

        public shaderc_compilation_result_t Handle => _handle;

        public static implicit operator shaderc_compilation_result_t(CheckedResult wrapper) => wrapper._handle;

        public void Dispose()
        {
            if (_handle != default)
            {
                shaderc_result_release(_handle);
                _handle = default;
            }
        }
    }

    public static CheckedCompiler CreateCompiler() => new();

    public static CheckedOptions CreateOptions() => new(shaderc_compile_options_initialize());

    public static CheckedOptions CloneOptions(shaderc_compile_options_t options) => new(shaderc_compile_options_clone(options));

    public static CheckedResult CheckResult(shaderc_compilation_result_t result, string? context = null) => new(result, context);

    public static byte[] AssertValidSpirv(shaderc_compilation_result_t result, string? context = null)
    {
        Assert.AreNotEqual(default, result, $"{context ?? "SPIR-V compilation"} returned a null result handle.");

        var status = shaderc_result_get_compilation_status(result);
        var errorMessage = shaderc_result_get_error_message(result);
        Assert.AreEqual(
            shaderc_compilation_status_success,
            status,
            $"{context ?? "SPIR-V compilation"} failed with status {status}: {errorMessage}");
        Assert.AreEqual((nuint)0, shaderc_result_get_num_errors(result), $"Expected 0 errors. Message: {errorMessage}");

        var length = shaderc_result_get_length(result);
        Assert.IsTrue(length >= 20, $"SPIR-V binary too short ({length} bytes, expected >= 20 header bytes).");
        Assert.AreEqual((nuint)0, length % 4, $"SPIR-V binary length ({length}) must be 4-byte word-aligned.");

        var bytesPtr = shaderc_result_get_bytes(result);
        Assert.IsTrue(bytesPtr != null, "SPIR-V result bytes pointer was null.");

        var bytes = new ReadOnlySpan<byte>(bytesPtr, checked((int)length)).ToArray();
        var magic = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0, 4));
        Assert.AreEqual(SpirvMagicNumber, magic, $"Unexpected SPIR-V magic number: 0x{magic:X8}.");

        var version = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4, 4));
        Assert.IsTrue(version >= (uint)shaderc_spirv_version_1_0, $"Unexpected SPIR-V version word: 0x{version:X8}.");

        var idBound = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12, 4));
        Assert.IsTrue(idBound > 0, "SPIR-V ID bound should be greater than 0.");

        var schema = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(16, 4));
        Assert.AreEqual(0u, schema, "SPIR-V header schema word must be 0.");

        return bytes;
    }

    public static uint ReadSpirvVersion(byte[] spirvBytes)
    {
        Assert.IsTrue(spirvBytes.Length >= 8);
        return BinaryPrimitives.ReadUInt32LittleEndian(spirvBytes.AsSpan(4, 4));
    }

    public static uint ReadSpirvIdBound(byte[] spirvBytes)
    {
        Assert.IsTrue(spirvBytes.Length >= 16);
        return BinaryPrimitives.ReadUInt32LittleEndian(spirvBytes.AsSpan(12, 4));
    }

    public static string AssertValidTextResult(shaderc_compilation_result_t result, string? context = null)
    {
        Assert.AreNotEqual(default, result, $"{context ?? "Compilation"} returned a null result handle.");

        var status = shaderc_result_get_compilation_status(result);
        var errorMessage = shaderc_result_get_error_message(result);
        Assert.AreEqual(
            shaderc_compilation_status_success,
            status,
            $"{context ?? "Compilation"} failed with status {status}: {errorMessage}");
        Assert.AreEqual((nuint)0, shaderc_result_get_num_errors(result), $"Expected 0 errors. Message: {errorMessage}");

        var length = shaderc_result_get_length(result);
        Assert.IsTrue(length > 0, "Expected non-empty compilation output text.");

        var bytesPtr = shaderc_result_get_bytes(result);
        Assert.IsTrue(bytesPtr != null, "Result bytes pointer was null.");

        return Encoding.UTF8.GetString(bytesPtr, checked((int)length));
    }
}

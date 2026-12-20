// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libshaderc;

[TestClass]
public unsafe class IncludeCallbackTests
{
    private sealed record IncludeRequestRecord(
        string RequestedSource,
        shaderc_include_type Type,
        string RequestingSource,
        nuint IncludeDepth);

    private sealed class VirtualIncluderContext : IDisposable
    {
        private readonly object _sync = new();
        private readonly List<IncludeRequestRecord> _requests = [];
        private Exception? _callbackException;
        private shaderc_include_result* _emergencyErrorResult;
        private GCHandle _selfHandle;
        private bool _disposed;

        private int _resolvedCount;
        private int _releasedCount;
        private int _activeAllocations;

        public Dictionary<string, string> RelativeFiles { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> StandardFiles { get; } = new(StringComparer.Ordinal);
        public string? ThrowOnRequestedSource { get; set; }

        public VirtualIncluderContext()
        {
            _selfHandle = GCHandle.Alloc(this);
            // Preallocate a static emergency fallback include_result so the unmanaged callback
            // never needs to allocate inside its catch block (nor return null, which shaderc dereferences).
            var emergency = (shaderc_include_result*)NativeMemory.AllocZeroed((nuint)sizeof(shaderc_include_result));
            try
            {
                emergency->source_name = AllocUtf8(string.Empty, out emergency->source_name_length);
                emergency->content = AllocUtf8("Includer callback internal error", out emergency->content_length);
                emergency->user_data = (void*)GCHandle.ToIntPtr(_selfHandle);
                _emergencyErrorResult = emergency;
            }
            catch
            {
                FreeIncludeResultBuffersAndStruct(emergency);
                _selfHandle.Free();
                throw;
            }
        }

        public void* UserDataPtr => (void*)GCHandle.ToIntPtr(_selfHandle);

        public shaderc_include_result* EmergencyErrorResult => _emergencyErrorResult;

        public IReadOnlyList<IncludeRequestRecord> GetRequestsSnapshot()
        {
            lock (_sync)
            {
                return [.. _requests];
            }
        }

        public Exception? CallbackException
        {
            get
            {
                lock (_sync)
                {
                    return _callbackException;
                }
            }
        }

        public int ResolvedCount => Volatile.Read(ref _resolvedCount);
        public int ReleasedCount => Volatile.Read(ref _releasedCount);
        public int ActiveAllocations => Volatile.Read(ref _activeAllocations);

        public void AddRequest(IncludeRequestRecord record)
        {
            lock (_sync)
            {
                _requests.Add(record);
            }
        }

        public void RecordException(Exception ex)
        {
            lock (_sync)
            {
                _callbackException ??= ex;
            }
        }

        public void RecordResolved()
        {
            Interlocked.Increment(ref _resolvedCount);
            Interlocked.Increment(ref _activeAllocations);
        }

        public void RecordReleased()
        {
            Interlocked.Increment(ref _releasedCount);
            Interlocked.Decrement(ref _activeAllocations);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            if (_emergencyErrorResult != null)
            {
                FreeIncludeResultBuffersAndStruct(_emergencyErrorResult);
                _emergencyErrorResult = null;
            }

            if (_selfHandle.IsAllocated)
            {
                _selfHandle.Free();
            }
        }
    }

    private static byte* AllocUtf8(string text, out nuint byteLength)
    {
        var byteCount = Encoding.UTF8.GetByteCount(text);
        // Allocate at least 1 byte so the pointer is always valid/non-null even for empty strings (e.g. error source_name = "").
        var buffer = (byte*)NativeMemory.Alloc((nuint)(byteCount + 1));
        if (byteCount > 0)
        {
            Encoding.UTF8.GetBytes(text, new Span<byte>(buffer, byteCount));
        }
        buffer[byteCount] = 0;
        byteLength = (nuint)byteCount;
        return buffer;
    }

    private static void FreeIncludeResultBuffersAndStruct(shaderc_include_result* includeResult)
    {
        if (includeResult == null)
        {
            return;
        }
        if (includeResult->source_name != null)
        {
            NativeMemory.Free(includeResult->source_name);
            includeResult->source_name = null;
        }
        if (includeResult->content != null)
        {
            NativeMemory.Free(includeResult->content);
            includeResult->content = null;
        }
        NativeMemory.Free(includeResult);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static shaderc_include_result* ResolveIncludeCallback(
        void* userData,
        byte* requestedSource,
        int type,
        byte* requestingSource,
        nuint includeDepth)
    {
        VirtualIncluderContext? context = null;
        shaderc_include_result* result = null;
        try
        {
            context = (VirtualIncluderContext)GCHandle.FromIntPtr((nint)userData).Target!;
            var requested = Marshal.PtrToStringUTF8((nint)requestedSource) ?? string.Empty;
            var requesting = Marshal.PtrToStringUTF8((nint)requestingSource) ?? string.Empty;
            var includeType = (shaderc_include_type)type;

            context.AddRequest(new IncludeRequestRecord(requested, includeType, requesting, includeDepth));

            if (string.Equals(context.ThrowOnRequestedSource, requested, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Injected callback failure for '{requested}'.");
            }

            result = (shaderc_include_result*)NativeMemory.AllocZeroed((nuint)sizeof(shaderc_include_result));

            var table = includeType == shaderc_include_type_standard
                ? context.StandardFiles
                : context.RelativeFiles;

            if (table.TryGetValue(requested, out var content))
            {
                var resolvedName = includeType == shaderc_include_type_standard
                    ? $"/sys/{requested}"
                    : $"/local/{requested}";
                result->source_name = AllocUtf8(resolvedName, out result->source_name_length);
                result->content = AllocUtf8(content, out result->content_length);
            }
            else
            {
                // Per shaderc.h: for a failed inclusion, set source_name to empty string and content to the error message.
                result->source_name = AllocUtf8(string.Empty, out result->source_name_length);
                result->content = AllocUtf8($"Include file not found: {requested}", out result->content_length);
            }

            result->user_data = userData;
            context.RecordResolved();
            return result;
        }
        catch (Exception ex)
        {
            // Never let managed exceptions escape an [UnmanagedCallersOnly] boundary, and never allocate in catch.
            try
            {
                FreeIncludeResultBuffersAndStruct(result);
            }
            catch
            {
                // Best-effort cleanup; never throw across unmanaged boundary.
            }

            if (context is not null)
            {
                try
                {
                    context.RecordException(ex);
                    context.RecordResolved();
                }
                catch
                {
                    // Best-effort diagnostics; never throw across unmanaged boundary.
                }

                return context.EmergencyErrorResult;
            }

            return null;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ReleaseIncludeCallback(void* userData, shaderc_include_result* includeResult)
    {
        if (includeResult == null)
        {
            return;
        }

        VirtualIncluderContext? context = null;
        try
        {
            if (userData != null)
            {
                context = (VirtualIncluderContext?)GCHandle.FromIntPtr((nint)userData).Target;
                context?.RecordReleased();
            }

            // Leave ownership of the preallocated emergency error result with the context's Dispose().
            if (context is not null && includeResult == context.EmergencyErrorResult)
            {
                return;
            }

            FreeIncludeResultBuffersAndStruct(includeResult);
        }
        catch
        {
            // Never let a managed exception escape an [UnmanagedCallersOnly] callback.
        }
    }

    [TestMethod]
    public void TestRelativeAndStandardIncludes()
    {
        using var context = new VirtualIncluderContext();
        context.RelativeFiles["common.glsl"] = """
            const float LOCAL_SCALE = 0.5;
            vec3 applyLocal(vec3 c) { return c * LOCAL_SCALE; }
            """;
        context.StandardFiles["sys.glsl"] = """
            #define SYS_BIAS 0.25
            vec3 applySys(vec3 c) { return c + vec3(SYS_BIAS); }
            """;

        const string mainSource = """
            #version 450
            #include "common.glsl"
            #include <sys.glsl>
            layout(location = 0) in vec3 inColor;
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = vec4(applySys(applyLocal(inColor)), 1.0);
            }
            """;

        using var compiler = ShadercTestHelper.CreateCompiler();
        using var options = ShadercTestHelper.CreateOptions();

        shaderc_compile_options_set_include_callbacks(
            options,
            new shaderc_include_resolve_fn(&ResolveIncludeCallback),
            new shaderc_include_result_release_fn(&ReleaseIncludeCallback),
            context.UserDataPtr);

        // Compile to SPIR-V binary
        using (var spvResult = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, mainSource, shaderc_glsl_fragment_shader, "main.frag", "main", options),
            "relative + standard includes SPV"))
        {
            ShadercTestHelper.AssertValidSpirv(spvResult, "relative + standard includes SPV");
        }

        var requests = context.GetRequestsSnapshot();
        Assert.IsNull(context.CallbackException);
        Assert.AreEqual(2, requests.Count);
        Assert.AreEqual("common.glsl", requests[0].RequestedSource);
        Assert.AreEqual(shaderc_include_type_relative, requests[0].Type);
        Assert.AreEqual("main.frag", requests[0].RequestingSource);
        Assert.AreEqual((nuint)1, requests[0].IncludeDepth);

        Assert.AreEqual("sys.glsl", requests[1].RequestedSource);
        Assert.AreEqual(shaderc_include_type_standard, requests[1].Type);
        Assert.AreEqual("main.frag", requests[1].RequestingSource);
        Assert.AreEqual((nuint)1, requests[1].IncludeDepth);

        Assert.AreEqual(2, context.ResolvedCount);
        Assert.AreEqual(2, context.ReleasedCount);
        Assert.AreEqual(0, context.ActiveAllocations);

        // Also verify preprocessed text substitution
        using (var preprocResult = ShadercTestHelper.CheckResult(
            shaderc_compile_into_preprocessed_text(
                compiler, mainSource, shaderc_glsl_fragment_shader, "main.frag", "main", options),
            "preprocessed includes"))
        {
            var preprocessed = ShadercTestHelper.AssertValidTextResult(preprocResult, "preprocessed includes");
            var normalized = preprocessed.Replace(" ", string.Empty);
            StringAssert.Contains(preprocessed, "LOCAL_SCALE");
            StringAssert.Contains(normalized, "vec3(0.25)");
            Assert.IsFalse(preprocessed.Contains("#include", StringComparison.Ordinal));
        }

        Assert.AreEqual(4, context.ResolvedCount);
        Assert.AreEqual(4, context.ReleasedCount);
        Assert.AreEqual(0, context.ActiveAllocations);
    }

    [TestMethod]
    public void TestNestedIncludesAndDepthTracking()
    {
        using var context = new VirtualIncluderContext();
        context.RelativeFiles["level1.glsl"] = """
            #include "level2.glsl"
            float level1Func(float x) { return level2Func(x) + 1.0; }
            """;
        context.RelativeFiles["level2.glsl"] = """
            #include <leaf.glsl>
            float level2Func(float x) { return x * LEAF_FACTOR; }
            """;
        context.StandardFiles["leaf.glsl"] = """
            const float LEAF_FACTOR = 2.0;
            """;

        const string mainSource = """
            #version 450
            #include "level1.glsl"
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = vec4(level1Func(0.5));
            }
            """;

        using var compiler = ShadercTestHelper.CreateCompiler();
        using var options = ShadercTestHelper.CreateOptions();

        shaderc_compile_options_set_include_callbacks(
            options,
            new shaderc_include_resolve_fn(&ResolveIncludeCallback),
            new shaderc_include_result_release_fn(&ReleaseIncludeCallback),
            context.UserDataPtr);

        using (var result = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, mainSource, shaderc_glsl_fragment_shader, "root.frag", "main", options),
            "nested includes"))
        {
            ShadercTestHelper.AssertValidSpirv(result, "nested includes");
        }

        var requests = context.GetRequestsSnapshot();
        Assert.IsNull(context.CallbackException);
        Assert.AreEqual(3, requests.Count);

        Assert.AreEqual(new IncludeRequestRecord("level1.glsl", shaderc_include_type_relative, "root.frag", 1), requests[0]);
        Assert.AreEqual(new IncludeRequestRecord("level2.glsl", shaderc_include_type_relative, "/local/level1.glsl", 2), requests[1]);
        Assert.AreEqual(new IncludeRequestRecord("leaf.glsl", shaderc_include_type_standard, "/local/level2.glsl", 3), requests[2]);

        Assert.AreEqual(3, context.ResolvedCount);
        Assert.AreEqual(3, context.ReleasedCount);
        Assert.AreEqual(0, context.ActiveAllocations);
    }

    [TestMethod]
    public void TestUnicodeIncludeFilenameAndMultibyteContent()
    {
        using var context = new VirtualIncluderContext();
        const string unicodeHeader = "héader_日本語.glsl";
        context.RelativeFiles[unicodeHeader] = """
            // UTF-8 comment with multibyte characters: café résumé 日本語 αβγδ
            const float UNICODE_SCALE = 0.75;
            vec4 applyUnicodeScale(vec4 c) { return c * UNICODE_SCALE; }
            """;

        const string mainSource = """
            #version 450
            #include "héader_日本語.glsl"
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = applyUnicodeScale(vec4(1.0));
            }
            """;

        using var compiler = ShadercTestHelper.CreateCompiler();
        using var options = ShadercTestHelper.CreateOptions();

        shaderc_compile_options_set_include_callbacks(
            options,
            new shaderc_include_resolve_fn(&ResolveIncludeCallback),
            new shaderc_include_result_release_fn(&ReleaseIncludeCallback),
            context.UserDataPtr);

        using (var result = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, mainSource, shaderc_glsl_fragment_shader, "unicode_root.frag", "main", options),
            "unicode include"))
        {
            ShadercTestHelper.AssertValidSpirv(result, "unicode include");
        }

        var requests = context.GetRequestsSnapshot();
        Assert.IsNull(context.CallbackException);
        Assert.AreEqual(1, requests.Count);
        Assert.AreEqual(unicodeHeader, requests[0].RequestedSource);
        Assert.AreEqual(1, context.ResolvedCount);
        Assert.AreEqual(1, context.ReleasedCount);
        Assert.AreEqual(0, context.ActiveAllocations);
    }

    [TestMethod]
    public void TestMissingIncludeReportsErrorAndReleasesResult()
    {
        using var context = new VirtualIncluderContext();
        context.RelativeFiles["existing.glsl"] = "const float OK_VAL = 1.0;\n";

        const string mainSource = """
            #version 450
            #include "existing.glsl"
            #include "does_not_exist.glsl"
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = vec4(OK_VAL);
            }
            """;

        using var compiler = ShadercTestHelper.CreateCompiler();
        using var options = ShadercTestHelper.CreateOptions();

        shaderc_compile_options_set_include_callbacks(
            options,
            new shaderc_include_resolve_fn(&ResolveIncludeCallback),
            new shaderc_include_result_release_fn(&ReleaseIncludeCallback),
            context.UserDataPtr);

        using (var result = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, mainSource, shaderc_glsl_fragment_shader, "missing_inc.frag", "main", options),
            "missing include"))
        {
            Assert.AreEqual(shaderc_compilation_status_compilation_error, shaderc_result_get_compilation_status(result));
            Assert.IsTrue(shaderc_result_get_num_errors(result) > 0);
            var errorMessage = shaderc_result_get_error_message(result);
            StringAssert.Contains(errorMessage, "Include file not found: does_not_exist.glsl");
        }

        Assert.IsNull(context.CallbackException);
        // glslang retries a failed relative #include as a standard include before reporting an error.
        Assert.IsTrue(context.ResolvedCount >= 2, $"Expected at least 2 resolve calls, got {context.ResolvedCount}.");
        Assert.AreEqual(context.ResolvedCount, context.ReleasedCount, "Release callback must be called even for failed include results.");
        Assert.AreEqual(0, context.ActiveAllocations);
    }

    [TestMethod]
    public void TestCallbackExceptionIsContainedWithoutEscaping()
    {
        using var context = new VirtualIncluderContext
        {
            ThrowOnRequestedSource = "boom.glsl"
        };

        const string mainSource = """
            #version 450
            #include "boom.glsl"
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = vec4(1.0);
            }
            """;

        using var compiler = ShadercTestHelper.CreateCompiler();
        using var options = ShadercTestHelper.CreateOptions();

        shaderc_compile_options_set_include_callbacks(
            options,
            new shaderc_include_resolve_fn(&ResolveIncludeCallback),
            new shaderc_include_result_release_fn(&ReleaseIncludeCallback),
            context.UserDataPtr);

        using (var result = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, mainSource, shaderc_glsl_fragment_shader, "boom.frag", "main", options),
            "callback exception containment"))
        {
            Assert.AreEqual(shaderc_compilation_status_compilation_error, shaderc_result_get_compilation_status(result));
            Assert.IsTrue(shaderc_result_get_num_errors(result) > 0);
            StringAssert.Contains(shaderc_result_get_error_message(result), "Includer callback internal error");
        }

        Assert.IsNotNull(context.CallbackException);
        Assert.IsInstanceOfType<InvalidOperationException>(context.CallbackException);
        Assert.IsTrue(context.ResolvedCount >= 1);
        Assert.AreEqual(context.ResolvedCount, context.ReleasedCount);
        Assert.AreEqual(0, context.ActiveAllocations);
    }

    [TestMethod]
    public void TestClonedOptionsPreserveIncludeCallbacks()
    {
        using var context = new VirtualIncluderContext();
        context.RelativeFiles["shared.glsl"] = "const vec4 SHARED_COLOR = vec4(0.1, 0.2, 0.3, 1.0);\n";

        const string source = """
            #version 450
            #include "shared.glsl"
            layout(location = 0) out vec4 outColor;
            void main() {
                outColor = SHARED_COLOR;
            }
            """;

        using var compiler = ShadercTestHelper.CreateCompiler();
        using var options = ShadercTestHelper.CreateOptions();

        shaderc_compile_options_set_include_callbacks(
            options,
            new shaderc_include_resolve_fn(&ResolveIncludeCallback),
            new shaderc_include_result_release_fn(&ReleaseIncludeCallback),
            context.UserDataPtr);

        using var cloned = ShadercTestHelper.CloneOptions(options);
        using (var result = ShadercTestHelper.CheckResult(
            shaderc_compile_into_spv(
                compiler, source, shaderc_glsl_fragment_shader, "cloned_inc.frag", "main", cloned),
            "cloned options with include callbacks"))
        {
            ShadercTestHelper.AssertValidSpirv(result, "cloned options with include callbacks");
        }

        Assert.IsNull(context.CallbackException);
        Assert.AreEqual(1, context.ResolvedCount);
        Assert.AreEqual(1, context.ReleasedCount);
        Assert.AreEqual(0, context.ActiveAllocations);
    }
}

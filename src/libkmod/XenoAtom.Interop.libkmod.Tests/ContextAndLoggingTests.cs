// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libkmod;

[TestClass]
public unsafe class ContextAndLoggingTests
{
    private static SyntheticKmodFixture? _fixture;
    private static string? _fixtureSkipReason;

    [ClassInitialize]
    public static void ClassInit(TestContext _)
    {
        SyntheticKmodFixture.TryCreate(out _fixture, out _fixtureSkipReason);
    }

    [ClassCleanup]
    public static void ClassCleanup()
    {
        _fixture?.Dispose();
        _fixture = null;
        _fixtureSkipReason = null;
    }

    [TestMethod]
    public void ContextLifecycleRefcountingAndDirname()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext();
        try
        {
            var dirname = kmod_get_dirname(ctx);
            Assert.AreEqual(Path.GetFullPath(fixture.ModulesDir), dirname);

            var rawDirname = kmod_get_dirname_(ctx);
            Assert.IsTrue(rawDirname != null);
            Assert.AreEqual(dirname, Marshal.PtrToStringUTF8((nint)rawDirname));

            // Increment refcount to 2
            var ctxRef = kmod_ref(ctx);
            Assert.AreEqual(ctx, ctxRef);

            // First unref drops refcount from 2 to 1 and returns the context
            var afterFirstUnref = kmod_unref(ctxRef);
            Assert.AreEqual(ctx, afterFirstUnref);
        }
        finally
        {
            // Final unref drops refcount from 1 to 0 and returns NULL
            var afterFinalUnref = kmod_unref(ctx);
            Assert.AreEqual(nint.Zero, afterFinalUnref.Handle);
        }
    }

    [TestMethod]
    public void ContextCreationWithRawBytePointerOverload()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var dirBytes = Encoding.UTF8.GetBytes(fixture.ModulesDir + "\0");
        using var configPaths = new NativeUtf8StringArray(fixture.ConfigDir);

        kmod_ctx ctx = default;
        fixed (byte* dirPtr = dirBytes)
        {
            ctx = kmod_new(dirPtr, configPaths.Pointer);
        }

        Assert.AreNotEqual(nint.Zero, ctx.Handle);
        try
        {
            Assert.AreEqual(Path.GetFullPath(fixture.ModulesDir), kmod_get_dirname(ctx));
        }
        finally
        {
            Assert.AreEqual(nint.Zero, kmod_unref(ctx).Handle);
        }
    }

    [TestMethod]
    public void LogPriorityAndUserdataRoundTrip()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext();
        try
        {
            // Syslog priorities: LOG_ERR = 3, LOG_WARNING = 4, LOG_INFO = 6, LOG_DEBUG = 7
            int initialPriority = kmod_get_log_priority(ctx);
            Assert.IsTrue(initialPriority >= 0 && initialPriority <= 7, $"Unexpected initial log priority: {initialPriority}");

            foreach (int priority in new[] { 3, 4, 6, 7, initialPriority })
            {
                kmod_set_log_priority(ctx, priority);
                Assert.AreEqual(priority, kmod_get_log_priority(ctx));
            }

            // Userdata defaults to NULL
            Assert.IsTrue(kmod_get_userdata(ctx) == null);

            nint sentinel = new nint(0x12345678);
            kmod_set_userdata(ctx, (void*)sentinel);
            Assert.AreEqual(sentinel, (nint)kmod_get_userdata(ctx));

            kmod_set_userdata(ctx, null);
            Assert.IsTrue(kmod_get_userdata(ctx) == null);
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    private sealed class LogCaptureState
    {
        public int CallCount;
        public int LastPriority = -1;
        public int LastLine = -1;
        public string? LastFile;
        public string? LastFunction;
        public string? LastFormat;
        public nint ObservedDataPtr;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void NativeLogCallback(
        void* logData,
        int priority,
        byte* file,
        int line,
        byte* fn,
        byte* format,
        void* args)
    {
        if (logData == null)
        {
            return;
        }

        var handle = GCHandle.FromIntPtr((nint)logData);
        if (handle.Target is LogCaptureState state)
        {
            state.CallCount++;
            state.ObservedDataPtr = (nint)logData;
            state.LastPriority = priority;
            state.LastLine = line;
            state.LastFile = file != null ? Marshal.PtrToStringUTF8((nint)file) : null;
            state.LastFunction = fn != null ? Marshal.PtrToStringUTF8((nint)fn) : null;
            state.LastFormat = format != null ? Marshal.PtrToStringUTF8((nint)format) : null;
        }
    }

    [TestMethod]
    public void CustomLogCallbackReceivesMessagesAndResetsCleanly()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext();
        var state = new LogCaptureState();
        var gcHandle = GCHandle.Alloc(state);
        try
        {
            var dataPtr = GCHandle.ToIntPtr(gcHandle);
            delegate* unmanaged[Cdecl]<void*, int, byte*, int, byte*, byte*, void*, void> fnPtr = &NativeLogCallback;

            // Set LOG_DEBUG (7) and install custom log callback
            kmod_set_log_priority(ctx, 7);
            kmod_set_log_fn(ctx, (nint)fnPtr, (void*)dataPtr);

            // Capture count after registration because kmod_set_log_fn itself may log an info message
            int countAfterRegister = state.CallCount;

            // Trigger log messages from real operations: loading resources, reloading already-loaded resources (INFO),
            // and attempting to open a missing module file (ERR, emitted even if debug logging is compiled out).
            Assert.AreEqual(0, kmod_load_resources(ctx));
            Assert.AreEqual(0, kmod_load_resources(ctx));

            var missingKo = Path.Combine(fixture.MiscDir, "definitely_missing_for_log_test.ko");
            Assert.IsLessThan(0, kmod_module_new_from_path(ctx, missingKo, out _));

            Assert.IsGreaterThan(
                countAfterRegister,
                state.CallCount,
                "Expected custom log callback to receive log messages from subsequent libkmod operations.");
            Assert.AreEqual(dataPtr, state.ObservedDataPtr);
            Assert.IsTrue(state.LastPriority >= 0 && state.LastPriority <= 7, $"Unexpected priority: {state.LastPriority}");
            Assert.IsFalse(string.IsNullOrEmpty(state.LastFile));
            Assert.IsGreaterThan(0, state.LastLine);
            Assert.IsFalse(string.IsNullOrEmpty(state.LastFunction));
            Assert.IsFalse(string.IsNullOrEmpty(state.LastFormat));

            // Reset log callback to NULL (disables logging) and verify repeating the same operations neither invokes it nor crashes
            int countBeforeReset = state.CallCount;
            kmod_set_log_fn(ctx, default, null);

            kmod_unload_resources(ctx);
            Assert.AreEqual(0, kmod_load_resources(ctx));
            Assert.IsLessThan(0, kmod_module_new_from_path(ctx, missingKo, out _));
            Assert.AreEqual(countBeforeReset, state.CallCount, "Log callback should not be invoked after resetting to NULL.");
        }
        finally
        {
            // Ensure callback is detached before freeing GCHandle and context
            kmod_set_log_fn(ctx, default, null);
            kmod_unref(ctx);
            gcHandle.Free();
        }
    }
}

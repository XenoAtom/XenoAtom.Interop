// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libdrm;

/// <summary>
/// Tests DRM syncobj APIs (create, signal, wait, reset, handle/fd export & import, destroy)
/// when supported by the kernel driver, and verifies clean error behavior when unsupported.
/// </summary>
[TestClass]
public unsafe class SyncobjTests
{
    [TestMethod]
    public void Syncobj_InvalidFd_ReturnsError()
    {
        DrmTestHelper.RequireLibdrm();

        uint handle = 0;
        Assert.IsTrue(drmSyncobjCreate(-1, 0, &handle) < 0, "drmSyncobjCreate(-1) should fail.");
        Assert.IsTrue(drmSyncobjDestroy(-1, 1) < 0, "drmSyncobjDestroy(-1) should fail.");
    }

    [TestMethod]
    public void Syncobj_Lifecycle_SignalWaitResetAndFdRoundTrip()
    {
        using var deviceHandle = DrmTestHelper.OpenDriDevice(out _);
        int fd = DrmTestHelper.GetFd(deviceHandle);
        DrmTestHelper.RequireDrmIoctlSupport(fd);

        ulong syncobjCap = 0;
        int capRc = drmGetCap(fd, DRM_CAP_SYNCOBJ, &syncobjCap);

        if (capRc != 0 || syncobjCap == 0)
        {
            // Drivers like vgem do not enable DRIVER_SYNCOBJ; verify clean negative error without crashing.
            uint unsupportedHandle = 0;
            int unsupportedRc = drmSyncobjCreate(fd, 0, &unsupportedHandle);
            Assert.IsTrue(unsupportedRc < 0, $"Expected drmSyncobjCreate to fail when DRM_CAP_SYNCOBJ == 0, got {unsupportedRc}.");
            return;
        }

        // 1. Create unsignaled syncobj (no fence submitted yet)
        uint syncHandle = 0;
        Assert.AreEqual(0, drmSyncobjCreate(fd, 0, &syncHandle), "drmSyncobjCreate(unsignaled) failed.");
        Assert.IsTrue(syncHandle != 0);

        try
        {
            // 2a. Without WAIT_FOR_SUBMIT, an unsubmitted syncobj fails with -EINVAL.
            int waitNoSubmitRc = drmSyncobjWait(fd, &syncHandle, 1, 0, flags: 0, first_signaled: null);
            Assert.AreEqual(-DrmTestHelper.EINVAL, waitNoSubmitRc, $"Expected -EINVAL for unsubmitted syncobj without WAIT_FOR_SUBMIT, got {waitNoSubmitRc}.");

            // 2b. With WAIT_FOR_SUBMIT and 0 timeout, waiting times out with -ETIME.
            int waitTimeoutRc = drmSyncobjWait(fd, &syncHandle, 1, 0, DrmTestHelper.DRM_SYNCOBJ_WAIT_FLAGS_WAIT_FOR_SUBMIT, first_signaled: null);
            Assert.AreEqual(-DrmTestHelper.ETIME, waitTimeoutRc, $"Expected -ETIME for unsubmitted syncobj with WAIT_FOR_SUBMIT, got {waitTimeoutRc}.");

            // 3. Signal the syncobj and verify both WAIT_ANY (checks first_signaled) and WAIT_ALL (null first_signaled).
            Assert.AreEqual(0, drmSyncobjSignal(fd, &syncHandle, 1), "drmSyncobjSignal failed.");

            uint firstSignaled = uint.MaxValue;
            Assert.AreEqual(0, drmSyncobjWait(fd, &syncHandle, 1, 0, flags: 0, &firstSignaled), "drmSyncobjWait(any) after signal failed.");
            Assert.AreEqual(0u, firstSignaled);

            Assert.AreEqual(0, drmSyncobjWait(fd, &syncHandle, 1, 0, DrmTestHelper.DRM_SYNCOBJ_WAIT_FLAGS_WAIT_ALL, first_signaled: null), "drmSyncobjWait(all) after signal failed.");

            // 4. Reset the syncobj and verify unsubmitted/timeout behavior returns.
            Assert.AreEqual(0, drmSyncobjReset(fd, &syncHandle, 1), "drmSyncobjReset failed.");
            Assert.AreEqual(-DrmTestHelper.EINVAL, drmSyncobjWait(fd, &syncHandle, 1, 0, flags: 0, first_signaled: null));
            Assert.AreEqual(-DrmTestHelper.ETIME, drmSyncobjWait(fd, &syncHandle, 1, 0, DrmTestHelper.DRM_SYNCOBJ_WAIT_FLAGS_WAIT_FOR_SUBMIT, first_signaled: null));

            // 5. Export syncobj to fd, re-import as a distinct handle, and verify shared signal state.
            int syncFd = -1;
            Assert.AreEqual(0, drmSyncobjHandleToFD(fd, syncHandle, &syncFd), "drmSyncobjHandleToFD failed.");
            Assert.IsTrue(syncFd >= 0, $"Expected valid syncobj fd, got {syncFd}.");

            try
            {
                uint importedHandle = 0;
                Assert.AreEqual(0, drmSyncobjFDToHandle(fd, syncFd, &importedHandle), "drmSyncobjFDToHandle failed.");
                Assert.IsTrue(importedHandle != 0);
                Assert.AreNotEqual(syncHandle, importedHandle, "drmSyncobjFDToHandle creates a distinct handle referencing the same syncobj.");

                try
                {
                    Assert.AreEqual(0, drmSyncobjSignal(fd, &syncHandle, 1), "Signal through original handle failed.");
                    uint importedFirst = uint.MaxValue;
                    Assert.AreEqual(0, drmSyncobjWait(fd, &importedHandle, 1, 0, flags: 0, &importedFirst), "Wait through imported handle should observe signal.");
                    Assert.AreEqual(0u, importedFirst);
                }
                finally
                {
                    Assert.AreEqual(0, drmSyncobjDestroy(fd, importedHandle), "drmSyncobjDestroy(importedHandle) failed.");
                }
            }
            finally
            {
                Assert.AreEqual(0, DrmTestHelper.CloseFd(syncFd));
            }
        }
        finally
        {
            Assert.AreEqual(0, drmSyncobjDestroy(fd, syncHandle), "drmSyncobjDestroy failed.");
        }

        // 6. Create pre-signaled syncobj and confirm immediate wait success.
        uint preSignaledHandle = 0;
        Assert.AreEqual(0, drmSyncobjCreate(fd, DrmTestHelper.DRM_SYNCOBJ_CREATE_SIGNALED, &preSignaledHandle), "drmSyncobjCreate(SIGNALED) failed.");
        try
        {
            uint first = uint.MaxValue;
            Assert.AreEqual(0, drmSyncobjWait(fd, &preSignaledHandle, 1, 0, flags: 0, &first));
            Assert.AreEqual(0u, first);
            Assert.AreEqual(0, drmSyncobjWait(fd, &preSignaledHandle, 1, 0, DrmTestHelper.DRM_SYNCOBJ_WAIT_FLAGS_WAIT_ALL, first_signaled: null));
        }
        finally
        {
            Assert.AreEqual(0, drmSyncobjDestroy(fd, preSignaledHandle));
        }
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libgbm;

[TestClass]
public unsafe class UserDataCallbackTests
{
    private struct CallbackRecord
    {
        public int CallCount;
        public nint ObservedBoHandle;
        public nint ObservedDataPtr;
        public int Magic;
        public int SequenceNumber;
    }

    private static int _globalDestroySequence;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnBoDestroyed(gbm_bo bo, void* data)
    {
        if (data == null)
        {
            return;
        }

        var record = (CallbackRecord*)data;
        record->CallCount++;
        record->ObservedBoHandle = bo.Handle;
        record->ObservedDataPtr = (nint)data;
        record->SequenceNumber = Interlocked.Increment(ref _globalDestroySequence);
    }

    [TestMethod]
    public void SetGetUserDataAndInvokeUnmanagedDestroyCallback()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        var bo = GbmTestHelper.CreateBoCapturingErrno(dev, 64, 64, GBM_FORMAT_ARGB8888, (uint)GBM_BO_USE_LINEAR, out int err);
        GbmTestHelper.AssertBoCreated(bo, err, "gbm_bo_create(64x64, ARGB8888, LINEAR)");

        CallbackRecord* record = null;
        try
        {
            // Initially user data must be null
            Assert.IsTrue(gbm_bo_get_user_data(bo) == null);

            record = (CallbackRecord*)NativeMemory.AllocZeroed((nuint)sizeof(CallbackRecord));
            record->Magic = 0x51A2B3C4;
            gbm_bo_set_user_data(bo, record, &OnBoDestroyed);

            void* fetched = gbm_bo_get_user_data(bo);
            Assert.IsTrue(fetched == record, "gbm_bo_get_user_data did not return the exact pointer passed to gbm_bo_set_user_data.");
            Assert.AreEqual(0, record->CallCount, "Destroy callback must not fire before gbm_bo_destroy.");

            gbm_bo_destroy(bo);
            bo = default;

            Assert.AreEqual(1, record->CallCount, "Destroy callback must fire exactly once on gbm_bo_destroy.");
            Assert.AreEqual((nint)record, record->ObservedDataPtr, "Callback received unexpected user data pointer.");
            Assert.AreNotEqual(nint.Zero, record->ObservedBoHandle, "Callback received null bo handle.");
            Assert.AreEqual(0x51A2B3C4, record->Magic);
        }
        finally
        {
            if (bo.Handle != 0)
            {
                gbm_bo_destroy(bo);
            }
            if (record != null)
            {
                NativeMemory.Free(record);
            }
        }
    }

    [TestMethod]
    public void CallbackReceivesExactBoHandleAndSupportsReplacementAndClearing()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        // 1. Verify exact bo handle passed to callback and replacing user data before destroy
        var bo1 = GbmTestHelper.CreateBoCapturingErrno(dev, 32, 32, GBM_FORMAT_XRGB8888, (uint)GBM_BO_USE_LINEAR, out int err1);
        GbmTestHelper.AssertBoCreated(bo1, err1, "gbm_bo_create(32x32, XRGB8888, LINEAR)");

        CallbackRecord* recA = null;
        CallbackRecord* recB = null;
        try
        {
            nint bo1ExpectedHandle = bo1.Handle;
            recA = (CallbackRecord*)NativeMemory.AllocZeroed((nuint)sizeof(CallbackRecord));
            recB = (CallbackRecord*)NativeMemory.AllocZeroed((nuint)sizeof(CallbackRecord));

            gbm_bo_set_user_data(bo1, recA, &OnBoDestroyed);
            Assert.IsTrue(gbm_bo_get_user_data(bo1) == recA);

            // Replace user data with recB before destroying
            gbm_bo_set_user_data(bo1, recB, &OnBoDestroyed);
            Assert.IsTrue(gbm_bo_get_user_data(bo1) == recB);

            gbm_bo_destroy(bo1);
            bo1 = default;

            Assert.AreEqual(0, recA->CallCount, "Replaced user data callback should not be invoked.");
            Assert.AreEqual(1, recB->CallCount, "Active user data callback should be invoked once.");
            Assert.AreEqual(bo1ExpectedHandle, recB->ObservedBoHandle, "Callback must receive the exact destroyed gbm_bo handle.");
            Assert.AreEqual((nint)recB, recB->ObservedDataPtr);
        }
        finally
        {
            // Always destroy BO before freeing any CallbackRecord it may still reference
            if (bo1.Handle != 0)
            {
                gbm_bo_destroy(bo1);
            }
            if (recB != null)
            {
                NativeMemory.Free(recB);
            }
            if (recA != null)
            {
                NativeMemory.Free(recA);
            }
        }

        // 2. Verify clearing user data & callback to null prevents callback invocation
        var bo2 = GbmTestHelper.CreateBoCapturingErrno(dev, 32, 32, GBM_FORMAT_XRGB8888, (uint)GBM_BO_USE_LINEAR, out int err2);
        GbmTestHelper.AssertBoCreated(bo2, err2, "gbm_bo_create(32x32, XRGB8888, LINEAR)");

        CallbackRecord* recCleared = null;
        try
        {
            recCleared = (CallbackRecord*)NativeMemory.AllocZeroed((nuint)sizeof(CallbackRecord));
            gbm_bo_set_user_data(bo2, recCleared, &OnBoDestroyed);
            Assert.IsTrue(gbm_bo_get_user_data(bo2) == recCleared);

            gbm_bo_set_user_data(bo2, null, null);
            Assert.IsTrue(gbm_bo_get_user_data(bo2) == null);

            gbm_bo_destroy(bo2);
            bo2 = default;

            Assert.AreEqual(0, recCleared->CallCount, "Cleared destroy callback must not fire.");
        }
        finally
        {
            if (bo2.Handle != 0)
            {
                gbm_bo_destroy(bo2);
            }
            if (recCleared != null)
            {
                NativeMemory.Free(recCleared);
            }
        }
    }

    [TestMethod]
    public void MultipleBosInvokeDistinctDestroyCallbacksInOrder()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        const int count = 4;
        var bos = new gbm_bo[count];
        var expectedHandles = new nint[count];
        CallbackRecord* records = null;

        try
        {
            records = (CallbackRecord*)NativeMemory.AllocZeroed((nuint)(sizeof(CallbackRecord) * count));
            for (int i = 0; i < count; i++)
            {
                bos[i] = GbmTestHelper.CreateBoCapturingErrno(dev, 32, 32, GBM_FORMAT_ARGB8888, (uint)GBM_BO_USE_LINEAR, out int err);
                GbmTestHelper.AssertBoCreated(bos[i], err, $"gbm_bo_create[{i}](32x32, ARGB8888, LINEAR)");
                expectedHandles[i] = bos[i].Handle;
                records[i].Magic = 1000 + i;
                gbm_bo_set_user_data(bos[i], &records[i], &OnBoDestroyed);
            }

            // Destroy in reverse order and verify sequence
            int prevSeq = 0;
            for (int i = count - 1; i >= 0; i--)
            {
                gbm_bo_destroy(bos[i]);
                bos[i] = default;

                Assert.AreEqual(1, records[i].CallCount);
                Assert.AreEqual(expectedHandles[i], records[i].ObservedBoHandle);
                Assert.AreEqual((nint)(&records[i]), records[i].ObservedDataPtr);
                Assert.IsTrue(records[i].SequenceNumber > prevSeq, "Callbacks should fire in destruction order.");
                prevSeq = records[i].SequenceNumber;
            }
        }
        finally
        {
            for (int i = 0; i < count; i++)
            {
                if (bos[i].Handle != 0)
                {
                    gbm_bo_destroy(bos[i]);
                }
            }
            if (records != null)
            {
                NativeMemory.Free(records);
            }
        }
    }
}

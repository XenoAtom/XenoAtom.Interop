// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.vulkan;

[TestClass]
public unsafe class VulkanDeviceAndSyncTests
{
    [TestMethod]
    public void LogicalDevice_Queue_And_DeviceProcAddr_Works()
    {
        using var ctx = VulkanDeviceContext.Create();

        // Direct wait idle on queue and device
        vkQueueWaitIdle(ctx.Queue).VkCheck("vkQueueWaitIdle");
        vkDeviceWaitIdle(ctx.Device).VkCheck("vkDeviceWaitIdle");

        // Load device-level function pointers via generic and string overloads
        var pfnDeviceWaitIdle = vkGetDeviceProcAddr<PFN_vkDeviceWaitIdle>(ctx.Device);
        var pfnCreateFence = vkGetDeviceProcAddr<PFN_vkCreateFence>(ctx.Device);
        var pfnGetFenceStatus = vkGetDeviceProcAddr<PFN_vkGetFenceStatus>(ctx.Device);
        var pfnDestroyFence = vkGetDeviceProcAddr<PFN_vkDestroyFence>(ctx.Device);

        Assert.IsFalse(pfnDeviceWaitIdle.IsNull);
        Assert.IsFalse(pfnCreateFence.IsNull);
        Assert.IsFalse(pfnGetFenceStatus.IsNull);
        Assert.IsFalse(pfnDestroyFence.IsNull);
        Assert.AreEqual("vkDeviceWaitIdle", PFN_vkDeviceWaitIdle.Name.ToString());

        var rawWaitIdle = vkGetDeviceProcAddr(ctx.Device, "vkDeviceWaitIdle");
        Assert.AreEqual(pfnDeviceWaitIdle.Pointer, (nint)rawWaitIdle.Value);

        // Exercise loaded device function pointers
        var fenceCreateInfo = new VkFenceCreateInfo
        {
            flags = VK_FENCE_CREATE_SIGNALED_BIT,
        };
        VkFence createdFence = default;
        pfnCreateFence.Invoke(ctx.Device, &fenceCreateInfo, null, &createdFence).VkCheck("pfnCreateFence");
        var fence = createdFence;
        try
        {
            Assert.AreNotEqual(default(VkFence), fence);
            Assert.AreEqual(VK_SUCCESS, pfnGetFenceStatus.Invoke(ctx.Device, fence));
            pfnDeviceWaitIdle.Invoke(ctx.Device).VkCheck("pfnDeviceWaitIdle");
        }
        finally
        {
            pfnDestroyFence.Invoke(ctx.Device, fence, null);
        }

        // Unknown device function returns null
        var missing = vkGetDeviceProcAddr(ctx.Device, "vkNonExistentDeviceFuncXenoAtom");
        Assert.AreEqual(nint.Zero, (nint)missing.Value);
    }

    [TestMethod]
    public void Fence_Lifecycle_Reset_Wait_And_QueueSignal_Works()
    {
        using var ctx = VulkanDeviceContext.Create();

        // 1. Unsignaled fence
        var unsignaledInfo = new VkFenceCreateInfo();
        vkCreateFence(ctx.Device, unsignaledInfo, null, out var unsignaledFence).VkCheck();
        try
        {
            Assert.AreEqual(VK_NOT_READY, vkGetFenceStatus(ctx.Device, unsignaledFence));

            ReadOnlySpan<VkFence> singleFence = [unsignaledFence];
            Assert.AreEqual(VK_TIMEOUT, vkWaitForFences(ctx.Device, singleFence, true, 0));

            // Signal fence via empty queue submission
            vkQueueSubmit(ctx.Queue, ReadOnlySpan<VkSubmitInfo>.Empty, unsignaledFence).VkCheck("vkQueueSubmit(empty)");
            Assert.AreEqual(VK_SUCCESS, vkWaitForFences(ctx.Device, singleFence, true, VulkanTestHelper.DefaultWaitTimeoutNs));
            Assert.AreEqual(VK_SUCCESS, vkGetFenceStatus(ctx.Device, unsignaledFence));

            // Reset fence and verify it returns to VK_NOT_READY
            vkResetFences(ctx.Device, singleFence).VkCheck("vkResetFences");
            Assert.AreEqual(VK_NOT_READY, vkGetFenceStatus(ctx.Device, unsignaledFence));
        }
        finally
        {
            vkDeviceWaitIdle(ctx.Device);
            vkDestroyFence(ctx.Device, unsignaledFence, null);
        }

        // 2. Initially signaled fence
        var signaledInfo = new VkFenceCreateInfo
        {
            flags = VK_FENCE_CREATE_SIGNALED_BIT,
        };
        vkCreateFence(ctx.Device, signaledInfo, null, out var signaledFence).VkCheck();
        try
        {
            Assert.AreEqual(VK_SUCCESS, vkGetFenceStatus(ctx.Device, signaledFence));
            Assert.AreEqual(VK_SUCCESS, vkWaitForFences(ctx.Device, 1, &signaledFence, true, 0));
            vkResetFences(ctx.Device, 1, &signaledFence).VkCheck();
            Assert.AreEqual(VK_NOT_READY, vkGetFenceStatus(ctx.Device, signaledFence));
        }
        finally
        {
            vkDestroyFence(ctx.Device, signaledFence, null);
        }
    }

    [TestMethod]
    public void BinarySemaphore_SynchronizesTwoQueueSubmits()
    {
        using var ctx = VulkanDeviceContext.Create();

        var semInfo = new VkSemaphoreCreateInfo();
        vkCreateSemaphore(ctx.Device, semInfo, null, out var semaphore).VkCheck();
        VkFence fence = default;

        try
        {
            var fenceInfo = new VkFenceCreateInfo();
            vkCreateFence(ctx.Device, fenceInfo, null, out var createdFence).VkCheck();
            fence = createdFence;

            // Submit 1: signals the binary semaphore
            var signalSubmit = new VkSubmitInfo
            {
                signalSemaphoreCount = 1,
                pSignalSemaphores = &semaphore,
            };
            vkQueueSubmit(ctx.Queue, 1, &signalSubmit, default).VkCheck("vkQueueSubmit(signal)");

            // Submit 2: waits on the binary semaphore and signals the fence
            var waitStage = VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT;
            var waitSubmit = new VkSubmitInfo
            {
                waitSemaphoreCount = 1,
                pWaitSemaphores = &semaphore,
                pWaitDstStageMask = &waitStage,
            };
            vkQueueSubmit(ctx.Queue, 1, &waitSubmit, fence).VkCheck("vkQueueSubmit(wait)");

            var waitResult = vkWaitForFences(ctx.Device, 1, &fence, true, VulkanTestHelper.DefaultWaitTimeoutNs);
            Assert.AreEqual(VK_SUCCESS, waitResult, $"vkWaitForFences returned {waitResult}");
            Assert.AreEqual(VK_SUCCESS, vkGetFenceStatus(ctx.Device, fence));
        }
        finally
        {
            vkDeviceWaitIdle(ctx.Device);
            if (fence != default)
            {
                vkDestroyFence(ctx.Device, fence, null);
            }

            vkDestroySemaphore(ctx.Device, semaphore, null);
        }
    }

    [TestMethod]
    public void TimelineSemaphore_HostAndQueueSignalWait_Works()
    {
        using var ctx = VulkanDeviceContext.Create(enableTimelineSemaphoreIfSupported: true);

        if (!ctx.TimelineSemaphoreEnabled)
        {
            if (TestPlatform.IsAlpineTestEnvironment)
            {
                Assert.Fail("Expected Vulkan 1.2 timeline semaphores to be supported on Alpine Lavapipe 1.4.");
            }

            Assert.Inconclusive($"Physical device ({ctx.EffectiveApiVersion}) does not support Vulkan 1.2 timeline semaphores.");
        }

        var typeCreateInfo = new VkSemaphoreTypeCreateInfo
        {
            semaphoreType = VK_SEMAPHORE_TYPE_TIMELINE,
            initialValue = 10,
        };
        var semCreateInfo = new VkSemaphoreCreateInfo
        {
            pNext = &typeCreateInfo,
        };

        vkCreateSemaphore(ctx.Device, semCreateInfo, null, out var timelineSem).VkCheck("vkCreateSemaphore(timeline)");
        try
        {
            // Initial counter value must be 10
            vkGetSemaphoreCounterValue(ctx.Device, timelineSem, out var counter).VkCheck("vkGetSemaphoreCounterValue");
            Assert.AreEqual((nuint)10, counter);

            // Host signal from 10 -> 25
            var signalInfo = new VkSemaphoreSignalInfo
            {
                semaphore = timelineSem,
                value = 25,
            };
            vkSignalSemaphore(ctx.Device, signalInfo).VkCheck("vkSignalSemaphore");

            vkGetSemaphoreCounterValue(ctx.Device, timelineSem, out counter).VkCheck();
            Assert.AreEqual((nuint)25, counter);

            // Host wait for already-reached value 25 succeeds immediately
            nuint waitVal25 = 25;
            var waitInfo25 = new VkSemaphoreWaitInfo
            {
                semaphoreCount = 1,
                pSemaphores = &timelineSem,
                pValues = &waitVal25,
            };
            Assert.AreEqual(VK_SUCCESS, vkWaitSemaphores(ctx.Device, waitInfo25, 0));

            // Host wait for future value 30 times out immediately with timeout=0
            nuint waitVal30 = 30;
            var waitInfo30 = new VkSemaphoreWaitInfo
            {
                semaphoreCount = 1,
                pSemaphores = &timelineSem,
                pValues = &waitVal30,
            };
            Assert.AreEqual(VK_TIMEOUT, vkWaitSemaphores(ctx.Device, waitInfo30, 0));

            // Queue submit waiting on 25 and signaling 42
            nuint queueWaitVal = 25;
            nuint queueSignalVal = 42;
            var timelineSubmitInfo = new VkTimelineSemaphoreSubmitInfo
            {
                waitSemaphoreValueCount = 1,
                pWaitSemaphoreValues = &queueWaitVal,
                signalSemaphoreValueCount = 1,
                pSignalSemaphoreValues = &queueSignalVal,
            };

            var waitStage = VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT;
            var submitInfo = new VkSubmitInfo
            {
                pNext = &timelineSubmitInfo,
                waitSemaphoreCount = 1,
                pWaitSemaphores = &timelineSem,
                pWaitDstStageMask = &waitStage,
                signalSemaphoreCount = 1,
                pSignalSemaphores = &timelineSem,
            };

            vkQueueSubmit(ctx.Queue, 1, &submitInfo, default).VkCheck("vkQueueSubmit(timeline)");

            nuint waitVal42 = 42;
            var waitInfo42 = new VkSemaphoreWaitInfo
            {
                semaphoreCount = 1,
                pSemaphores = &timelineSem,
                pValues = &waitVal42,
            };
            Assert.AreEqual(VK_SUCCESS, vkWaitSemaphores(ctx.Device, waitInfo42, VulkanTestHelper.DefaultWaitTimeoutNs));

            vkGetSemaphoreCounterValue(ctx.Device, timelineSem, out counter).VkCheck();
            Assert.AreEqual((nuint)42, counter);
        }
        finally
        {
            vkDeviceWaitIdle(ctx.Device);
            vkDestroySemaphore(ctx.Device, timelineSem, null);
        }
    }

    [TestMethod]
    public void Event_HostAndGpuSignaling_Works()
    {
        using var ctx = VulkanDeviceContext.Create(VK_QUEUE_COMPUTE_BIT);

        var eventInfo = new VkEventCreateInfo();
        vkCreateEvent(ctx.Device, eventInfo, null, out var vkEvent).VkCheck("vkCreateEvent");
        VkCommandBuffer cmd = default;

        try
        {
            cmd = ctx.AllocateCommandBuffer();

            // Initial state is reset
            Assert.AreEqual(VK_EVENT_RESET, vkGetEventStatus(ctx.Device, vkEvent));

            // Host set & reset
            vkSetEvent(ctx.Device, vkEvent).VkCheck("vkSetEvent");
            Assert.AreEqual(VK_EVENT_SET, vkGetEventStatus(ctx.Device, vkEvent));

            vkResetEvent(ctx.Device, vkEvent).VkCheck("vkResetEvent");
            Assert.AreEqual(VK_EVENT_RESET, vkGetEventStatus(ctx.Device, vkEvent));

            // GPU-side vkCmdSetEvent
            var beginInfo = new VkCommandBufferBeginInfo
            {
                flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT,
            };
            vkBeginCommandBuffer(cmd, beginInfo).VkCheck("vkBeginCommandBuffer");
            vkCmdSetEvent(cmd, vkEvent, VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT);
            vkEndCommandBuffer(cmd).VkCheck("vkEndCommandBuffer");

            ctx.SubmitAndWait(cmd);
            Assert.AreEqual(VK_EVENT_SET, vkGetEventStatus(ctx.Device, vkEvent));

            // GPU-side vkCmdResetEvent
            vkResetCommandBuffer(cmd, default).VkCheck("vkResetCommandBuffer");
            vkBeginCommandBuffer(cmd, beginInfo).VkCheck();
            vkCmdResetEvent(cmd, vkEvent, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT);
            vkEndCommandBuffer(cmd).VkCheck();

            ctx.SubmitAndWait(cmd);
            Assert.AreEqual(VK_EVENT_RESET, vkGetEventStatus(ctx.Device, vkEvent));
        }
        finally
        {
            vkDeviceWaitIdle(ctx.Device);
            if (cmd != default)
            {
                vkFreeCommandBuffers(ctx.Device, ctx.CommandPool, 1, &cmd);
            }

            vkDestroyEvent(ctx.Device, vkEvent, null);
        }
    }
}

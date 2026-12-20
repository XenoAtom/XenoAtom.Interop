// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.vulkan;

[TestClass]
public unsafe class VulkanPhysicalDeviceTests
{
    [TestMethod]
    public void EnumeratePhysicalDevices_And_Properties2_PNextChain_Works()
    {
        var instance = VulkanTestHelper.CreateInstance(out var requestedApiVersion);
        try
        {
            var devices = VulkanTestHelper.EnumeratePhysicalDevicesOrSkip(instance);
            Assert.IsTrue(devices.Length >= 1);

            bool foundAlpineLavapipe = false;

            foreach (var physDev in devices)
            {
                Assert.AreNotEqual(default(VkPhysicalDevice), physDev);

                vkGetPhysicalDeviceProperties(physDev, out var props1);
                var deviceName = VulkanTestHelper.ReadNullTerminatedUtf8(props1.deviceName, 256);
                Assert.IsFalse(string.IsNullOrWhiteSpace(deviceName), "Physical device name should not be empty.");

                var apiVersion = new VkVersion(props1.apiVersion);
                var effectiveApiVersion = VulkanTestHelper.MinApiVersion(requestedApiVersion, props1.apiVersion);
                Assert.IsTrue(apiVersion.Major >= 1);
                Assert.IsTrue(props1.limits.maxImageDimension2D >= 4096,
                    $"Vulkan 1.0 requires maxImageDimension2D >= 4096, got {props1.limits.maxImageDimension2D}");
                Assert.IsTrue(props1.limits.maxComputeWorkGroupInvocations >= 128,
                    $"Vulkan 1.0 requires maxComputeWorkGroupInvocations >= 128, got {props1.limits.maxComputeWorkGroupInvocations}");

                var isLavapipe = VulkanTestHelper.IsLavapipeDevice(physDev, requestedApiVersion, props1);

                // Test vkGetPhysicalDeviceProperties2 with pNext chaining on effective Vulkan >= 1.1
                if (effectiveApiVersion >= VK_API_VERSION_1_1)
                {
                    var idProps = new VkPhysicalDeviceIDProperties();
                    var driverProps = new VkPhysicalDeviceDriverProperties();

                    if (effectiveApiVersion >= VK_API_VERSION_1_2)
                    {
                        idProps.pNext = &driverProps;
                    }

                    var props2 = new VkPhysicalDeviceProperties2
                    {
                        pNext = &idProps,
                    };

                    vkGetPhysicalDeviceProperties2(physDev, ref props2);

                    // Verify VkPhysicalDeviceProperties2 matches VkPhysicalDeviceProperties
                    Assert.AreEqual(props1.apiVersion, props2.properties.apiVersion);
                    Assert.AreEqual(props1.driverVersion, props2.properties.driverVersion);
                    Assert.AreEqual(props1.vendorID, props2.properties.vendorID);
                    Assert.AreEqual(props1.deviceID, props2.properties.deviceID);
                    Assert.AreEqual(props1.deviceType, props2.properties.deviceType);
                    Assert.AreEqual(deviceName, VulkanTestHelper.ReadNullTerminatedUtf8(props2.properties.deviceName, 256));
                    Assert.AreEqual(props1.limits.maxImageDimension2D, props2.properties.limits.maxImageDimension2D);

                    // At least one byte of deviceUUID or driverUUID should be non-zero
                    bool anyUuidByteNonZero = false;
                    for (int i = 0; i < 16; i++)
                    {
                        if (idProps.deviceUUID[i] != 0 || idProps.driverUUID[i] != 0)
                        {
                            anyUuidByteNonZero = true;
                            break;
                        }
                    }

                    Assert.IsTrue(anyUuidByteNonZero, "Expected non-zero deviceUUID or driverUUID from VkPhysicalDeviceIDProperties.");

                    if (effectiveApiVersion >= VK_API_VERSION_1_2)
                    {
                        var driverName = VulkanTestHelper.ReadNullTerminatedUtf8(driverProps.driverName, 256);
                        Assert.IsFalse(string.IsNullOrWhiteSpace(driverName), "Expected non-empty driverName from VkPhysicalDeviceDriverProperties.");
                        Assert.AreNotEqual((VkDriverId)0, driverProps.driverID, "Expected non-zero driverID.");
                    }
                }

                if (isLavapipe)
                {
                    foundAlpineLavapipe = true;
                    if (TestPlatform.IsAlpineTestEnvironment)
                    {
                        Assert.IsTrue(apiVersion.Major > 1 || apiVersion.Minor >= 4,
                            $"Expected Alpine Lavapipe to report Vulkan >= 1.4, got {apiVersion} on {deviceName}.");
                    }
                }
            }

            if (TestPlatform.IsAlpineTestEnvironment)
            {
                Assert.IsTrue(foundAlpineLavapipe, "Expected Mesa Lavapipe (VK_DRIVER_ID_MESA_LLVMPIPE) device in Alpine test environment.");
            }
        }
        finally
        {
            vkDestroyInstance(instance, null);
        }
    }

    [TestMethod]
    public void QueryPhysicalDeviceFeatures_And_Features2Chain_Works()
    {
        var instance = VulkanTestHelper.CreateInstance(out var requestedApiVersion);
        try
        {
            if (!VulkanTestHelper.TrySelectPhysicalDevice(
                instance,
                requestedApiVersion,
                VK_QUEUE_COMPUTE_BIT,
                out var physDev,
                out _,
                out var props,
                out _))
            {
                if (TestPlatform.IsAlpineTestEnvironment)
                {
                    Assert.Fail("Expected a compute-capable Lavapipe device in Alpine test environment.");
                }

                Assert.Inconclusive("No compute-capable Vulkan physical device found.");
            }

            var effectiveApiVersion = VulkanTestHelper.MinApiVersion(requestedApiVersion, props.apiVersion);
            vkGetPhysicalDeviceFeatures(physDev, out var features1);

            if (effectiveApiVersion >= VK_API_VERSION_1_1)
            {
                var timelineFeatures = new VkPhysicalDeviceTimelineSemaphoreFeatures();
                var features2 = new VkPhysicalDeviceFeatures2
                {
                    pNext = effectiveApiVersion >= VK_API_VERSION_1_2 ? &timelineFeatures : null,
                };

                vkGetPhysicalDeviceFeatures2(physDev, ref features2);

                Assert.AreEqual(features1.robustBufferAccess, features2.features.robustBufferAccess);
                Assert.AreEqual(features1.fullDrawIndexUint32, features2.features.fullDrawIndexUint32);
                Assert.AreEqual(features1.samplerAnisotropy, features2.features.samplerAnisotropy);
                Assert.AreEqual(features1.shaderInt64, features2.features.shaderInt64);

                if (TestPlatform.IsAlpineTestEnvironment && VulkanTestHelper.IsLavapipeDevice(physDev, requestedApiVersion, props))
                {
                    Assert.IsTrue((bool)timelineFeatures.timelineSemaphore,
                        "Expected timelineSemaphore feature to be supported on Alpine Lavapipe 1.4.");
                }
            }
        }
        finally
        {
            vkDestroyInstance(instance, null);
        }
    }

    [TestMethod]
    public void QueryMemoryProperties_QueueFamilies_And_DeviceExtensions_Works()
    {
        var instance = VulkanTestHelper.CreateInstance(out var requestedApiVersion);
        try
        {
            if (!VulkanTestHelper.TrySelectPhysicalDevice(
                instance,
                requestedApiVersion,
                VK_QUEUE_COMPUTE_BIT,
                out var physDev,
                out _,
                out _,
                out _))
            {
                var devices = VulkanTestHelper.EnumeratePhysicalDevicesOrSkip(instance);
                physDev = devices[0];
            }

            // Memory properties
            vkGetPhysicalDeviceMemoryProperties(physDev, out var memProps);
            Assert.IsTrue(memProps.memoryTypeCount > 0 && memProps.memoryTypeCount <= VK_MAX_MEMORY_TYPES,
                $"Unexpected memoryTypeCount: {memProps.memoryTypeCount}");
            Assert.IsTrue(memProps.memoryHeapCount > 0 && memProps.memoryHeapCount <= VK_MAX_MEMORY_HEAPS,
                $"Unexpected memoryHeapCount: {memProps.memoryHeapCount}");

            bool hasHostVisibleCoherent = false;
            for (int i = 0; i < (int)memProps.memoryTypeCount; i++)
            {
                var memType = memProps.memoryTypes[i];
                Assert.IsTrue(memType.heapIndex < memProps.memoryHeapCount,
                    $"Memory type {i} references out-of-range heapIndex {memType.heapIndex}");
                if ((memType.propertyFlags & (VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT)) ==
                    (VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT))
                {
                    hasHostVisibleCoherent = true;
                }
            }

            Assert.IsTrue(hasHostVisibleCoherent, "Vulkan requires at least one HOST_VISIBLE | HOST_COHERENT memory type.");

            for (int i = 0; i < (int)memProps.memoryHeapCount; i++)
            {
                Assert.IsTrue((nuint)memProps.memoryHeaps[i].size > 0, $"Memory heap {i} reported size 0.");
            }

            // Queue family properties
            vkGetPhysicalDeviceQueueFamilyProperties(physDev, out var qfCount);
            Assert.IsTrue(qfCount > 0, "Expected at least one queue family.");

            var qfProps = new VkQueueFamilyProperties[qfCount];
            vkGetPhysicalDeviceQueueFamilyProperties(physDev, qfProps);

            bool hasCompute = false;
            bool hasGraphics = false;
            for (int i = 0; i < qfProps.Length; i++)
            {
                Assert.IsTrue(qfProps[i].queueCount > 0);
                if ((qfProps[i].queueFlags & VK_QUEUE_COMPUTE_BIT) != 0)
                {
                    hasCompute = true;
                }

                if ((qfProps[i].queueFlags & VK_QUEUE_GRAPHICS_BIT) != 0)
                {
                    hasGraphics = true;
                }
            }

            Assert.IsTrue(hasCompute || hasGraphics, "Expected at least one compute or graphics queue family.");
            if (TestPlatform.IsAlpineTestEnvironment)
            {
                Assert.IsTrue(hasGraphics && hasCompute, "Expected Lavapipe to expose both graphics and compute queues.");
            }

            // Device extension properties (count-preserving retry loop)
            uint devExtCount = 0;
            VkExtensionProperties[] devExts;
            VkResult devExtResult;
            do
            {
                vkEnumerateDeviceExtensionProperties(physDev, null, &devExtCount, null).VkCheck();
                Assert.IsTrue(devExtCount > 0, "Expected at least one device extension.");
                devExts = new VkExtensionProperties[devExtCount];
                fixed (VkExtensionProperties* pDevExts = devExts)
                {
                    devExtResult = vkEnumerateDeviceExtensionProperties(physDev, null, &devExtCount, pDevExts);
                }
            }
            while (devExtResult == VK_INCOMPLETE);

            Assert.AreEqual(VK_SUCCESS, devExtResult);
            for (int i = 0; i < (int)devExtCount; i++)
            {
                fixed (byte* pName = devExts[i].extensionName)
                {
                    var extName = VulkanTestHelper.ReadNullTerminatedUtf8(pName, 256);
                    Assert.IsFalse(string.IsNullOrWhiteSpace(extName));
                    Assert.IsTrue(devExts[i].specVersion > 0);
                }
            }
        }
        finally
        {
            vkDestroyInstance(instance, null);
        }
    }

    [TestMethod]
    public void QueryFormatProperties_And_ImageFormatProperties_Works()
    {
        var instance = VulkanTestHelper.CreateInstance(out var requestedApiVersion);
        try
        {
            if (!VulkanTestHelper.TrySelectPhysicalDevice(
                instance,
                requestedApiVersion,
                VK_QUEUE_GRAPHICS_BIT,
                out var physDev,
                out _,
                out _,
                out _))
            {
                var devices = VulkanTestHelper.EnumeratePhysicalDevicesOrSkip(instance);
                physDev = devices[0];
            }

            // VK_FORMAT_R8G8B8A8_UNORM must support optimal sampled + color attachment + transfer on Vulkan 1.0+
            vkGetPhysicalDeviceFormatProperties(physDev, VK_FORMAT_R8G8B8A8_UNORM, out var rgba8Props);
            Assert.IsTrue((rgba8Props.optimalTilingFeatures & VK_FORMAT_FEATURE_SAMPLED_IMAGE_BIT) != 0,
                "VK_FORMAT_R8G8B8A8_UNORM should support SAMPLED_IMAGE in optimal tiling.");
            Assert.IsTrue((rgba8Props.optimalTilingFeatures & VK_FORMAT_FEATURE_COLOR_ATTACHMENT_BIT) != 0,
                "VK_FORMAT_R8G8B8A8_UNORM should support COLOR_ATTACHMENT in optimal tiling.");

            // VK_FORMAT_R32_SFLOAT and VK_FORMAT_R32G32B32A32_SFLOAT
            vkGetPhysicalDeviceFormatProperties(physDev, VK_FORMAT_R32_SFLOAT, out var r32fProps);
            Assert.IsTrue(
                r32fProps.optimalTilingFeatures != 0 || r32fProps.bufferFeatures != 0,
                "VK_FORMAT_R32_SFLOAT should support at least optimal tiling or buffer features.");

            vkGetPhysicalDeviceFormatProperties(physDev, VK_FORMAT_R32G32B32A32_SFLOAT, out var rgba32fProps);
            Assert.IsTrue(
                (rgba32fProps.optimalTilingFeatures & VK_FORMAT_FEATURE_SAMPLED_IMAGE_BIT) != 0 ||
                (rgba32fProps.bufferFeatures & VK_FORMAT_FEATURE_VERTEX_BUFFER_BIT) != 0,
                "VK_FORMAT_R32G32B32A32_SFLOAT should support sampled image or vertex buffer features.");

            // Image format properties for 2D RGBA8 optimal image
            var imgFmtResult = vkGetPhysicalDeviceImageFormatProperties(
                physDev,
                VK_FORMAT_R8G8B8A8_UNORM,
                VK_IMAGE_TYPE_2D,
                VK_IMAGE_TILING_OPTIMAL,
                VK_IMAGE_USAGE_SAMPLED_BIT | VK_IMAGE_USAGE_TRANSFER_SRC_BIT | VK_IMAGE_USAGE_TRANSFER_DST_BIT,
                default,
                out var imgFmtProps);

            Assert.AreEqual(VK_SUCCESS, imgFmtResult);
            Assert.IsTrue(imgFmtProps.maxExtent.width >= 256);
            Assert.IsTrue(imgFmtProps.maxExtent.height >= 256);
            Assert.IsTrue(imgFmtProps.maxExtent.depth >= 1);
            Assert.IsTrue(imgFmtProps.maxMipLevels >= 1);
            Assert.IsTrue(imgFmtProps.maxArrayLayers >= 1);
            Assert.IsTrue((imgFmtProps.sampleCounts & VK_SAMPLE_COUNT_1_BIT) != 0);
            Assert.IsTrue((nuint)imgFmtProps.maxResourceSize > 0);
        }
        finally
        {
            vkDestroyInstance(instance, null);
        }
    }
}

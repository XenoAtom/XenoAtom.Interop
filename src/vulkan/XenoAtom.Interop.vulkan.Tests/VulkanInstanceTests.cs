// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.vulkan;

[TestClass]
public unsafe class VulkanInstanceTests
{
    private struct DebugCallbackState
    {
        public int CallCount;
        public VkDebugUtilsMessageSeverityFlagsEXT LastSeverity;
        public VkDebugUtilsMessageTypeFlagsEXT LastMessageType;
        public int LastMessageIdNumber;
        public fixed byte LastMessageIdName[128];
        public fixed byte LastMessage[256];
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static VkBool32 DebugMessengerCallback(
        VkDebugUtilsMessageSeverityFlagsEXT messageSeverity,
        VkDebugUtilsMessageTypeFlagsEXT messageTypes,
        VkDebugUtilsMessengerCallbackDataEXT* pCallbackData,
        void* pUserData)
    {
        if (pUserData != null)
        {
            var state = (DebugCallbackState*)pUserData;
            state->CallCount++;
            state->LastSeverity = messageSeverity;
            state->LastMessageType = messageTypes;

            if (pCallbackData != null)
            {
                state->LastMessageIdNumber = pCallbackData->messageIdNumber;
                CopyNullTerminated(pCallbackData->pMessageIdName, state->LastMessageIdName, 128);
                CopyNullTerminated(pCallbackData->pMessage, state->LastMessage, 256);
            }
        }

        return VK_FALSE;
    }

    private static void CopyNullTerminated(byte* src, byte* dst, int dstCapacity)
    {
        if (dst == null || dstCapacity <= 0)
        {
            return;
        }

        if (src == null)
        {
            dst[0] = 0;
            return;
        }

        int i = 0;
        while (i < dstCapacity - 1 && src[i] != 0)
        {
            dst[i] = src[i];
            i++;
        }

        dst[i] = 0;
    }

    [TestMethod]
    public void EnumerateInstanceVersion_ReturnsValidVersion()
    {
        var pfnEnumVersion = vkGetGlobalProcAddr<PFN_vkEnumerateInstanceVersion>();
        if (pfnEnumVersion.IsNull)
        {
            if (TestPlatform.IsAlpineTestEnvironment)
            {
                Assert.Fail("Expected vkEnumerateInstanceVersion to be exported by Alpine 3.25 vulkan-loader 1.4.");
            }

            Assert.Inconclusive("Vulkan 1.0-only loader does not export vkEnumerateInstanceVersion.");
        }

        vkEnumerateInstanceVersion(out var versionOut).VkCheck("vkEnumerateInstanceVersion(out)");

        uint versionPtr = 0;
        vkEnumerateInstanceVersion(&versionPtr).VkCheck("vkEnumerateInstanceVersion(ptr)");
        Assert.AreEqual(versionOut, versionPtr);

        var version = new VkVersion(versionOut);
        Assert.AreEqual(0, version.Variant);
        Assert.IsTrue(version.Major >= 1, $"Expected major version >= 1, got {version}");
        Assert.IsTrue(version >= VK_API_VERSION_1_0, $"Expected version >= 1.0.0, got {version}");

        if (TestPlatform.IsAlpineTestEnvironment)
        {
            // Alpine 3.25 ships vulkan-loader 1.4.x
            Assert.IsTrue(version.Major > 1 || version.Minor >= 4,
                $"Expected Vulkan loader >= 1.4 on Alpine 3.25, got {version}");
        }
    }

    [TestMethod]
    public void EnumerateInstanceExtensionsAndLayers_WorkWithSpanAndPointerOverloads()
    {
        // Extension count via Span/out overload
        vkEnumerateInstanceExtensionProperties(default, out var extCount).VkCheck();

        // Extension count via raw pointer overload
        uint extCountPtr = 0;
        vkEnumerateInstanceExtensionProperties(null, &extCountPtr, null).VkCheck();
        Assert.AreEqual(extCount, extCountPtr);

        if (extCount > 0)
        {
            var extensions = new VkExtensionProperties[extCount];
            var enumResult = vkEnumerateInstanceExtensionProperties(default, extensions);
            Assert.IsTrue(enumResult == VK_SUCCESS || enumResult == VK_INCOMPLETE,
                $"Unexpected vkEnumerateInstanceExtensionProperties result: {enumResult}");

            // Also verify count-preserving helper returns valid non-empty extension names
            var available = VulkanTestHelper.GetAvailableInstanceExtensions();
            Assert.IsTrue(available.Count > 0);
            foreach (var name in available)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(name));
            }

            // Querying fewer than available should return VK_INCOMPLETE
            if (extCount > 1)
            {
                uint partialCount = 1;
                VkExtensionProperties single = default;
                var partialResult = vkEnumerateInstanceExtensionProperties(null, &partialCount, &single);
                Assert.AreEqual(VK_INCOMPLETE, partialResult);
                Assert.AreEqual(1u, partialCount);
            }
        }

        // Requesting a non-existent layer must return VK_ERROR_LAYER_NOT_PRESENT
        var missingLayerResult = vkEnumerateInstanceExtensionProperties("VK_LAYER_NON_EXISTENT_XENOATOM_TEST", out _);
        Assert.AreEqual(VK_ERROR_LAYER_NOT_PRESENT, missingLayerResult);

        // Instance layer enumeration (count + pointer/Span)
        vkEnumerateInstanceLayerProperties(out var layerCount).VkCheck();
        uint layerCountPtr = 0;
        vkEnumerateInstanceLayerProperties(&layerCountPtr, null).VkCheck();
        Assert.AreEqual(layerCount, layerCountPtr);

        if (layerCount > 0)
        {
            var layers = new VkLayerProperties[layerCount];
            fixed (VkLayerProperties* pLayers = layers)
            {
                uint actualLayers = layerCount;
                var layerRes = vkEnumerateInstanceLayerProperties(&actualLayers, pLayers);
                Assert.IsTrue(layerRes == VK_SUCCESS || layerRes == VK_INCOMPLETE);
                for (int i = 0; i < (int)actualLayers; i++)
                {
                    fixed (byte* pName = layers[i].layerName)
                    {
                        var layerName = VulkanTestHelper.ReadNullTerminatedUtf8(pName, 256);
                        Assert.IsFalse(string.IsNullOrWhiteSpace(layerName));
                    }
                }
            }
        }
    }

    [TestMethod]
    public void CreateInstance_And_FunctionPointerLoading_Works()
    {
        // Global function pointer lookup (vkCreateInstance is guaranteed on all Vulkan 1.0+ loaders)
        var pfnCreateInstance = vkGetGlobalProcAddr<PFN_vkCreateInstance>();
        Assert.IsFalse(pfnCreateInstance.IsNull);
        Assert.AreNotEqual(nint.Zero, pfnCreateInstance.Pointer);
        Assert.AreEqual("vkCreateInstance", PFN_vkCreateInstance.Name.ToString());

        var pfnEnumVersion = vkGetGlobalProcAddr<PFN_vkEnumerateInstanceVersion>();
        if (!pfnEnumVersion.IsNull)
        {
            Assert.AreEqual("vkEnumerateInstanceVersion", PFN_vkEnumerateInstanceVersion.Name.ToString());
            uint pfnVersion = 0;
            pfnEnumVersion.Invoke(&pfnVersion).VkCheck();
            Assert.IsTrue(pfnVersion >= VK_API_VERSION_1_0);
        }
        else if (TestPlatform.IsAlpineTestEnvironment)
        {
            Assert.Fail("Expected vkEnumerateInstanceVersion global proc on Alpine 3.25.");
        }

        var instance = VulkanTestHelper.CreateInstance();
        try
        {
            // Instance function pointer via generic helper
            var pfnEnumDevices = vkGetInstanceProcAddr<PFN_vkEnumeratePhysicalDevices>(instance);
            Assert.IsFalse(pfnEnumDevices.IsNull);
            Assert.AreNotEqual(nint.Zero, pfnEnumDevices.Pointer);
            Assert.AreEqual("vkEnumeratePhysicalDevices", PFN_vkEnumeratePhysicalDevices.Name.ToString());

            // Same pointer via ReadOnlySpan<char> overload
            var rawPfn = vkGetInstanceProcAddr(instance, "vkEnumeratePhysicalDevices");
            Assert.AreEqual(pfnEnumDevices.Pointer, (nint)rawPfn.Value);

            // Equality operators on PFN structs
            var pfnEnumDevices2 = vkGetInstanceProcAddr<PFN_vkEnumeratePhysicalDevices>(instance);
            Assert.IsTrue(pfnEnumDevices == pfnEnumDevices2);
            Assert.IsFalse(pfnEnumDevices != pfnEnumDevices2);
            Assert.AreEqual(pfnEnumDevices.GetHashCode(), pfnEnumDevices2.GetHashCode());

            // Invoke instance PFN directly
            uint deviceCount = 0;
            pfnEnumDevices.Invoke(instance, &deviceCount, null).VkCheck();

            if (TestPlatform.IsAlpineTestEnvironment)
            {
                Assert.IsTrue(deviceCount >= 1, "Expected at least 1 physical device on Alpine Lavapipe.");
            }

            // Unknown function name returns null pointer
            var missingPfn = vkGetInstanceProcAddr(instance, "vkNonExistentFunctionXenoAtom");
            Assert.AreEqual(nint.Zero, (nint)missingPfn.Value);
        }
        finally
        {
            vkDestroyInstance(instance, null);
        }
    }

    [TestMethod]
    public void DebugUtilsMessenger_ReceivesSubmittedCallback()
    {
        var availableExtensions = VulkanTestHelper.GetAvailableInstanceExtensions();
        var debugUtilsExtName = VK_EXT_DEBUG_UTILS_EXTENSION_NAME.ToString()!;
        Assert.AreEqual("VK_EXT_debug_utils", debugUtilsExtName);

        if (!availableExtensions.Contains(debugUtilsExtName))
        {
            if (TestPlatform.IsAlpineTestEnvironment)
            {
                Assert.Fail($"Expected {debugUtilsExtName} instance extension to be available on Alpine 3.25 vulkan-loader.");
            }

            Assert.Inconclusive($"{debugUtilsExtName} extension is not available on this host.");
        }

        var instance = VulkanTestHelper.CreateInstance(enabledExtensions: [debugUtilsExtName]);
        try
        {
            var pfnCreate = vkGetInstanceProcAddr<PFN_vkCreateDebugUtilsMessengerEXT>(instance);
            var pfnDestroy = vkGetInstanceProcAddr<PFN_vkDestroyDebugUtilsMessengerEXT>(instance);
            var pfnSubmit = vkGetInstanceProcAddr<PFN_vkSubmitDebugUtilsMessageEXT>(instance);

            Assert.IsFalse(pfnCreate.IsNull, "vkCreateDebugUtilsMessengerEXT pointer was null.");
            Assert.IsFalse(pfnDestroy.IsNull, "vkDestroyDebugUtilsMessengerEXT pointer was null.");
            Assert.IsFalse(pfnSubmit.IsNull, "vkSubmitDebugUtilsMessageEXT pointer was null.");

            DebugCallbackState state = default;

            var createInfo = new VkDebugUtilsMessengerCreateInfoEXT
            {
                messageSeverity =
                    VK_DEBUG_UTILS_MESSAGE_SEVERITY_VERBOSE_BIT_EXT |
                    VK_DEBUG_UTILS_MESSAGE_SEVERITY_INFO_BIT_EXT |
                    VK_DEBUG_UTILS_MESSAGE_SEVERITY_WARNING_BIT_EXT |
                    VK_DEBUG_UTILS_MESSAGE_SEVERITY_ERROR_BIT_EXT,
                messageType =
                    VK_DEBUG_UTILS_MESSAGE_TYPE_GENERAL_BIT_EXT |
                    VK_DEBUG_UTILS_MESSAGE_TYPE_VALIDATION_BIT_EXT |
                    VK_DEBUG_UTILS_MESSAGE_TYPE_PERFORMANCE_BIT_EXT,
                pfnUserCallback = new PFN_vkDebugUtilsMessengerCallbackEXT(&DebugMessengerCallback),
                pUserData = &state,
            };

            pfnCreate.Invoke(instance, createInfo, null, out var messenger).VkCheck("vkCreateDebugUtilsMessengerEXT");
            Assert.AreNotEqual(default(VkDebugUtilsMessengerEXT), messenger);

            try
            {
                ReadOnlySpan<byte> msgIdName = "XenoAtom.TestMsgId"u8;
                ReadOnlySpan<byte> msgText = "Hello from XenoAtom.Interop.vulkan debug callback!"u8;

                fixed (byte* pMsgIdName = msgIdName)
                fixed (byte* pMsgText = msgText)
                {
                    var callbackData = new VkDebugUtilsMessengerCallbackDataEXT
                    {
                        pMessageIdName = pMsgIdName,
                        messageIdNumber = 4242,
                        pMessage = pMsgText,
                    };

                    pfnSubmit.Invoke(
                        instance,
                        VK_DEBUG_UTILS_MESSAGE_SEVERITY_WARNING_BIT_EXT,
                        VK_DEBUG_UTILS_MESSAGE_TYPE_GENERAL_BIT_EXT,
                        callbackData);
                }

                Assert.IsTrue(state.CallCount >= 1, "Debug utils callback was not invoked.");
                Assert.AreEqual(VK_DEBUG_UTILS_MESSAGE_SEVERITY_WARNING_BIT_EXT, state.LastSeverity);
                Assert.AreEqual(VK_DEBUG_UTILS_MESSAGE_TYPE_GENERAL_BIT_EXT, state.LastMessageType);
                Assert.AreEqual(4242, state.LastMessageIdNumber);
                Assert.AreEqual("XenoAtom.TestMsgId", VulkanTestHelper.ReadNullTerminatedUtf8(state.LastMessageIdName, 128));
                Assert.AreEqual("Hello from XenoAtom.Interop.vulkan debug callback!", VulkanTestHelper.ReadNullTerminatedUtf8(state.LastMessage, 256));
            }
            finally
            {
                pfnDestroy.Invoke(instance, messenger, null);
            }
        }
        finally
        {
            vkDestroyInstance(instance, null);
        }
    }

    [TestMethod]
    public void VkVersion_ResultHelpers_And_ValueTypes_WorkCorrectly()
    {
        // VkVersion operators, formatting, equality, hashcode, implicit conversions, and variant bits
        var v10 = new VkVersion(VK_API_VERSION_1_0);
        var v13 = new VkVersion(1, 3, 275);
        Assert.AreEqual(0, v13.Variant);
        Assert.AreEqual(1, v13.Major);
        Assert.AreEqual(3, v13.Minor);
        Assert.AreEqual(275, v13.Patch);
        Assert.AreEqual("1.3.275", v13.ToString());

        // Non-zero variant bits (bits 29..31) must not pollute Major (bits 22..28)
        var variantVersion = new VkVersion(0x20403007u);
        Assert.AreEqual(1, variantVersion.Variant);
        Assert.AreEqual(1, variantVersion.Major);
        Assert.AreEqual(3, variantVersion.Minor);
        Assert.AreEqual(7, variantVersion.Patch);
        Assert.AreEqual("1.1.3.7", variantVersion.ToString());
        Assert.AreEqual(variantVersion, new VkVersion(1, 1, 3, 7));

        uint raw = v13;
        VkVersion roundTripped = raw;
        Assert.IsTrue(v13 == roundTripped);
        Assert.IsFalse(v13 != roundTripped);
        Assert.IsTrue(v13.Equals((object)roundTripped));
        Assert.AreEqual(v13.GetHashCode(), roundTripped.GetHashCode());
        Assert.IsTrue(v10 != v13);

        var attr = new VkVersionAttribute(VK_API_VERSION_1_2);
        Assert.AreEqual(new VkVersion(1, 2, 0), attr.Version);

        // VkCheck allows >= 0 results without throwing
        Assert.AreEqual(VK_SUCCESS, VK_SUCCESS.VkCheck());
        Assert.AreEqual(VK_NOT_READY, VK_NOT_READY.VkCheck());
        Assert.AreEqual(VK_TIMEOUT, VK_TIMEOUT.VkCheck());
        Assert.AreEqual(VK_INCOMPLETE, VK_INCOMPLETE.VkCheck());

        // VkCheck throws VulkanException on negative error codes with context
        var ex = Assert.Throws<VulkanException>(() => VK_ERROR_OUT_OF_DEVICE_MEMORY.VkCheck("alloc test"));
        Assert.AreEqual(VK_ERROR_OUT_OF_DEVICE_MEMORY, ex.Result);
        StringAssert.Contains(ex.Message, "alloc test");
        StringAssert.Contains(ex.Message, nameof(VK_ERROR_OUT_OF_DEVICE_MEMORY));

        // Unknown error code formatting
        var unknownResult = (VkResult)(-999999);
        var unknownText = VulkanException.ConvertResultToText(unknownResult);
        StringAssert.StartsWith(unknownText, "0x");

        // VkBool32 conversions
        VkBool32 bTrue = true;
        VkBool32 bFalse = false;
        Assert.AreEqual(1u, bTrue.Value);
        Assert.AreEqual(0u, bFalse.Value);
        Assert.IsTrue((bool)bTrue);
        Assert.IsFalse((bool)bFalse);

        // Helper constructors in vulkan_core.extensions.cs
        var off2 = new VkOffset2D(-4, 8);
        Assert.AreEqual(-4, off2.x);
        Assert.AreEqual(8, off2.y);

        var off3 = new VkOffset3D(1, 2, 3);
        Assert.AreEqual(3, off3.z);

        var ext2 = new VkExtent2D(640, 480);
        Assert.AreEqual(640u, ext2.width);
        Assert.AreEqual(480u, ext2.height);

        var ext3 = new VkExtent3D(64, 32, 16);
        Assert.AreEqual(16u, ext3.depth);

        var rect = new VkRect2D(off2, ext2);
        Assert.AreEqual(off2, rect.offset);
        Assert.AreEqual(ext2, rect.extent);

        var clearColor = new VkClearColorValue(0.25f, 0.5f, 0.75f, 1.0f);
        Assert.AreEqual(0.25f, clearColor.float32[0]);
        Assert.AreEqual(0.5f, clearColor.float32[1]);
        Assert.AreEqual(0.75f, clearColor.float32[2]);
        Assert.AreEqual(1.0f, clearColor.float32[3]);

        var clearDepth = new VkClearDepthStencilValue(1.0f, 0xFF);
        Assert.AreEqual(1.0f, clearDepth.depth);
        Assert.AreEqual(0xFFu, clearDepth.stencil);
    }

    [TestMethod]
    public void BitfieldStructSetters_RoundTripExactBits()
    {
        // Regression test for generated bitfield setter operator precedence (mask << shift vs (value & mask) << shift)
        var instance = new VkAccelerationStructureInstanceKHR
        {
            instanceCustomIndex = 0x123456u,
            mask = 0xABu,
            instanceShaderBindingTableRecordOffset = 0x654321u,
            flags = VK_GEOMETRY_INSTANCE_TRIANGLE_FACING_CULL_DISABLE_BIT_KHR | VK_GEOMETRY_INSTANCE_FORCE_OPAQUE_BIT_KHR,
            accelerationStructureReference = unchecked((nuint)0x1122334455667788UL),
        };

        Assert.AreEqual(0x123456u, instance.instanceCustomIndex);
        Assert.AreEqual(0xABu, instance.mask);
        Assert.AreEqual(0x654321u, instance.instanceShaderBindingTableRecordOffset);
        Assert.AreEqual(
            VK_GEOMETRY_INSTANCE_TRIANGLE_FACING_CULL_DISABLE_BIT_KHR | VK_GEOMETRY_INSTANCE_FORCE_OPAQUE_BIT_KHR,
            instance.flags);
        Assert.AreEqual(unchecked((nuint)0x1122334455667788UL), instance.accelerationStructureReference);

        // Verify exact raw bit packing: transform (48 bytes), word0 (customIndex:24 | mask:8), word1 (sbtOffset:24 | flags:8)
        Assert.AreEqual(64, sizeof(VkAccelerationStructureInstanceKHR));
        uint* rawWords = (uint*)&instance;
        Assert.AreEqual(0xAB123456u, rawWords[12]);
        Assert.AreEqual(0x05654321u, rawWords[13]);

        // Updating high bitfield must not clobber low bitfield and vice versa
        instance.mask = 0xFFu;
        Assert.AreEqual(0x123456u, instance.instanceCustomIndex);
        Assert.AreEqual(0xFFu, instance.mask);
        instance.instanceCustomIndex = 555u;
        Assert.AreEqual(555u, instance.instanceCustomIndex);
        Assert.AreEqual(0xFFu, instance.mask);
    }

    [TestMethod]
    public void SharedCountSpanOverloads_ValidateLengthBeforeNativeCall()
    {
        // Mismatched mandatory arrays must throw ArgumentException before calling native Vulkan
        Assert.Throws<ArgumentException>(() =>
        {
            VkBuffer[] buffers = [default, default];
            VkDeviceSize[] offsets = [0];
            vkCmdBindVertexBuffers(default, 0, buffers, offsets);
        });

        Assert.Throws<ArgumentException>(() =>
        {
            VkEvent[] events = [default, default];
            VkDependencyInfo[] deps = [new VkDependencyInfo()];
            vkCmdWaitEvents2(default, events, deps);
        });

        // Optional spans in vkCmdBindVertexBuffers2: mismatched non-empty pSizes/pStrides must throw
        Assert.Throws<ArgumentException>(() =>
        {
            VkBuffer[] buffers = [default, default];
            VkDeviceSize[] offsets = [0, 0];
            VkDeviceSize[] badSizes = [64];
            vkCmdBindVertexBuffers2(default, 0, buffers, offsets, badSizes, ReadOnlySpan<VkDeviceSize>.Empty);
        });

        Assert.Throws<ArgumentException>(() =>
        {
            VkBuffer[] buffers = [default, default];
            VkDeviceSize[] offsets = [0, 0];
            VkDeviceSize[] badStrides = [16];
            vkCmdBindVertexBuffers2(default, 0, buffers, offsets, ReadOnlySpan<VkDeviceSize>.Empty, badStrides);
        });

        // Extension PFN with output span shorter than input span must throw before calling native code
        Assert.Throws<ArgumentException>(() =>
        {
            PFN_vkGetCalibratedTimestampsKHR pfn = default;
            VkCalibratedTimestampInfoKHR[] infos = [new VkCalibratedTimestampInfoKHR(), new VkCalibratedTimestampInfoKHR()];
            nuint[] shortTimestamps = new nuint[1];
            pfn.Invoke(default, infos, shortTimestamps, out _);
        });
    }
}

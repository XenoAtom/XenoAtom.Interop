// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.vulkan;

[TestClass]
public class BasicTests
{
    [TestMethod]
    public unsafe void TestSimple()
    {
        // Vulkan application information
        VkApplicationInfo appInfo = new () {
            sType = VK_STRUCTURE_TYPE_APPLICATION_INFO,
            apiVersion = VK_API_VERSION_1_0
        };

        // Vulkan instance creation information
        VkInstanceCreateInfo createInfo = new () {
            sType = VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO,
            pApplicationInfo = &appInfo,
        };

        var result = vkCreateInstance(createInfo, null, out var instance);
        Assert.AreEqual(VK_SUCCESS, result);
        try
        {
            result.VkCheck(); // Should not throw

            result = VkResult.VK_ERROR_DEVICE_LOST;
            Assert.Throws<VulkanException>(() => result.VkCheck());
        }
        finally
        {
            // Destroy the instance
            vkDestroyInstance(instance, default);
        }
    }

    [TestMethod]
    public unsafe void TestListExtensions()
    {
        uint count = 0;
        VkExtensionProperties[]? propArrays = null;
        VkResult result;
        do
        {
            vkEnumerateInstanceExtensionProperties(null, &count, null).VkCheck("vkEnumerateInstanceExtensionProperties(count)");
            if (count == 0)
            {
                return;
            }

            propArrays = new VkExtensionProperties[count];
            fixed (VkExtensionProperties* pProps = propArrays)
            {
                result = vkEnumerateInstanceExtensionProperties(null, &count, pProps);
            }
        }
        while (result == VK_INCOMPLETE);

        Assert.AreEqual(VK_SUCCESS, result);

        for (int i = 0; i < (int)count; i++)
        {
            fixed (byte* pName = propArrays[i].extensionName)
            {
                var name = VulkanTestHelper.ReadNullTerminatedUtf8(pName, 256);
                Assert.IsFalse(string.IsNullOrWhiteSpace(name));
                Console.WriteLine($"Extension: {name}");
            }
        }
    }

    [TestMethod]
    public void TestVkVersion()
    {
        var version = new VkVersion(VK_API_VERSION_1_0);
        Assert.AreEqual(0, version.Variant);
        Assert.AreEqual(1, version.Major);
        Assert.AreEqual(0, version.Minor);
        Assert.AreEqual(0, version.Patch);
        Assert.AreEqual("1.0.0", version.ToString());

        version = new VkVersion(1, 1, 0);
        Assert.AreEqual(1, version.Major);
        Assert.AreEqual(1, version.Minor);
        Assert.AreEqual(0, version.Patch);
        Assert.AreEqual("1.1.0", version.ToString());

        version = new VkVersion(1, 2, 3);
        Assert.AreEqual(1, version.Major);
        Assert.AreEqual(2, version.Minor);
        Assert.AreEqual(3, version.Patch);
        Assert.AreEqual("1.2.3", version.ToString());

        version = VK_API_VERSION_1_0;
        VkVersion version2 = VK_API_VERSION_1_0;
        Assert.AreEqual(version, version2);

        version = VK_API_VERSION_1_1;
        Assert.AreNotEqual(version, version2);
    }
}

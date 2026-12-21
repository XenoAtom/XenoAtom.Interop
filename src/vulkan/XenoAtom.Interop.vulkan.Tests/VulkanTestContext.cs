// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.vulkan;

internal static unsafe class VulkanTestHelper
{
    public const ulong DefaultWaitTimeoutNs = 30_000_000_000UL; // 30 seconds
    public static readonly VkDeviceSize WholeSize = VK_WHOLE_SIZE;

    public static uint QueryLoaderApiVersion()
    {
        var pfn = vkGetGlobalProcAddr<PFN_vkEnumerateInstanceVersion>();
        if (pfn.IsNull)
        {
            return VK_API_VERSION_1_0;
        }

        uint rawVersion = 0;
        pfn.Invoke(&rawVersion).VkCheck("vkEnumerateInstanceVersion");
        return rawVersion;
    }

    public static VkVersion GetSafeRequestedApiVersion()
    {
        var loaderVersion = new VkVersion(QueryLoaderApiVersion());
        return new VkVersion(loaderVersion.Variant, loaderVersion.Major, loaderVersion.Minor, 0);
    }

    public static uint MinApiVersion(uint a, uint b) => a < b ? a : b;

    public static HashSet<string> GetAvailableInstanceExtensions()
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        uint count = 0;
        VkExtensionProperties[] props;
        VkResult vkResult;

        do
        {
            vkEnumerateInstanceExtensionProperties(null, &count, null).VkCheck("vkEnumerateInstanceExtensionProperties(count)");
            if (count == 0)
            {
                return result;
            }

            props = new VkExtensionProperties[count];
            fixed (VkExtensionProperties* pProps = props)
            {
                vkResult = vkEnumerateInstanceExtensionProperties(null, &count, pProps);
            }
        }
        while (vkResult == VK_INCOMPLETE);

        Assert.AreEqual(VK_SUCCESS, vkResult, $"vkEnumerateInstanceExtensionProperties failed: {vkResult}");

        for (int i = 0; i < (int)count; i++)
        {
            fixed (byte* pName = props[i].extensionName)
            {
                var name = ReadNullTerminatedUtf8(pName, 256);
                if (!string.IsNullOrEmpty(name))
                {
                    result.Add(name);
                }
            }
        }

        return result;
    }

    public static VkInstance CreateInstance(out uint requestedApiVersion, uint apiVersion = 0, string[]? enabledExtensions = null)
    {
        if (apiVersion == 0)
        {
            apiVersion = GetSafeRequestedApiVersion();
        }

        requestedApiVersion = apiVersion;

        ReadOnlySpan<byte> appName = "XenoAtom.Interop.vulkan.Tests"u8;
        ReadOnlySpan<byte> engineName = "XenoAtom.Interop"u8;

        byte** ppExtensions = null;
        var extensionCount = enabledExtensions?.Length ?? 0;
        var allocatedNames = new List<nint>(extensionCount);

        try
        {
            if (extensionCount > 0)
            {
                ppExtensions = (byte**)NativeMemory.Alloc((nuint)extensionCount, (nuint)sizeof(byte*));
                for (int i = 0; i < extensionCount; i++)
                {
                    var utf8Bytes = Encoding.UTF8.GetBytes(enabledExtensions![i]);
                    var buf = (byte*)NativeMemory.Alloc((nuint)(utf8Bytes.Length + 1));
                    utf8Bytes.CopyTo(new Span<byte>(buf, utf8Bytes.Length));
                    buf[utf8Bytes.Length] = 0;
                    ppExtensions[i] = buf;
                    allocatedNames.Add((nint)buf);
                }
            }

            fixed (byte* pAppName = appName)
            fixed (byte* pEngineName = engineName)
            {
                var appInfo = new VkApplicationInfo
                {
                    pApplicationName = pAppName,
                    applicationVersion = new VkVersion(1, 0, 0),
                    pEngineName = pEngineName,
                    engineVersion = new VkVersion(1, 0, 0),
                    apiVersion = apiVersion,
                };

                var createInfo = new VkInstanceCreateInfo
                {
                    pApplicationInfo = &appInfo,
                    enabledExtensionCount = (uint)extensionCount,
                    ppEnabledExtensionNames = ppExtensions,
                };

                vkCreateInstance(createInfo, null, out var instance).VkCheck("vkCreateInstance");
                Assert.AreNotEqual(default(VkInstance), instance);
                return instance;
            }
        }
        finally
        {
            foreach (var ptr in allocatedNames)
            {
                NativeMemory.Free((void*)ptr);
            }

            if (ppExtensions != null)
            {
                NativeMemory.Free(ppExtensions);
            }
        }
    }

    public static VkInstance CreateInstance(uint apiVersion = 0, string[]? enabledExtensions = null)
        => CreateInstance(out _, apiVersion, enabledExtensions);

    public static VkPhysicalDevice[] EnumeratePhysicalDevicesOrSkip(VkInstance instance)
    {
        uint count = 0;
        VkPhysicalDevice[] devices;
        VkResult vkResult;

        do
        {
            vkEnumeratePhysicalDevices(instance, &count, null).VkCheck("vkEnumeratePhysicalDevices(count)");
            if (count == 0)
            {
                if (TestPlatform.IsAlpineTestEnvironment)
                {
                    Assert.Fail("Expected at least one Vulkan physical device (Mesa Lavapipe) in Alpine test environment, but found 0.");
                }

                Assert.Inconclusive("No Vulkan physical devices found on this machine.");
            }

            devices = new VkPhysicalDevice[count];
            fixed (VkPhysicalDevice* pDevices = devices)
            {
                vkResult = vkEnumeratePhysicalDevices(instance, &count, pDevices);
            }
        }
        while (vkResult == VK_INCOMPLETE);

        Assert.AreEqual(VK_SUCCESS, vkResult, $"vkEnumeratePhysicalDevices failed: {vkResult}");
        return count == devices.Length ? devices : devices[..(int)count];
    }

    public static bool IsLavapipeDevice(VkPhysicalDevice physicalDevice, uint requestedApiVersion, in VkPhysicalDeviceProperties props)
    {
        var effectiveVersion = MinApiVersion(requestedApiVersion, props.apiVersion);
        if (effectiveVersion >= VK_API_VERSION_1_2)
        {
            var driverProps = new VkPhysicalDeviceDriverProperties();
            var props2 = new VkPhysicalDeviceProperties2
            {
                pNext = &driverProps,
            };
            vkGetPhysicalDeviceProperties2(physicalDevice, ref props2);
            if (driverProps.driverID == VK_DRIVER_ID_MESA_LLVMPIPE)
            {
                return true;
            }
        }

        fixed (byte* pName = props.deviceName)
        {
            var name = ReadNullTerminatedUtf8(pName, 256);
            return name.Contains("llvmpipe", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("lavapipe", StringComparison.OrdinalIgnoreCase);
        }
    }

    public static bool QueueFamilySupports(VkQueueFlags available, VkQueueFlags required)
    {
        // Per Vulkan spec, any queue family supporting GRAPHICS or COMPUTE implicitly supports TRANSFER.
        var effective = available;
        if ((available & (VK_QUEUE_GRAPHICS_BIT | VK_QUEUE_COMPUTE_BIT)) != 0)
        {
            effective |= VK_QUEUE_TRANSFER_BIT;
        }

        return (effective & required) == required;
    }

    public static bool TrySelectPhysicalDevice(
        VkInstance instance,
        uint requestedApiVersion,
        VkQueueFlags requiredQueueFlags,
        out VkPhysicalDevice selectedDevice,
        out uint selectedQueueFamilyIndex,
        out VkPhysicalDeviceProperties selectedProps,
        out VkQueueFamilyProperties selectedQueueProps)
    {
        var devices = EnumeratePhysicalDevicesOrSkip(instance);

        // On Alpine test environment, prefer Mesa Lavapipe deterministically if multiple devices exist.
        if (TestPlatform.IsAlpineTestEnvironment &&
            TryFindMatchingDevice(devices, requestedApiVersion, requiredQueueFlags, requireLavapipe: true,
                out selectedDevice, out selectedQueueFamilyIndex, out selectedProps, out selectedQueueProps))
        {
            return true;
        }

        return TryFindMatchingDevice(devices, requestedApiVersion, requiredQueueFlags, requireLavapipe: false,
            out selectedDevice, out selectedQueueFamilyIndex, out selectedProps, out selectedQueueProps);
    }

    private static bool TryFindMatchingDevice(
        VkPhysicalDevice[] devices,
        uint requestedApiVersion,
        VkQueueFlags requiredQueueFlags,
        bool requireLavapipe,
        out VkPhysicalDevice selectedDevice,
        out uint selectedQueueFamilyIndex,
        out VkPhysicalDeviceProperties selectedProps,
        out VkQueueFamilyProperties selectedQueueProps)
    {
        foreach (var device in devices)
        {
            vkGetPhysicalDeviceProperties(device, out var props);
            if (requireLavapipe && !IsLavapipeDevice(device, requestedApiVersion, props))
            {
                continue;
            }

            uint qfCount = 0;
            vkGetPhysicalDeviceQueueFamilyProperties(device, &qfCount, null);
            if (qfCount == 0)
            {
                continue;
            }

            var qfProps = new VkQueueFamilyProperties[qfCount];
            fixed (VkQueueFamilyProperties* pQfProps = qfProps)
            {
                vkGetPhysicalDeviceQueueFamilyProperties(device, &qfCount, pQfProps);
            }

            for (uint i = 0; i < qfCount; i++)
            {
                if (qfProps[i].queueCount > 0 && QueueFamilySupports(qfProps[i].queueFlags, requiredQueueFlags))
                {
                    selectedDevice = device;
                    selectedQueueFamilyIndex = i;
                    selectedProps = props;
                    selectedQueueProps = qfProps[i];
                    return true;
                }
            }
        }

        selectedDevice = default;
        selectedQueueFamilyIndex = 0;
        selectedProps = default;
        selectedQueueProps = default;
        return false;
    }

    public static uint FindMemoryTypeIndex(
        in VkPhysicalDeviceMemoryProperties memProps,
        uint typeFilter,
        VkMemoryPropertyFlags requiredFlags)
    {
        if (TryFindMemoryTypeIndex(memProps, typeFilter, requiredFlags, out var index))
        {
            return index;
        }

        Assert.Fail($"Unable to find Vulkan memory type matching filter 0x{typeFilter:X} and flags {requiredFlags}.");
        return 0;
    }

    public static bool TryFindMemoryTypeIndex(
        in VkPhysicalDeviceMemoryProperties memProps,
        uint typeFilter,
        VkMemoryPropertyFlags requiredFlags,
        out uint memoryTypeIndex,
        VkMemoryPropertyFlags forbiddenFlags = default)
    {
        for (uint i = 0; i < memProps.memoryTypeCount; i++)
        {
            var flags = memProps.memoryTypes[(int)i].propertyFlags;
            if ((typeFilter & (1u << (int)i)) != 0 &&
                (flags & requiredFlags) == requiredFlags &&
                (flags & forbiddenFlags) == 0)
            {
                memoryTypeIndex = i;
                return true;
            }
        }

        memoryTypeIndex = 0;
        return false;
    }

    public static string ReadNullTerminatedUtf8(byte* ptr, int maxLength)
    {
        if (ptr == null)
        {
            return string.Empty;
        }

        var span = new ReadOnlySpan<byte>(ptr, maxLength);
        var zeroIdx = span.IndexOf((byte)0);
        if (zeroIdx >= 0)
        {
            span = span.Slice(0, zeroIdx);
        }

        return Encoding.UTF8.GetString(span);
    }

    public static ulong AlignUp(ulong value, ulong alignment)
    {
        if (alignment <= 1)
        {
            return value;
        }

        return (value + alignment - 1) / alignment * alignment;
    }
}

internal sealed unsafe class VulkanDeviceContext : IDisposable
{
    public VkInstance Instance { get; }
    public VkPhysicalDevice PhysicalDevice { get; }
    public VkDevice Device { get; }
    public VkQueue Queue { get; }
    public uint QueueFamilyIndex { get; }
    public VkPhysicalDeviceProperties Properties { get; }
    public VkQueueFamilyProperties QueueFamilyProperties { get; }
    public VkPhysicalDeviceMemoryProperties MemoryProperties { get; }
    public VkCommandPool CommandPool { get; }
    public bool TimelineSemaphoreEnabled { get; }
    public bool Synchronization2Enabled { get; }
    public VkVersion RequestedApiVersion { get; }
    public VkVersion DeviceApiVersion => new(Properties.apiVersion);
    public VkVersion EffectiveApiVersion => new(VulkanTestHelper.MinApiVersion(RequestedApiVersion, Properties.apiVersion));

    private bool _disposed;

    private VulkanDeviceContext(
        VkInstance instance,
        uint requestedApiVersion,
        VkPhysicalDevice physicalDevice,
        VkDevice device,
        VkQueue queue,
        uint queueFamilyIndex,
        VkPhysicalDeviceProperties properties,
        VkQueueFamilyProperties queueFamilyProperties,
        VkPhysicalDeviceMemoryProperties memoryProperties,
        VkCommandPool commandPool,
        bool timelineSemaphoreEnabled,
        bool synchronization2Enabled)
    {
        Instance = instance;
        RequestedApiVersion = new VkVersion(requestedApiVersion);
        PhysicalDevice = physicalDevice;
        Device = device;
        Queue = queue;
        QueueFamilyIndex = queueFamilyIndex;
        Properties = properties;
        QueueFamilyProperties = queueFamilyProperties;
        MemoryProperties = memoryProperties;
        CommandPool = commandPool;
        TimelineSemaphoreEnabled = timelineSemaphoreEnabled;
        Synchronization2Enabled = synchronization2Enabled;
    }

    public static VulkanDeviceContext Create(
        VkQueueFlags requiredQueueFlags = VK_QUEUE_COMPUTE_BIT | VK_QUEUE_TRANSFER_BIT,
        bool enableTimelineSemaphoreIfSupported = false,
        bool enableSynchronization2IfSupported = false)
    {
        var instance = VulkanTestHelper.CreateInstance(out var requestedApiVersion);
        try
        {
            if (!VulkanTestHelper.TrySelectPhysicalDevice(
                instance,
                requestedApiVersion,
                requiredQueueFlags,
                out var physicalDevice,
                out var queueFamilyIndex,
                out var props,
                out var queueProps))
            {
                if (TestPlatform.IsAlpineTestEnvironment)
                {
                    Assert.Fail($"Expected a Vulkan physical device supporting queue flags {requiredQueueFlags} on Alpine Lavapipe.");
                }

                Assert.Inconclusive($"No Vulkan physical device supporting queue flags {requiredQueueFlags} was found.");
            }

            vkGetPhysicalDeviceMemoryProperties(physicalDevice, out var memProps);

            var effectiveVersion = VulkanTestHelper.MinApiVersion(requestedApiVersion, props.apiVersion);
            var timelineEnabled = false;
            var timelineFeatures = new VkPhysicalDeviceTimelineSemaphoreFeatures();
            if (enableTimelineSemaphoreIfSupported && effectiveVersion >= VK_API_VERSION_1_2)
            {
                var features2 = new VkPhysicalDeviceFeatures2
                {
                    pNext = &timelineFeatures,
                };
                vkGetPhysicalDeviceFeatures2(physicalDevice, ref features2);
                if (timelineFeatures.timelineSemaphore)
                {
                    timelineEnabled = true;
                }
            }

            var synchronization2Enabled = false;
            if (enableSynchronization2IfSupported && effectiveVersion >= VK_API_VERSION_1_3)
            {
                var synchronization2Features = new VkPhysicalDeviceSynchronization2Features();
                var features2 = new VkPhysicalDeviceFeatures2
                {
                    pNext = &synchronization2Features,
                };
                vkGetPhysicalDeviceFeatures2(physicalDevice, ref features2);
                synchronization2Enabled = synchronization2Features.synchronization2;
            }

            float queuePriority = 1.0f;
            var queueCreateInfo = new VkDeviceQueueCreateInfo
            {
                queueFamilyIndex = queueFamilyIndex,
                queueCount = 1,
                pQueuePriorities = &queuePriority,
            };

            var enableTimelineStruct = new VkPhysicalDeviceTimelineSemaphoreFeatures
            {
                timelineSemaphore = true,
            };

            var enableSynchronization2Struct = new VkPhysicalDeviceSynchronization2Features
            {
                pNext = timelineEnabled ? &enableTimelineStruct : null,
                synchronization2 = true,
            };

            var deviceCreateInfo = new VkDeviceCreateInfo
            {
                pNext = synchronization2Enabled ? &enableSynchronization2Struct : enableSynchronization2Struct.pNext,
                queueCreateInfoCount = 1,
                pQueueCreateInfos = &queueCreateInfo,
            };

            vkCreateDevice(physicalDevice, deviceCreateInfo, null, out var device).VkCheck("vkCreateDevice");

            try
            {
                vkGetDeviceQueue(device, queueFamilyIndex, 0, out var queue);
                Assert.AreNotEqual(default(VkQueue), queue);

                var poolCreateInfo = new VkCommandPoolCreateInfo
                {
                    flags = VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT,
                    queueFamilyIndex = queueFamilyIndex,
                };
                vkCreateCommandPool(device, poolCreateInfo, null, out var commandPool).VkCheck("vkCreateCommandPool");

                return new VulkanDeviceContext(
                    instance,
                    requestedApiVersion,
                    physicalDevice,
                    device,
                    queue,
                    queueFamilyIndex,
                    props,
                    queueProps,
                    memProps,
                    commandPool,
                    timelineEnabled,
                    synchronization2Enabled);
            }
            catch
            {
                vkDeviceWaitIdle(device);
                vkDestroyDevice(device, null);
                throw;
            }
        }
        catch
        {
            vkDestroyInstance(instance, null);
            throw;
        }
    }

    public VulkanBuffer CreateBuffer(
        ulong size,
        VkBufferUsageFlags usage,
        VkMemoryPropertyFlags memoryProperties = VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT,
        VkMemoryPropertyFlags forbiddenMemoryProperties = default)
    {
        var bufferInfo = new VkBufferCreateInfo
        {
            size = size,
            usage = usage,
            sharingMode = VK_SHARING_MODE_EXCLUSIVE,
        };

        vkCreateBuffer(Device, bufferInfo, null, out var buffer).VkCheck("vkCreateBuffer");
        try
        {
            vkGetBufferMemoryRequirements(Device, buffer, out var memReq);
            if (!VulkanTestHelper.TryFindMemoryTypeIndex(
                    MemoryProperties,
                    memReq.memoryTypeBits,
                    memoryProperties,
                    out var memoryTypeIndex,
                    forbiddenMemoryProperties))
            {
                Assert.Fail($"Unable to find Vulkan memory type matching filter 0x{memReq.memoryTypeBits:X}, required={memoryProperties}, forbidden={forbiddenMemoryProperties}.");
            }

            var actualFlags = MemoryProperties.memoryTypes[(int)memoryTypeIndex].propertyFlags;
            var isHostCoherent = (actualFlags & VK_MEMORY_PROPERTY_HOST_COHERENT_BIT) != 0;

            var allocInfo = new VkMemoryAllocateInfo
            {
                allocationSize = memReq.size,
                memoryTypeIndex = memoryTypeIndex,
            };

            vkAllocateMemory(Device, allocInfo, null, out var memory).VkCheck("vkAllocateMemory");
            try
            {
                vkBindBufferMemory(Device, buffer, memory, 0).VkCheck("vkBindBufferMemory");
                return new VulkanBuffer(Device, buffer, memory, size, memReq.size, actualFlags, isHostCoherent);
            }
            catch
            {
                vkFreeMemory(Device, memory, null);
                throw;
            }
        }
        catch
        {
            vkDestroyBuffer(Device, buffer, null);
            throw;
        }
    }

    public VkCommandBuffer AllocateCommandBuffer(VkCommandBufferLevel level = VK_COMMAND_BUFFER_LEVEL_PRIMARY)
    {
        var allocInfo = new VkCommandBufferAllocateInfo
        {
            commandPool = CommandPool,
            level = level,
            commandBufferCount = 1,
        };

        VkCommandBuffer cmd = default;
        vkAllocateCommandBuffers(Device, allocInfo, &cmd).VkCheck("vkAllocateCommandBuffers");
        return cmd;
    }

    public void SubmitAndWait(VkCommandBuffer cmd)
    {
        var fenceInfo = new VkFenceCreateInfo();
        vkCreateFence(Device, fenceInfo, null, out var fence).VkCheck("vkCreateFence");
        bool submitted = false;
        bool completed = false;
        try
        {
            var submitInfo = new VkSubmitInfo
            {
                commandBufferCount = 1,
                pCommandBuffers = &cmd,
            };

            vkQueueSubmit(Queue, 1, &submitInfo, fence).VkCheck("vkQueueSubmit");
            submitted = true;

            var waitResult = vkWaitForFences(Device, 1, &fence, true, VulkanTestHelper.DefaultWaitTimeoutNs);
            Assert.AreEqual(VK_SUCCESS, waitResult, $"vkWaitForFences did not complete with VK_SUCCESS (returned {waitResult}).");
            completed = true;
        }
        finally
        {
            if (submitted && !completed)
            {
                // Ensure the pending fence is no longer in use before destroying it (VUID-vkDestroyFence-fence-01120).
                vkDeviceWaitIdle(Device);
            }

            vkDestroyFence(Device, fence, null);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        vkDeviceWaitIdle(Device);
        vkDestroyCommandPool(Device, CommandPool, null);
        vkDestroyDevice(Device, null);
        vkDestroyInstance(Instance, null);
    }
}

internal sealed unsafe class VulkanBuffer : IDisposable
{
    private readonly VkDevice _device;
    private bool _disposed;

    public VkBuffer Handle { get; }
    public VkDeviceMemory Memory { get; }
    public ulong Size { get; }
    public ulong AllocationSize { get; }
    public VkMemoryPropertyFlags MemoryPropertyFlags { get; }
    public bool IsHostCoherent { get; }

    public VulkanBuffer(
        VkDevice device,
        VkBuffer handle,
        VkDeviceMemory memory,
        ulong size,
        ulong allocationSize,
        VkMemoryPropertyFlags memoryPropertyFlags,
        bool isHostCoherent)
    {
        _device = device;
        Handle = handle;
        Memory = memory;
        Size = size;
        AllocationSize = allocationSize;
        MemoryPropertyFlags = memoryPropertyFlags;
        IsHostCoherent = isHostCoherent;
    }

    public void WriteData<T>(ReadOnlySpan<T> data) where T : unmanaged
    {
        ulong byteCount = checked((ulong)data.Length * (ulong)sizeof(T));
        if (byteCount > Size)
        {
            throw new ArgumentOutOfRangeException(nameof(data), $"Data size ({byteCount} bytes) exceeds buffer size ({Size} bytes).");
        }

        void* mapped = null;
        vkMapMemory(_device, Memory, 0, VulkanTestHelper.WholeSize, 0, &mapped).VkCheck("vkMapMemory");
        try
        {
            var dst = new Span<T>(mapped, data.Length);
            data.CopyTo(dst);

            if (!IsHostCoherent)
            {
                var range = new VkMappedMemoryRange
                {
                    memory = Memory,
                    offset = 0,
                    size = VulkanTestHelper.WholeSize,
                };
                vkFlushMappedMemoryRanges(_device, 1, &range).VkCheck("vkFlushMappedMemoryRanges");
            }
        }
        finally
        {
            vkUnmapMemory(_device, Memory);
        }
    }

    public void ReadData<T>(Span<T> destination) where T : unmanaged
    {
        ulong byteCount = checked((ulong)destination.Length * (ulong)sizeof(T));
        if (byteCount > Size)
        {
            throw new ArgumentOutOfRangeException(nameof(destination), $"Destination size ({byteCount} bytes) exceeds buffer size ({Size} bytes).");
        }

        void* mapped = null;
        vkMapMemory(_device, Memory, 0, VulkanTestHelper.WholeSize, 0, &mapped).VkCheck("vkMapMemory");
        try
        {
            if (!IsHostCoherent)
            {
                var range = new VkMappedMemoryRange
                {
                    memory = Memory,
                    offset = 0,
                    size = VulkanTestHelper.WholeSize,
                };
                vkInvalidateMappedMemoryRanges(_device, 1, &range).VkCheck("vkInvalidateMappedMemoryRanges");
            }

            var src = new ReadOnlySpan<T>(mapped, destination.Length);
            src.CopyTo(destination);
        }
        finally
        {
            vkUnmapMemory(_device, Memory);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        vkDestroyBuffer(_device, Handle, null);
        vkFreeMemory(_device, Memory, null);
    }
}

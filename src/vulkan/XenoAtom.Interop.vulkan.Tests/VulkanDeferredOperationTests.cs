// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.vulkan;

/// <summary>
/// A deferred operation can access its arguments after the call, so the overloads pinning their arguments only during the call must reject it.
/// </summary>
[TestClass]
public unsafe class VulkanDeferredOperationTests
{
    // Calls received by the unmanaged callbacks: the tests of a class are running sequentially
    private static int _callCount;
    private static nint _lastDeferredOperation;

    /// <summary>
    /// The overloads with a span or `in` argument, called with an unmanaged callback instead of the driver.
    /// </summary>
    private static readonly Dictionary<Type, Func<VkDeferredOperationKHR, VkResult>> SafeOverloads = new()
    {
        [typeof(PFN_vkBuildAccelerationStructuresKHR)] = op => Load<PFN_vkBuildAccelerationStructuresKHR>((delegate* unmanaged[Stdcall]<nint, nint, uint, nint, nint, VkResult>)&BuildAccelerationStructures)
            .Invoke(default, op, new VkAccelerationStructureBuildGeometryInfoKHR[1], null),
        [typeof(PFN_vkBuildMicromapsEXT)] = op => Load<PFN_vkBuildMicromapsEXT>((delegate* unmanaged[Stdcall]<nint, nint, uint, nint, VkResult>)&BuildMicromaps)
            .Invoke(default, op, new VkMicromapBuildInfoEXT[1]),
        [typeof(PFN_vkCopyAccelerationStructureKHR)] = op => LoadCopy<PFN_vkCopyAccelerationStructureKHR>().Invoke(default, op, new VkCopyAccelerationStructureInfoKHR()),
        [typeof(PFN_vkCopyAccelerationStructureToMemoryKHR)] = op => LoadCopy<PFN_vkCopyAccelerationStructureToMemoryKHR>().Invoke(default, op, new VkCopyAccelerationStructureToMemoryInfoKHR()),
        [typeof(PFN_vkCopyMemoryToAccelerationStructureKHR)] = op => LoadCopy<PFN_vkCopyMemoryToAccelerationStructureKHR>().Invoke(default, op, new VkCopyMemoryToAccelerationStructureInfoKHR()),
        [typeof(PFN_vkCopyMicromapEXT)] = op => LoadCopy<PFN_vkCopyMicromapEXT>().Invoke(default, op, new VkCopyMicromapInfoEXT()),
        [typeof(PFN_vkCopyMicromapToMemoryEXT)] = op => LoadCopy<PFN_vkCopyMicromapToMemoryEXT>().Invoke(default, op, new VkCopyMicromapToMemoryInfoEXT()),
        [typeof(PFN_vkCopyMemoryToMicromapEXT)] = op => LoadCopy<PFN_vkCopyMemoryToMicromapEXT>().Invoke(default, op, new VkCopyMemoryToMicromapInfoEXT()),
        [typeof(PFN_vkCreateRayTracingPipelinesKHR)] = op => LoadCreatePipelines<PFN_vkCreateRayTracingPipelinesKHR>()
            .Invoke(default, op, default, new VkRayTracingPipelineCreateInfoKHR[1], null, new VkPipeline[1]),
        [typeof(PFN_vkCreateDataGraphPipelinesARM)] = op => LoadCreatePipelines<PFN_vkCreateDataGraphPipelinesARM>()
            .Invoke(default, op, default, new VkDataGraphPipelineCreateInfoARM[1], null, new VkPipeline[1]),
    };

    private static VkDeferredOperationKHR NonNullOperation => Unsafe.BitCast<nint, VkDeferredOperationKHR>(0x1234);

    [TestMethod]
    public void SafeOverloads_AreAllTested()
    {
        var expected = typeof(vulkan).GetNestedTypes()
            .Concat([typeof(vulkan)])
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(method => !method.IsSpecialName)
            .Where(method => method.GetParameters() is var parameters &&
                             parameters.Any(x => x.ParameterType == typeof(VkDeferredOperationKHR)) &&
                             parameters.Any(x => x.ParameterType.IsByRef || x.ParameterType.IsByRefLike))
            .Select(method => method.DeclaringType!.Name)
            .Order(StringComparer.Ordinal)
            .ToList();

        CollectionAssert.AreEqual(expected, SafeOverloads.Keys.Select(x => x.Name).Order(StringComparer.Ordinal).ToList());
    }

    [TestMethod]
    [DynamicData(nameof(SafeOverloadNames))]
    public void SafeOverload_WithDeferredOperation_ThrowsWithoutCallingTheDriver(string name)
    {
        _callCount = 0;

        var exception = Assert.ThrowsExactly<ArgumentException>(() => GetSafeOverload(name)(NonNullOperation));

        Assert.AreEqual("deferredOperation", exception.ParamName);
        if (name == nameof(PFN_vkCreateDataGraphPipelinesARM))
        {
            // Vulkan doesn't support a deferred operation for this command, so the overload with pointers is not a solution
            Assert.Contains("Vulkan requires 'deferredOperation' to be null for vkCreateDataGraphPipelinesARM.", exception.Message);
            Assert.DoesNotContain("pointers", exception.Message);
        }
        else
        {
            Assert.Contains($"{name}.Invoke with pointers", exception.Message);
            Assert.Contains("stays pinned until the operation completes", exception.Message);
        }
        Assert.AreEqual(0, _callCount);
    }

    [TestMethod]
    [DynamicData(nameof(SafeOverloadNames))]
    public void SafeOverload_WithNullDeferredOperation_CallsTheDriver(string name)
    {
        _callCount = 0;
        _lastDeferredOperation = -1;

        Assert.AreEqual(VK_SUCCESS, GetSafeOverload(name)(default));

        Assert.AreEqual(1, _callCount);
        Assert.AreEqual(0, _lastDeferredOperation);
    }

    [TestMethod]
    public void PointerOverload_WithDeferredOperation_CallsTheDriver()
    {
        _callCount = 0;
        _lastDeferredOperation = 0;
        var info = new VkCopyAccelerationStructureInfoKHR();

        Assert.AreEqual(VK_OPERATION_DEFERRED_KHR, LoadCopy<PFN_vkCopyAccelerationStructureKHR>().Invoke(default, NonNullOperation, &info));

        Assert.AreEqual(1, _callCount);
        Assert.AreEqual(0x1234, _lastDeferredOperation);
    }

    private static IEnumerable<object[]> SafeOverloadNames => SafeOverloads.Keys.Select(x => new object[] { x.Name });

    private static Func<VkDeferredOperationKHR, VkResult> GetSafeOverload(string name) => SafeOverloads.Single(x => x.Key.Name == name).Value;

    // The callbacks are using integers for the handles and pointers to share them between the functions
    private static TFunction Load<TFunction>(void* callback) where TFunction : unmanaged => Unsafe.BitCast<nint, TFunction>((nint)callback);

    private static TFunction LoadCopy<TFunction>() where TFunction : unmanaged
        => Load<TFunction>((delegate* unmanaged[Stdcall]<nint, nint, nint, VkResult>)&Copy);

    private static TFunction LoadCreatePipelines<TFunction>() where TFunction : unmanaged
        => Load<TFunction>((delegate* unmanaged[Stdcall]<nint, nint, ulong, uint, nint, nint, nint, VkResult>)&CreatePipelines);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static VkResult BuildAccelerationStructures(nint device, nint deferredOperation, uint infoCount, nint pInfos, nint ppBuildRangeInfos)
        => OnCall(deferredOperation, infoCount == 1 && pInfos != 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static VkResult BuildMicromaps(nint device, nint deferredOperation, uint infoCount, nint pInfos)
        => OnCall(deferredOperation, infoCount == 1 && pInfos != 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static VkResult Copy(nint device, nint deferredOperation, nint pInfo)
        => OnCall(deferredOperation, pInfo != 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static VkResult CreatePipelines(nint device, nint deferredOperation, ulong pipelineCache, uint createInfoCount, nint pCreateInfos, nint pAllocator, nint pPipelines)
        => OnCall(deferredOperation, createInfoCount == 1 && pCreateInfos != 0 && pPipelines != 0);

    private static VkResult OnCall(nint deferredOperation, bool hasExpectedArguments)
    {
        _callCount++;
        _lastDeferredOperation = deferredOperation;
        return !hasExpectedArguments ? VK_ERROR_UNKNOWN : deferredOperation == 0 ? VK_SUCCESS : VK_OPERATION_DEFERRED_KHR;
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.vulkan;

/// <summary>
/// Tests for the 64-bit flags, declared in C with `static const` constants because a C enum is 32-bit.
/// </summary>
[TestClass]
public unsafe partial class VulkanFlags64Tests
{
    [GeneratedRegex(@"^static const (?<type>\w+) (?<name>\w+) = (0x(?<hex>[0-9A-Fa-f]+)|(?<dec>\d+))(ULL)?;$")]
    private static partial Regex RegexDeclaration();

    [TestMethod]
    public void Constants_AreTheOnesOfTheHeader()
    {
        // Declarations copied from vulkan_core.h by the code generator
        using var stream = typeof(VulkanFlags64Tests).Assembly.GetManifestResourceStream("vulkan_core_flags64.txt")!;
        var declarations = new StreamReader(stream).ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // vulkan-headers 1.4.360 has 403 of them
        Assert.IsGreaterThanOrEqualTo(403, declarations.Length);

        var expected = new SortedDictionary<string, (string Type, ulong Value)>(StringComparer.Ordinal);
        foreach (var declaration in declarations)
        {
            var match = RegexDeclaration().Match(declaration);
            Assert.IsTrue(match.Success, declaration);
            var value = match.Groups["hex"].Success
                ? ulong.Parse(match.Groups["hex"].Value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)
                : ulong.Parse(match.Groups["dec"].Value, CultureInfo.InvariantCulture);
            expected.Add(match.Groups["name"].Value, (match.Groups["type"].Value.Replace("FlagBits", "Flags"), value));
        }

        var actual = new SortedDictionary<string, (string Type, ulong Value)>(StringComparer.Ordinal);
        foreach (var field in typeof(vulkan).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.FieldType.IsEnum && field.FieldType.GetEnumUnderlyingType() == typeof(ulong))
            {
                Assert.IsTrue(field.IsLiteral, $"{field.Name} is not a constant");
                Assert.IsTrue(field.FieldType.IsDefined(typeof(FlagsAttribute)), field.FieldType.Name);
                Assert.AreEqual(field.GetRawConstantValue(), Convert.ToUInt64(Enum.Parse(field.FieldType, field.Name)), field.Name);
                actual.Add(field.Name, (field.FieldType.Name, (ulong)field.GetRawConstantValue()!));
            }
        }

        CollectionAssert.AreEqual(expected, actual);
    }

    [TestMethod]
    public void Constants_AreUsableWithoutCasts()
    {
        // They can be combined in a constant, with their value above 32 bits
        const VkAccessFlags2 access = VK_ACCESS_2_SHADER_SAMPLED_READ_BIT | VK_ACCESS_2_SHADER_STORAGE_READ_BIT;

        var barrier = new VkImageMemoryBarrier2
        {
            srcStageMask = VK_PIPELINE_STAGE_2_COPY_BIT | VK_PIPELINE_STAGE_2_BLIT_BIT,
            srcAccessMask = VK_ACCESS_2_TRANSFER_WRITE_BIT,
            dstStageMask = VK_PIPELINE_STAGE_2_FRAGMENT_SHADER_BIT,
            dstAccessMask = access,
        };
        barrier.srcStageMask |= VK_PIPELINE_STAGE_2_CLEAR_BIT;
        Assert.AreEqual(0xD_0000_0000UL, (ulong)barrier.srcStageMask);
        Assert.AreEqual(0x3_0000_0000UL, (ulong)barrier.dstAccessMask);

        // The names of the extensions are aliases, also usable with the alias of the type
        VkAccessFlags2KHR accessKHR = VK_ACCESS_2_SHADER_SAMPLED_READ_BIT_KHR | VK_ACCESS_2_SHADER_STORAGE_READ_BIT_KHR;
        barrier.dstAccessMask = accessKHR;
        Assert.AreEqual(access, barrier.dstAccessMask);
        Assert.IsTrue((accessKHR & VK_ACCESS_2_SHADER_SAMPLED_READ_BIT) != 0);
    }

    [TestMethod]
    public void FormatFeatureFlags2_CanTestABit()
    {
        using var ctx = VulkanDeviceContext.Create();
        RequireVulkan13(ctx.EffectiveApiVersion >= VK_API_VERSION_1_3, "Vulkan 1.3");

        var properties3 = new VkFormatProperties3();
        var properties2 = new VkFormatProperties2 { pNext = &properties3 };
        vkGetPhysicalDeviceFormatProperties2(ctx.PhysicalDevice, VK_FORMAT_R8G8B8A8_UNORM, ref properties2);

        // Mandatory features of this format
        Assert.IsTrue((properties3.optimalTilingFeatures & VK_FORMAT_FEATURE_2_SAMPLED_IMAGE_BIT) != 0);
        Assert.IsTrue(properties3.optimalTilingFeatures.HasFlag(VK_FORMAT_FEATURE_2_COLOR_ATTACHMENT_BIT | VK_FORMAT_FEATURE_2_BLIT_SRC_BIT));
        Assert.IsTrue((properties3.optimalTilingFeatures & VK_FORMAT_FEATURE_2_DEPTH_STENCIL_ATTACHMENT_BIT) == 0);
    }

    [TestMethod]
    public void CmdPipelineBarrier2_SynchronizesTransfers()
    {
        using var ctx = VulkanDeviceContext.Create(enableSynchronization2IfSupported: true);
        RequireVulkan13(ctx.Synchronization2Enabled, "synchronization2");

        const uint pattern = 0xDEADBEEF;
        const ulong size = 1024;
        using var source = ctx.CreateBuffer(size, VK_BUFFER_USAGE_TRANSFER_SRC_BIT | VK_BUFFER_USAGE_TRANSFER_DST_BIT);
        using var destination = ctx.CreateBuffer(size, VK_BUFFER_USAGE_TRANSFER_DST_BIT);

        var cmd = ctx.AllocateCommandBuffer();
        try
        {
            vkBeginCommandBuffer(cmd, new VkCommandBufferBeginInfo { flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT }).VkCheck("vkBeginCommandBuffer");
            vkCmdFillBuffer(cmd, source.Handle, 0, VK_WHOLE_SIZE, pattern);

            var bufferBarrier = new VkBufferMemoryBarrier2
            {
                srcStageMask = VK_PIPELINE_STAGE_2_CLEAR_BIT,
                srcAccessMask = VK_ACCESS_2_TRANSFER_WRITE_BIT,
                dstStageMask = VK_PIPELINE_STAGE_2_COPY_BIT,
                dstAccessMask = VK_ACCESS_2_TRANSFER_READ_BIT,
                srcQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                buffer = source.Handle,
                size = VK_WHOLE_SIZE,
            };
            var dependencyInfo = new VkDependencyInfo { bufferMemoryBarrierCount = 1, pBufferMemoryBarriers = &bufferBarrier };
            vkCmdPipelineBarrier2(cmd, dependencyInfo);

            var copy = new VkBufferCopy { size = size };
            vkCmdCopyBuffer(cmd, source.Handle, destination.Handle, 1, &copy);

            var memoryBarrier = new VkMemoryBarrier2
            {
                srcStageMask = VK_PIPELINE_STAGE_2_COPY_BIT,
                srcAccessMask = VK_ACCESS_2_TRANSFER_WRITE_BIT,
                dstStageMask = VK_PIPELINE_STAGE_2_HOST_BIT,
                dstAccessMask = VK_ACCESS_2_HOST_READ_BIT,
            };
            dependencyInfo = new VkDependencyInfo { memoryBarrierCount = 1, pMemoryBarriers = &memoryBarrier };
            vkCmdPipelineBarrier2(cmd, dependencyInfo);

            vkEndCommandBuffer(cmd).VkCheck("vkEndCommandBuffer");
            ctx.SubmitAndWait(cmd);

            var result = new uint[(int)size / sizeof(uint)];
            destination.ReadData<uint>(result);
            Assert.IsTrue(result.All(x => x == pattern));
        }
        finally
        {
            vkFreeCommandBuffers(ctx.Device, ctx.CommandPool, 1, &cmd);
        }
    }

    private static void RequireVulkan13(bool isSupported, string feature)
    {
        if (!isSupported)
        {
            Assert.IsFalse(TestPlatform.IsAlpineTestEnvironment, $"Expected {feature} to be supported on Alpine Lavapipe.");
            Assert.Inconclusive($"{feature} is not supported by the physical device.");
        }
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Buffers.Binary;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.vulkan;

[TestClass]
public unsafe class VulkanBufferAndImageTests
{
    [TestMethod]
    public void Buffer_MapFlushInvalidate_CopyFillUpdate_RoundTrip_Works()
    {
        // Request COMPUTE | TRANSFER so vkCmdFillBuffer is valid even on strict Vulkan 1.0 queues.
        using var ctx = VulkanDeviceContext.Create(VK_QUEUE_COMPUTE_BIT | VK_QUEUE_TRANSFER_BIT);

        const int totalSize = 4096;
        using var srcBuffer = ctx.CreateBuffer(totalSize, VK_BUFFER_USAGE_TRANSFER_SRC_BIT);
        using var dstBuffer = ctx.CreateBuffer(totalSize, VK_BUFFER_USAGE_TRANSFER_DST_BIT | VK_BUFFER_USAGE_TRANSFER_SRC_BIT);

        // Prepare deterministic source data and zero destination buffer
        var srcBytes = new byte[totalSize];
        for (int i = 0; i < totalSize; i++)
        {
            srcBytes[i] = (byte)((i * 37 + 13) & 0xFF);
        }

        // Write via vkMapMemory + explicit vkFlushMappedMemoryRanges
        void* mappedSrc = null;
        vkMapMemory(ctx.Device, srcBuffer.Memory, 0, VulkanTestHelper.WholeSize, 0, &mappedSrc).VkCheck("vkMapMemory(src)");
        try
        {
            srcBytes.CopyTo(new Span<byte>(mappedSrc, totalSize));

            var flushRange = new VkMappedMemoryRange
            {
                memory = srcBuffer.Memory,
                offset = 0,
                size = VulkanTestHelper.WholeSize,
            };
            ReadOnlySpan<VkMappedMemoryRange> flushRanges = [flushRange];
            vkFlushMappedMemoryRanges(ctx.Device, flushRanges).VkCheck("vkFlushMappedMemoryRanges");
        }
        finally
        {
            vkUnmapMemory(ctx.Device, srcBuffer.Memory);
        }

        var zeros = new byte[totalSize];
        dstBuffer.WriteData<byte>(zeros);

        // Inline update payload (64 bytes, 4-byte aligned size & offset)
        var updatePayload = new byte[64];
        for (int i = 0; i < updatePayload.Length; i++)
        {
            updatePayload[i] = (byte)(0xA0 + (i & 0x1F));
        }

        const uint fillPattern = 0xCAFEBABEu;
        var cmd = ctx.AllocateCommandBuffer();
        try
        {
            var beginInfo = new VkCommandBufferBeginInfo
            {
                flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT,
            };
            vkBeginCommandBuffer(cmd, beginInfo).VkCheck("vkBeginCommandBuffer");

            // 1. Copy [0..2048) from src -> dst
            ReadOnlySpan<VkBufferCopy> copyRegion1 =
            [
                new VkBufferCopy { srcOffset = 0, dstOffset = 0, size = 2048 },
            ];
            vkCmdCopyBuffer(cmd, srcBuffer.Handle, dstBuffer.Handle, copyRegion1);

            // 2. Fill [2048..3072) with 0xCAFEBABE
            vkCmdFillBuffer(cmd, dstBuffer.Handle, 2048, 1024, fillPattern);

            // 3. Inline update [3072..3136) with 64-byte payload
            fixed (byte* pUpdate = updatePayload)
            {
                vkCmdUpdateBuffer(cmd, dstBuffer.Handle, 3072, (nuint)updatePayload.Length, pUpdate);
            }

            // 4. Copy [3136..4096) from src -> dst
            ReadOnlySpan<VkBufferCopy> copyRegion2 =
            [
                new VkBufferCopy { srcOffset = 3136, dstOffset = 3136, size = 4096 - 3136 },
            ];
            vkCmdCopyBuffer(cmd, srcBuffer.Handle, dstBuffer.Handle, copyRegion2);

            // Barrier making transfer writes visible to host reads
            var barrier = new VkMemoryBarrier
            {
                srcAccessMask = VK_ACCESS_TRANSFER_WRITE_BIT,
                dstAccessMask = VK_ACCESS_HOST_READ_BIT,
            };
            vkCmdPipelineBarrier(
                cmd,
                VK_PIPELINE_STAGE_TRANSFER_BIT,
                VK_PIPELINE_STAGE_HOST_BIT,
                default,
                [barrier],
                ReadOnlySpan<VkBufferMemoryBarrier>.Empty,
                ReadOnlySpan<VkImageMemoryBarrier>.Empty);

            vkEndCommandBuffer(cmd).VkCheck("vkEndCommandBuffer");

            ctx.SubmitAndWait(cmd);

            // Read back via vkMapMemory + explicit vkInvalidateMappedMemoryRanges
            var actualBytes = new byte[totalSize];
            void* mappedDst = null;
            vkMapMemory(ctx.Device, dstBuffer.Memory, 0, VulkanTestHelper.WholeSize, 0, &mappedDst).VkCheck("vkMapMemory(dst)");
            try
            {
                var invalidateRange = new VkMappedMemoryRange
                {
                    memory = dstBuffer.Memory,
                    offset = 0,
                    size = VulkanTestHelper.WholeSize,
                };
                ReadOnlySpan<VkMappedMemoryRange> invRanges = [invalidateRange];
                vkInvalidateMappedMemoryRanges(ctx.Device, invRanges).VkCheck("vkInvalidateMappedMemoryRanges");

                new ReadOnlySpan<byte>(mappedDst, totalSize).CopyTo(actualBytes);
            }
            finally
            {
                vkUnmapMemory(ctx.Device, dstBuffer.Memory);
            }

            // Build exact expected buffer and assert byte-for-byte
            var expectedBytes = new byte[totalSize];
            Array.Copy(srcBytes, 0, expectedBytes, 0, 2048);
            for (int offset = 2048; offset < 3072; offset += 4)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(expectedBytes.AsSpan(offset, 4), fillPattern);
            }

            Array.Copy(updatePayload, 0, expectedBytes, 3072, updatePayload.Length);
            Array.Copy(srcBytes, 3136, expectedBytes, 3136, 4096 - 3136);

            for (int i = 0; i < totalSize; i++)
            {
                if (expectedBytes[i] != actualBytes[i])
                {
                    Assert.Fail($"Buffer mismatch at byte {i}: expected 0x{expectedBytes[i]:X2}, got 0x{actualBytes[i]:X2}.");
                }
            }

            // Verify command buffer and command pool reset work cleanly
            vkResetCommandBuffer(cmd, default).VkCheck("vkResetCommandBuffer");
            vkResetCommandPool(ctx.Device, ctx.CommandPool, default).VkCheck("vkResetCommandPool");
        }
        finally
        {
            vkDeviceWaitIdle(ctx.Device);
            vkFreeCommandBuffers(ctx.Device, ctx.CommandPool, 1, &cmd);
        }
    }

    [TestMethod]
    public void Buffer_NonCoherentOrAlignedFlushInvalidate_Works()
    {
        using var ctx = VulkanDeviceContext.Create(VK_QUEUE_COMPUTE_BIT | VK_QUEUE_TRANSFER_BIT);

        nuint atomSize = Math.Max((nuint)1, (nuint)ctx.Properties.limits.nonCoherentAtomSize);
        nuint payloadSize = VulkanTestHelper.AlignUp(512, atomSize);

        // Prefer a genuine non-coherent HOST_VISIBLE memory type if the device exposes one.
        bool hasNonCoherent = VulkanTestHelper.TryFindMemoryTypeIndex(
            ctx.MemoryProperties,
            uint.MaxValue,
            VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT,
            out _,
            forbiddenFlags: VK_MEMORY_PROPERTY_HOST_COHERENT_BIT);

        using var srcBuffer = hasNonCoherent
            ? ctx.CreateBuffer(payloadSize, VK_BUFFER_USAGE_TRANSFER_SRC_BIT, VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT, VK_MEMORY_PROPERTY_HOST_COHERENT_BIT)
            : ctx.CreateBuffer(payloadSize, VK_BUFFER_USAGE_TRANSFER_SRC_BIT, VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT);

        using var dstBuffer = hasNonCoherent
            ? ctx.CreateBuffer(payloadSize, VK_BUFFER_USAGE_TRANSFER_DST_BIT, VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT, VK_MEMORY_PROPERTY_HOST_COHERENT_BIT)
            : ctx.CreateBuffer(payloadSize, VK_BUFFER_USAGE_TRANSFER_DST_BIT, VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT);

        var expected = new byte[(int)payloadSize];
        for (int i = 0; i < expected.Length; i++)
        {
            expected[i] = (byte)((i * 73 + 5) & 0xFF);
        }

        // WriteData automatically flushes when !IsHostCoherent
        srcBuffer.WriteData<byte>(expected);
        dstBuffer.WriteData<byte>(new byte[(int)payloadSize]);

        var cmd = ctx.AllocateCommandBuffer();
        try
        {
            var beginInfo = new VkCommandBufferBeginInfo
            {
                flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT,
            };
            vkBeginCommandBuffer(cmd, beginInfo).VkCheck();
            vkCmdCopyBuffer(cmd, srcBuffer.Handle, dstBuffer.Handle, [new VkBufferCopy { srcOffset = 0, dstOffset = 0, size = payloadSize }]);
            var barrier = new VkMemoryBarrier
            {
                srcAccessMask = VK_ACCESS_TRANSFER_WRITE_BIT,
                dstAccessMask = VK_ACCESS_HOST_READ_BIT,
            };
            vkCmdPipelineBarrier(
                cmd,
                VK_PIPELINE_STAGE_TRANSFER_BIT,
                VK_PIPELINE_STAGE_HOST_BIT,
                default,
                [barrier],
                ReadOnlySpan<VkBufferMemoryBarrier>.Empty,
                ReadOnlySpan<VkImageMemoryBarrier>.Empty);
            vkEndCommandBuffer(cmd).VkCheck();

            ctx.SubmitAndWait(cmd);

            // ReadData automatically invalidates when !IsHostCoherent
            var actual = new byte[(int)payloadSize];
            dstBuffer.ReadData<byte>(actual);
            CollectionAssert.AreEqual(expected, actual);

            // Also verify bounds check on VulkanBuffer helpers
            Assert.Throws<ArgumentOutOfRangeException>(() => dstBuffer.ReadData<byte>(new byte[(int)payloadSize + 1]));
            Assert.Throws<ArgumentOutOfRangeException>(() => srcBuffer.WriteData<byte>(new byte[(int)payloadSize + 1]));
        }
        finally
        {
            vkDeviceWaitIdle(ctx.Device);
            vkFreeCommandBuffers(ctx.Device, ctx.CommandPool, 1, &cmd);
        }
    }

    [TestMethod]
    public void Image2D_View_Sampler_And_BufferImageRoundTrip_Works()
    {
        using var ctx = VulkanDeviceContext.Create(VK_QUEUE_COMPUTE_BIT | VK_QUEUE_TRANSFER_BIT);

        const uint width = 64;
        const uint height = 64;
        const int byteSize = (int)(width * height * 4);

        var expectedPixels = new byte[byteSize];
        for (uint y = 0; y < height; y++)
        {
            for (uint x = 0; x < width; x++)
            {
                int idx = (int)((y * width + x) * 4);
                expectedPixels[idx + 0] = (byte)((x * 4) & 0xFF);
                expectedPixels[idx + 1] = (byte)((y * 4) & 0xFF);
                expectedPixels[idx + 2] = (byte)(((x ^ y) * 4) & 0xFF);
                expectedPixels[idx + 3] = 0xFF;
            }
        }

        using var stagingSrc = ctx.CreateBuffer((nuint)byteSize, VK_BUFFER_USAGE_TRANSFER_SRC_BIT);
        using var stagingDst = ctx.CreateBuffer((nuint)byteSize, VK_BUFFER_USAGE_TRANSFER_DST_BIT);
        stagingSrc.WriteData<byte>(expectedPixels);
        stagingDst.WriteData<byte>(new byte[byteSize]);

        var imageInfo = new VkImageCreateInfo
        {
            imageType = VK_IMAGE_TYPE_2D,
            format = VK_FORMAT_R8G8B8A8_UNORM,
            extent = new VkExtent3D(width, height, 1),
            mipLevels = 1,
            arrayLayers = 1,
            samples = VK_SAMPLE_COUNT_1_BIT,
            tiling = VK_IMAGE_TILING_OPTIMAL,
            usage = VK_IMAGE_USAGE_TRANSFER_SRC_BIT | VK_IMAGE_USAGE_TRANSFER_DST_BIT | VK_IMAGE_USAGE_SAMPLED_BIT,
            sharingMode = VK_SHARING_MODE_EXCLUSIVE,
            initialLayout = VK_IMAGE_LAYOUT_UNDEFINED,
        };

        vkCreateImage(ctx.Device, imageInfo, null, out var image).VkCheck("vkCreateImage");
        VkDeviceMemory imageMemory = default;
        VkImageView imageView = default;
        VkSampler sampler = default;
        VkCommandBuffer cmd = default;

        try
        {
            cmd = ctx.AllocateCommandBuffer();

            vkGetImageMemoryRequirements(ctx.Device, image, out var memReq);
            Assert.IsTrue((nuint)memReq.size >= (nuint)byteSize);

            if (!VulkanTestHelper.TryFindMemoryTypeIndex(
                    ctx.MemoryProperties,
                    memReq.memoryTypeBits,
                    VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT,
                    out var memTypeIndex))
            {
                memTypeIndex = VulkanTestHelper.FindMemoryTypeIndex(ctx.MemoryProperties, memReq.memoryTypeBits, default);
            }

            var allocInfo = new VkMemoryAllocateInfo
            {
                allocationSize = memReq.size,
                memoryTypeIndex = memTypeIndex,
            };
            vkAllocateMemory(ctx.Device, allocInfo, null, out var createdImageMemory).VkCheck("vkAllocateMemory(image)");
            imageMemory = createdImageMemory;
            vkBindImageMemory(ctx.Device, image, imageMemory, 0).VkCheck("vkBindImageMemory");

            var subresourceRange = new VkImageSubresourceRange
            {
                aspectMask = VK_IMAGE_ASPECT_COLOR_BIT,
                baseMipLevel = 0,
                levelCount = 1,
                baseArrayLayer = 0,
                layerCount = 1,
            };

            var viewInfo = new VkImageViewCreateInfo
            {
                image = image,
                viewType = VK_IMAGE_VIEW_TYPE_2D,
                format = VK_FORMAT_R8G8B8A8_UNORM,
                components = new VkComponentMapping
                {
                    r = VK_COMPONENT_SWIZZLE_IDENTITY,
                    g = VK_COMPONENT_SWIZZLE_IDENTITY,
                    b = VK_COMPONENT_SWIZZLE_IDENTITY,
                    a = VK_COMPONENT_SWIZZLE_IDENTITY,
                },
                subresourceRange = subresourceRange,
            };
            vkCreateImageView(ctx.Device, viewInfo, null, out var createdImageView).VkCheck("vkCreateImageView");
            imageView = createdImageView;
            Assert.AreNotEqual(default(VkImageView), imageView);

            var samplerInfo = new VkSamplerCreateInfo
            {
                magFilter = VK_FILTER_LINEAR,
                minFilter = VK_FILTER_LINEAR,
                mipmapMode = VK_SAMPLER_MIPMAP_MODE_LINEAR,
                addressModeU = VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE,
                addressModeV = VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE,
                addressModeW = VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE,
                anisotropyEnable = false,
                maxAnisotropy = 1.0f,
                compareEnable = false,
                compareOp = VK_COMPARE_OP_ALWAYS,
                minLod = 0.0f,
                maxLod = 1.0f,
                borderColor = VK_BORDER_COLOR_INT_OPAQUE_BLACK,
                unnormalizedCoordinates = false,
            };
            vkCreateSampler(ctx.Device, samplerInfo, null, out var createdSampler).VkCheck("vkCreateSampler");
            sampler = createdSampler;
            Assert.AreNotEqual(default(VkSampler), sampler);

            var copyRegion = new VkBufferImageCopy
            {
                bufferOffset = 0,
                bufferRowLength = 0,
                bufferImageHeight = 0,
                imageSubresource = new VkImageSubresourceLayers
                {
                    aspectMask = VK_IMAGE_ASPECT_COLOR_BIT,
                    mipLevel = 0,
                    baseArrayLayer = 0,
                    layerCount = 1,
                },
                imageOffset = new VkOffset3D(0, 0, 0),
                imageExtent = new VkExtent3D(width, height, 1),
            };

            var beginInfo = new VkCommandBufferBeginInfo
            {
                flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT,
            };
            vkBeginCommandBuffer(cmd, beginInfo).VkCheck("vkBeginCommandBuffer");

            // 1. Transition UNDEFINED -> TRANSFER_DST_OPTIMAL
            var toTransferDst = new VkImageMemoryBarrier
            {
                srcAccessMask = default,
                dstAccessMask = VK_ACCESS_TRANSFER_WRITE_BIT,
                oldLayout = VK_IMAGE_LAYOUT_UNDEFINED,
                newLayout = VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
                srcQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                image = image,
                subresourceRange = subresourceRange,
            };
            vkCmdPipelineBarrier(
                cmd,
                VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT,
                VK_PIPELINE_STAGE_TRANSFER_BIT,
                default,
                ReadOnlySpan<VkMemoryBarrier>.Empty,
                ReadOnlySpan<VkBufferMemoryBarrier>.Empty,
                [toTransferDst]);

            // 2. Copy staging src buffer -> 2D image
            vkCmdCopyBufferToImage(cmd, stagingSrc.Handle, image, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, [copyRegion]);

            // 3. Transition TRANSFER_DST_OPTIMAL -> TRANSFER_SRC_OPTIMAL
            var toTransferSrc = new VkImageMemoryBarrier
            {
                srcAccessMask = VK_ACCESS_TRANSFER_WRITE_BIT,
                dstAccessMask = VK_ACCESS_TRANSFER_READ_BIT,
                oldLayout = VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
                newLayout = VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
                srcQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                image = image,
                subresourceRange = subresourceRange,
            };
            vkCmdPipelineBarrier(
                cmd,
                VK_PIPELINE_STAGE_TRANSFER_BIT,
                VK_PIPELINE_STAGE_TRANSFER_BIT,
                default,
                ReadOnlySpan<VkMemoryBarrier>.Empty,
                ReadOnlySpan<VkBufferMemoryBarrier>.Empty,
                [toTransferSrc]);

            // 4. Copy 2D image -> staging dst buffer
            vkCmdCopyImageToBuffer(cmd, image, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, stagingDst.Handle, [copyRegion]);

            // 5. Transition TRANSFER_SRC_OPTIMAL -> SHADER_READ_ONLY_OPTIMAL + host-read memory barrier
            var toShaderRead = new VkImageMemoryBarrier
            {
                srcAccessMask = VK_ACCESS_TRANSFER_READ_BIT,
                dstAccessMask = VK_ACCESS_SHADER_READ_BIT,
                oldLayout = VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
                newLayout = VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                srcQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                image = image,
                subresourceRange = subresourceRange,
            };
            var hostReadBarrier = new VkMemoryBarrier
            {
                srcAccessMask = VK_ACCESS_TRANSFER_WRITE_BIT,
                dstAccessMask = VK_ACCESS_HOST_READ_BIT,
            };
            vkCmdPipelineBarrier(
                cmd,
                VK_PIPELINE_STAGE_TRANSFER_BIT,
                VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT | VK_PIPELINE_STAGE_HOST_BIT,
                default,
                [hostReadBarrier],
                ReadOnlySpan<VkBufferMemoryBarrier>.Empty,
                [toShaderRead]);

            vkEndCommandBuffer(cmd).VkCheck("vkEndCommandBuffer");

            ctx.SubmitAndWait(cmd);

            var actualPixels = new byte[byteSize];
            stagingDst.ReadData<byte>(actualPixels);

            for (int i = 0; i < byteSize; i++)
            {
                if (expectedPixels[i] != actualPixels[i])
                {
                    int pixel = i / 4;
                    Assert.Fail($"Pixel mismatch at ({pixel % width}, {pixel / width}) channel {i % 4}: expected 0x{expectedPixels[i]:X2}, got 0x{actualPixels[i]:X2}.");
                }
            }
        }
        finally
        {
            vkDeviceWaitIdle(ctx.Device);
            if (cmd != default)
            {
                vkFreeCommandBuffers(ctx.Device, ctx.CommandPool, 1, &cmd);
            }

            if (sampler != default)
            {
                vkDestroySampler(ctx.Device, sampler, null);
            }

            if (imageView != default)
            {
                vkDestroyImageView(ctx.Device, imageView, null);
            }

            vkDestroyImage(ctx.Device, image, null);
            if (imageMemory != default)
            {
                vkFreeMemory(ctx.Device, imageMemory, null);
            }
        }
    }

    [TestMethod]
    public void CmdSetBlendConstants_PointerAndFixedArrayOverloads_WorkOnGraphicsQueue()
    {
        // Regression test for C array parameter ABI (`const float blendConstants[4]` -> `float*`, not by-value FixedArray4<float>)
        using var ctx = VulkanDeviceContext.Create(VK_QUEUE_GRAPHICS_BIT);

        var pfnSetBlend = vkGetDeviceProcAddr<PFN_vkCmdSetBlendConstants>(ctx.Device);
        Assert.IsFalse(pfnSetBlend.IsNull);

        var cmd = ctx.AllocateCommandBuffer();
        try
        {
            var beginInfo = new VkCommandBufferBeginInfo
            {
                flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT,
            };
            vkBeginCommandBuffer(cmd, beginInfo).VkCheck();

            // 1. Direct pointer overload
            float* rawConstants = stackalloc float[4] { 0.1f, 0.2f, 0.3f, 1.0f };
            vkCmdSetBlendConstants(cmd, rawConstants);

            // 2. Source-compatible `in FixedArray4<float>` overload (pins and passes pointer)
            FixedArray4<float> fixedConstants = default;
            fixedConstants[0] = 0.25f;
            fixedConstants[1] = 0.50f;
            fixedConstants[2] = 0.75f;
            fixedConstants[3] = 1.00f;
            vkCmdSetBlendConstants(cmd, in fixedConstants);

            // 3. Loaded PFN_vkCmdSetBlendConstants pointer overload
            pfnSetBlend.Invoke(cmd, rawConstants);

            vkEndCommandBuffer(cmd).VkCheck();

            ctx.SubmitAndWait(cmd);
        }
        finally
        {
            vkDeviceWaitIdle(ctx.Device);
            vkFreeCommandBuffers(ctx.Device, ctx.CommandPool, 1, &cmd);
        }
    }
}

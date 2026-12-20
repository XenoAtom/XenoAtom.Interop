// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.vulkan;

[TestClass]
public unsafe class VulkanComputeTests
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PushConstants
    {
        public uint Multiplier;
        public uint Offset;
    }

    // Minimal valid SPIR-V 1.0 binary (276 uint32 words, 1104 bytes), verified with `spirv-val --target-env vulkan1.0`.
    // Compiled from GLSL 450 (`glslc --target-env=vulkan1.0 -O`):
    //
    //   #version 450
    //   layout(local_size_x = 16, local_size_y = 1, local_size_z = 1) in;
    //   layout(push_constant) uniform PushConstants { uint multiplier; uint offset; } pc;
    //   layout(std430, set = 0, binding = 0) readonly  buffer InputBuffer  { uint data[]; } srcBuf;
    //   layout(std430, set = 0, binding = 1) writeonly buffer OutputBuffer { uint data[]; } dstBuf;
    //   void main() {
    //       uint idx = gl_GlobalInvocationID.x;
    //       dstBuf.data[idx] = srcBuf.data[idx] * pc.multiplier + idx + pc.offset;
    //   }
    private static readonly uint[] ComputeShaderSpv =
    [
        0x07230203, 0x00010000, 0x000D000B, 0x00000030, 0x00000000, 0x00020011, 0x00000001, 0x0006000B,
        0x00000001, 0x4C534C47, 0x6474732E, 0x3035342E, 0x00000000, 0x0003000E, 0x00000000, 0x00000001,
        0x0006000F, 0x00000005, 0x00000004, 0x6E69616D, 0x00000000, 0x0000000B, 0x00060010, 0x00000004,
        0x00000011, 0x00000010, 0x00000001, 0x00000001, 0x00040047, 0x0000000B, 0x0000000B, 0x0000001C,
        0x00040047, 0x00000010, 0x00000006, 0x00000004, 0x00030047, 0x00000011, 0x00000003, 0x00040048,
        0x00000011, 0x00000000, 0x00000019, 0x00050048, 0x00000011, 0x00000000, 0x00000023, 0x00000000,
        0x00030047, 0x00000013, 0x00000019, 0x00040047, 0x00000013, 0x00000021, 0x00000001, 0x00040047,
        0x00000013, 0x00000022, 0x00000000, 0x00040047, 0x00000017, 0x00000006, 0x00000004, 0x00030047,
        0x00000018, 0x00000003, 0x00040048, 0x00000018, 0x00000000, 0x00000018, 0x00050048, 0x00000018,
        0x00000000, 0x00000023, 0x00000000, 0x00030047, 0x0000001A, 0x00000018, 0x00040047, 0x0000001A,
        0x00000021, 0x00000000, 0x00040047, 0x0000001A, 0x00000022, 0x00000000, 0x00030047, 0x0000001F,
        0x00000002, 0x00050048, 0x0000001F, 0x00000000, 0x00000023, 0x00000000, 0x00050048, 0x0000001F,
        0x00000001, 0x00000023, 0x00000004, 0x00040047, 0x0000002F, 0x0000000B, 0x00000019, 0x00020013,
        0x00000002, 0x00030021, 0x00000003, 0x00000002, 0x00040015, 0x00000006, 0x00000020, 0x00000000,
        0x00040017, 0x00000009, 0x00000006, 0x00000003, 0x00040020, 0x0000000A, 0x00000001, 0x00000009,
        0x0004003B, 0x0000000A, 0x0000000B, 0x00000001, 0x0004002B, 0x00000006, 0x0000000C, 0x00000000,
        0x00040020, 0x0000000D, 0x00000001, 0x00000006, 0x0003001D, 0x00000010, 0x00000006, 0x0003001E,
        0x00000011, 0x00000010, 0x00040020, 0x00000012, 0x00000002, 0x00000011, 0x0004003B, 0x00000012,
        0x00000013, 0x00000002, 0x00040015, 0x00000014, 0x00000020, 0x00000001, 0x0004002B, 0x00000014,
        0x00000015, 0x00000000, 0x0003001D, 0x00000017, 0x00000006, 0x0003001E, 0x00000018, 0x00000017,
        0x00040020, 0x00000019, 0x00000002, 0x00000018, 0x0004003B, 0x00000019, 0x0000001A, 0x00000002,
        0x00040020, 0x0000001C, 0x00000002, 0x00000006, 0x0004001E, 0x0000001F, 0x00000006, 0x00000006,
        0x00040020, 0x00000020, 0x00000009, 0x0000001F, 0x0004003B, 0x00000020, 0x00000021, 0x00000009,
        0x00040020, 0x00000022, 0x00000009, 0x00000006, 0x0004002B, 0x00000014, 0x00000028, 0x00000001,
        0x0004002B, 0x00000006, 0x0000002D, 0x00000010, 0x0004002B, 0x00000006, 0x0000002E, 0x00000001,
        0x0006002C, 0x00000009, 0x0000002F, 0x0000002D, 0x0000002E, 0x0000002E, 0x00050036, 0x00000002,
        0x00000004, 0x00000000, 0x00000003, 0x000200F8, 0x00000005, 0x00050041, 0x0000000D, 0x0000000E,
        0x0000000B, 0x0000000C, 0x0004003D, 0x00000006, 0x0000000F, 0x0000000E, 0x00060041, 0x0000001C,
        0x0000001D, 0x0000001A, 0x00000015, 0x0000000F, 0x0004003D, 0x00000006, 0x0000001E, 0x0000001D,
        0x00050041, 0x00000022, 0x00000023, 0x00000021, 0x00000015, 0x0004003D, 0x00000006, 0x00000024,
        0x00000023, 0x00050084, 0x00000006, 0x00000025, 0x0000001E, 0x00000024, 0x00050080, 0x00000006,
        0x00000027, 0x00000025, 0x0000000F, 0x00050041, 0x00000022, 0x00000029, 0x00000021, 0x00000028,
        0x0004003D, 0x00000006, 0x0000002A, 0x00000029, 0x00050080, 0x00000006, 0x0000002B, 0x00000027,
        0x0000002A, 0x00060041, 0x0000001C, 0x0000002C, 0x00000013, 0x00000015, 0x0000000F, 0x0003003E,
        0x0000002C, 0x0000002B, 0x000100FD, 0x00010038,
    ];

    [TestMethod]
    public void ComputeShader_StorageBuffers_And_PushConstants_ComputesExactResults()
    {
        using var ctx = VulkanDeviceContext.Create(VK_QUEUE_COMPUTE_BIT);

        const uint elementCount = 256; // 16 workgroups * 16 threads/workgroup
        const nuint bufferBytes = elementCount * sizeof(uint);

        using var srcBuffer = ctx.CreateBuffer(bufferBytes, VK_BUFFER_USAGE_STORAGE_BUFFER_BIT);
        using var dstBuffer = ctx.CreateBuffer(bufferBytes, VK_BUFFER_USAGE_STORAGE_BUFFER_BIT);

        var inputData = new uint[elementCount];
        for (uint i = 0; i < elementCount; i++)
        {
            inputData[i] = i * 17u + 3u;
        }

        srcBuffer.WriteData<uint>(inputData);
        dstBuffer.WriteData<uint>(new uint[elementCount]);

        VkShaderModule shaderModule = default;
        VkDescriptorSetLayout descriptorSetLayout = default;
        VkPipelineLayout pipelineLayout = default;
        VkPipelineCache pipelineCache = default;
        VkPipeline pipeline = default;
        VkDescriptorPool descriptorPool = default;
        VkCommandBuffer cmd = default;

        try
        {
            cmd = ctx.AllocateCommandBuffer();

            // 1. Create shader module from embedded SPIR-V binary
            fixed (uint* pCode = ComputeShaderSpv)
            {
                var shaderInfo = new VkShaderModuleCreateInfo
                {
                    codeSize = (nuint)(ComputeShaderSpv.Length * sizeof(uint)),
                    pCode = pCode,
                };
                vkCreateShaderModule(ctx.Device, shaderInfo, null, out var createdShaderModule).VkCheck("vkCreateShaderModule");
                shaderModule = createdShaderModule;
                Assert.AreNotEqual(default(VkShaderModule), shaderModule);
            }

            // 2. Create descriptor set layout (binding 0: input SSBO, binding 1: output SSBO)
            var bindings = stackalloc VkDescriptorSetLayoutBinding[2];
            bindings[0] = new VkDescriptorSetLayoutBinding
            {
                binding = 0,
                descriptorType = VK_DESCRIPTOR_TYPE_STORAGE_BUFFER,
                descriptorCount = 1,
                stageFlags = VK_SHADER_STAGE_COMPUTE_BIT,
            };
            bindings[1] = new VkDescriptorSetLayoutBinding
            {
                binding = 1,
                descriptorType = VK_DESCRIPTOR_TYPE_STORAGE_BUFFER,
                descriptorCount = 1,
                stageFlags = VK_SHADER_STAGE_COMPUTE_BIT,
            };

            var setLayoutInfo = new VkDescriptorSetLayoutCreateInfo
            {
                bindingCount = 2,
                pBindings = bindings,
            };
            vkCreateDescriptorSetLayout(ctx.Device, setLayoutInfo, null, out var createdSetLayout).VkCheck("vkCreateDescriptorSetLayout");
            descriptorSetLayout = createdSetLayout;

            // 3. Create pipeline layout with 8-byte push constant range
            var pushRange = new VkPushConstantRange
            {
                stageFlags = VK_SHADER_STAGE_COMPUTE_BIT,
                offset = 0,
                size = (uint)sizeof(PushConstants),
            };
            var pipelineLayoutInfo = new VkPipelineLayoutCreateInfo
            {
                setLayoutCount = 1,
                pSetLayouts = &descriptorSetLayout,
                pushConstantRangeCount = 1,
                pPushConstantRanges = &pushRange,
            };
            vkCreatePipelineLayout(ctx.Device, pipelineLayoutInfo, null, out var createdPipelineLayout).VkCheck("vkCreatePipelineLayout");
            pipelineLayout = createdPipelineLayout;

            // 4. Create pipeline cache & compute pipeline
            var cacheInfo = new VkPipelineCacheCreateInfo();
            VkPipelineCache createdPipelineCache = default;
            vkCreatePipelineCache(ctx.Device, &cacheInfo, null, &createdPipelineCache).VkCheck("vkCreatePipelineCache");
            pipelineCache = createdPipelineCache;

            ReadOnlySpan<byte> entryPointName = "main"u8;
            fixed (byte* pEntryPoint = entryPointName)
            {
                var computePipelineInfo = new VkComputePipelineCreateInfo
                {
                    stage = new VkPipelineShaderStageCreateInfo
                    {
                        stage = VK_SHADER_STAGE_COMPUTE_BIT,
                        module = shaderModule,
                        pName = pEntryPoint,
                    },
                    layout = pipelineLayout,
                    basePipelineIndex = -1,
                };

                VkPipeline createdPipeline = default;
                vkCreateComputePipelines(ctx.Device, pipelineCache, 1, &computePipelineInfo, null, &createdPipeline)
                    .VkCheck("vkCreateComputePipelines");
                pipeline = createdPipeline;
                Assert.AreNotEqual(default(VkPipeline), pipeline);
            }

            // Query pipeline cache size (must succeed even if 0 or >0)
            nuint cacheSize = 0;
            vkGetPipelineCacheData(ctx.Device, pipelineCache, &cacheSize, null).VkCheck("vkGetPipelineCacheData(size)");
            if (cacheSize > 0)
            {
                var cacheBytes = new byte[cacheSize];
                fixed (byte* pCache = cacheBytes)
                {
                    vkGetPipelineCacheData(ctx.Device, pipelineCache, &cacheSize, pCache).VkCheck("vkGetPipelineCacheData(data)");
                }
            }

            // 5. Create descriptor pool, allocate descriptor set, bind src/dst buffers
            var poolSize = new VkDescriptorPoolSize
            {
                type = VK_DESCRIPTOR_TYPE_STORAGE_BUFFER,
                descriptorCount = 2,
            };
            var poolInfo = new VkDescriptorPoolCreateInfo
            {
                maxSets = 1,
                poolSizeCount = 1,
                pPoolSizes = &poolSize,
            };
            vkCreateDescriptorPool(ctx.Device, poolInfo, null, out var createdDescriptorPool).VkCheck("vkCreateDescriptorPool");
            descriptorPool = createdDescriptorPool;

            var setAllocInfo = new VkDescriptorSetAllocateInfo
            {
                descriptorPool = descriptorPool,
                descriptorSetCount = 1,
                pSetLayouts = &descriptorSetLayout,
            };
            VkDescriptorSet descriptorSet = default;
            vkAllocateDescriptorSets(ctx.Device, setAllocInfo, &descriptorSet).VkCheck("vkAllocateDescriptorSets");

            var srcBufInfo = new VkDescriptorBufferInfo
            {
                buffer = srcBuffer.Handle,
                offset = 0,
                range = bufferBytes,
            };
            var dstBufInfo = new VkDescriptorBufferInfo
            {
                buffer = dstBuffer.Handle,
                offset = 0,
                range = bufferBytes,
            };

            ReadOnlySpan<VkWriteDescriptorSet> writes =
            [
                new VkWriteDescriptorSet
                {
                    dstSet = descriptorSet,
                    dstBinding = 0,
                    dstArrayElement = 0,
                    descriptorCount = 1,
                    descriptorType = VK_DESCRIPTOR_TYPE_STORAGE_BUFFER,
                    pBufferInfo = &srcBufInfo,
                },
                new VkWriteDescriptorSet
                {
                    dstSet = descriptorSet,
                    dstBinding = 1,
                    dstArrayElement = 0,
                    descriptorCount = 1,
                    descriptorType = VK_DESCRIPTOR_TYPE_STORAGE_BUFFER,
                    pBufferInfo = &dstBufInfo,
                },
            ];
            vkUpdateDescriptorSets(ctx.Device, writes, ReadOnlySpan<VkCopyDescriptorSet>.Empty);

            // 6. Dispatch pass 1: dst[i] = src[i] * 3 + i + 7
            RunAndVerifyComputePass(ctx, cmd, pipeline, pipelineLayout, descriptorSet, inputData, dstBuffer, multiplier: 3u, offset: 7u);

            // 7. Dispatch pass 2 with new push constants: dst[i] = src[i] * 5 + i + 100
            vkResetCommandBuffer(cmd, default).VkCheck("vkResetCommandBuffer");
            RunAndVerifyComputePass(ctx, cmd, pipeline, pipelineLayout, descriptorSet, inputData, dstBuffer, multiplier: 5u, offset: 100u);
        }
        finally
        {
            vkDeviceWaitIdle(ctx.Device);
            if (cmd != default)
            {
                vkFreeCommandBuffers(ctx.Device, ctx.CommandPool, 1, &cmd);
            }

            if (descriptorPool != default)
            {
                vkDestroyDescriptorPool(ctx.Device, descriptorPool, null);
            }

            if (pipeline != default)
            {
                vkDestroyPipeline(ctx.Device, pipeline, null);
            }

            if (pipelineCache != default)
            {
                vkDestroyPipelineCache(ctx.Device, pipelineCache, null);
            }

            if (pipelineLayout != default)
            {
                vkDestroyPipelineLayout(ctx.Device, pipelineLayout, null);
            }

            if (descriptorSetLayout != default)
            {
                vkDestroyDescriptorSetLayout(ctx.Device, descriptorSetLayout, null);
            }

            if (shaderModule != default)
            {
                vkDestroyShaderModule(ctx.Device, shaderModule, null);
            }
        }
    }

    private static void RunAndVerifyComputePass(
        VulkanDeviceContext ctx,
        VkCommandBuffer cmd,
        VkPipeline pipeline,
        VkPipelineLayout pipelineLayout,
        VkDescriptorSet descriptorSet,
        uint[] inputData,
        VulkanBuffer dstBuffer,
        uint multiplier,
        uint offset)
    {
        var pushConstants = new PushConstants
        {
            Multiplier = multiplier,
            Offset = offset,
        };

        var beginInfo = new VkCommandBufferBeginInfo
        {
            flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT,
        };
        vkBeginCommandBuffer(cmd, beginInfo).VkCheck("vkBeginCommandBuffer");

        vkCmdBindPipeline(cmd, VK_PIPELINE_BIND_POINT_COMPUTE, pipeline);
        vkCmdBindDescriptorSets(
            cmd,
            VK_PIPELINE_BIND_POINT_COMPUTE,
            pipelineLayout,
            0,
            [descriptorSet],
            ReadOnlySpan<uint>.Empty);
        vkCmdPushConstants(
            cmd,
            pipelineLayout,
            VK_SHADER_STAGE_COMPUTE_BIT,
            0,
            (uint)sizeof(PushConstants),
            &pushConstants);

        uint groupCountX = (uint)(inputData.Length / 16);
        vkCmdDispatch(cmd, groupCountX, 1, 1);

        var barrier = new VkMemoryBarrier
        {
            srcAccessMask = VK_ACCESS_SHADER_WRITE_BIT,
            dstAccessMask = VK_ACCESS_HOST_READ_BIT,
        };
        vkCmdPipelineBarrier(
            cmd,
            VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT,
            VK_PIPELINE_STAGE_HOST_BIT,
            default,
            [barrier],
            ReadOnlySpan<VkBufferMemoryBarrier>.Empty,
            ReadOnlySpan<VkImageMemoryBarrier>.Empty);

        vkEndCommandBuffer(cmd).VkCheck("vkEndCommandBuffer");

        ctx.SubmitAndWait(cmd);

        var outputData = new uint[inputData.Length];
        dstBuffer.ReadData<uint>(outputData);

        for (uint i = 0; i < (uint)inputData.Length; i++)
        {
            uint expected = unchecked(inputData[i] * multiplier + i + offset);
            if (outputData[i] != expected)
            {
                Assert.Fail(
                    $"Compute shader output mismatch at index {i} (mult={multiplier}, offset={offset}): " +
                    $"expected {expected}, got {outputData[i]} (input={inputData[i]}).");
            }
        }
    }

    [TestMethod]
    public void QueryPool_TimestampQuery_CapturesMonotonicTimestamps()
    {
        using var ctx = VulkanDeviceContext.Create(VK_QUEUE_COMPUTE_BIT | VK_QUEUE_TRANSFER_BIT);

        uint validBits = ctx.QueueFamilyProperties.timestampValidBits;
        if (validBits == 0 || ctx.Properties.limits.timestampPeriod <= 0.0f)
        {
            if (TestPlatform.IsAlpineTestEnvironment)
            {
                Assert.Fail($"Expected timestamp queries to be supported on Alpine Lavapipe (validBits={validBits}, period={ctx.Properties.limits.timestampPeriod}).");
            }

            Assert.Inconclusive("Selected Vulkan queue family does not support timestamp queries.");
        }

        using var scratchBuffer = ctx.CreateBuffer(4096, VK_BUFFER_USAGE_TRANSFER_DST_BIT);

        var queryPoolInfo = new VkQueryPoolCreateInfo
        {
            queryType = VK_QUERY_TYPE_TIMESTAMP,
            queryCount = 2,
        };
        vkCreateQueryPool(ctx.Device, queryPoolInfo, null, out var queryPool).VkCheck("vkCreateQueryPool");
        VkCommandBuffer cmd = default;

        try
        {
            cmd = ctx.AllocateCommandBuffer();

            var beginInfo = new VkCommandBufferBeginInfo
            {
                flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT,
            };
            vkBeginCommandBuffer(cmd, beginInfo).VkCheck("vkBeginCommandBuffer");

            vkCmdResetQueryPool(cmd, queryPool, 0, 2);
            vkCmdWriteTimestamp(cmd, VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT, queryPool, 0);
            vkCmdFillBuffer(cmd, scratchBuffer.Handle, 0, 4096, 0x12345678u);
            vkCmdWriteTimestamp(cmd, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT, queryPool, 1);

            vkEndCommandBuffer(cmd).VkCheck("vkEndCommandBuffer");

            ctx.SubmitAndWait(cmd);

            ulong* timestamps = stackalloc ulong[2];
            timestamps[0] = 0;
            timestamps[1] = 0;

            var queryResult = vkGetQueryPoolResults(
                ctx.Device,
                queryPool,
                0,
                2,
                (nuint)(2 * sizeof(ulong)),
                timestamps,
                sizeof(ulong),
                VK_QUERY_RESULT_64_BIT | VK_QUERY_RESULT_WAIT_BIT);
            Assert.AreEqual(VK_SUCCESS, queryResult, $"vkGetQueryPoolResults returned {queryResult}");

            ulong mask = validBits >= 64 ? ulong.MaxValue : ((1UL << (int)validBits) - 1UL);
            ulong startTs = timestamps[0] & mask;
            ulong endTs = timestamps[1] & mask;
            ulong elapsedTicks = unchecked(endTs - startTs) & mask;

            // Wraparound-safe monotonicity check: forward elapsed delta must be within the lower half of the counter range
            Assert.IsTrue(elapsedTicks <= (mask >> 1),
                $"Timestamp delta wrapped backwards: start={startTs}, end={endTs}, elapsed={elapsedTicks}, mask=0x{mask:X}.");
        }
        finally
        {
            vkDeviceWaitIdle(ctx.Device);
            if (cmd != default)
            {
                vkFreeCommandBuffers(ctx.Device, ctx.CommandPool, 1, &cmd);
            }

            vkDestroyQueryPool(ctx.Device, queryPool, null);
        }
    }
}

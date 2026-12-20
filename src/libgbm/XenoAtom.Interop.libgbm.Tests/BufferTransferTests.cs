// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libgbm;

[TestClass]
public unsafe class BufferTransferTests
{
    private static uint PatternA(uint x, uint y)
        => 0xFF000000u | (((x * 7u + 11u) & 0xFFu) << 16) | (((y * 13u + 29u) & 0xFFu) << 8) | (((x * 3u ^ y * 5u) + 17u) & 0xFFu);

    private static uint PatternB(uint x, uint y)
        => 0xCC000000u | (((255u - (x * 5u & 0xFFu)) & 0xFFu) << 16) | (((y * 9u + 3u) & 0xFFu) << 8) | ((x + y * 11u) & 0xFFu);

    [TestMethod]
    public void FullBufferMapWriteAndReadbackRoundTrip()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        // Odd dimensions exercise non-power-of-two stride padding
        const uint width = 73;
        const uint height = 41;

        using var boScope = GbmTestHelper.CreateBo(dev, width, height, GBM_FORMAT_ARGB8888, GBM_BO_USE_LINEAR | GBM_BO_USE_RENDERING);
        var bo = boScope.Bo;

        // Write full buffer with READ_WRITE
        uint writeStride = 0;
        void* writeMapData = null;
        void* writePtr = gbm_bo_map(bo, 0, 0, width, height, (uint)GBM_BO_TRANSFER_READ_WRITE, &writeStride, &writeMapData);
        Assert.IsTrue(writePtr != null, "gbm_bo_map(READ_WRITE) returned null.");
        try
        {
            Assert.IsTrue(writeStride >= width * 4u, $"Returned map stride {writeStride} < {width * 4u}.");
            Assert.IsTrue(writeMapData != null, "gbm_bo_map returned null map_data.");
            for (uint y = 0; y < height; y++)
            {
                uint* row = (uint*)((byte*)writePtr + y * writeStride);
                for (uint x = 0; x < width; x++)
                {
                    row[x] = PatternA(x, y);
                }
            }
        }
        finally
        {
            gbm_bo_unmap(bo, writeMapData);
        }

        // Re-map read-only and verify every single pixel byte round-trips identically
        uint readStride = 0;
        void* readMapData = null;
        void* readPtr = gbm_bo_map(bo, 0, 0, width, height, (uint)GBM_BO_TRANSFER_READ, &readStride, &readMapData);
        Assert.IsTrue(readPtr != null, "gbm_bo_map(READ) returned null.");
        try
        {
            Assert.IsTrue(readStride >= width * 4u, $"Returned read stride {readStride} < {width * 4u}.");
            for (uint y = 0; y < height; y++)
            {
                uint* row = (uint*)((byte*)readPtr + y * readStride);
                for (uint x = 0; x < width; x++)
                {
                    Assert.AreEqual(PatternA(x, y), row[x], $"Pixel mismatch at ({x}, {y}).");
                }
            }
        }
        finally
        {
            gbm_bo_unmap(bo, readMapData);
        }
    }

    [TestMethod]
    public void SubRegionMapModifyAndVerifyPreservesSurroundingPixels()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        const uint width = 128;
        const uint height = 96;
        const uint subX = 17;
        const uint subY = 13;
        const uint subW = 37;
        const uint subH = 29;

        using var boScope = GbmTestHelper.CreateBo(dev, width, height, GBM_FORMAT_ARGB8888, GBM_BO_USE_LINEAR | GBM_BO_USE_RENDERING);
        var bo = boScope.Bo;

        // 1. Fill full buffer with PatternA via WRITE transfer
        uint stride = 0;
        void* mapData = null;
        void* ptr = gbm_bo_map(bo, 0, 0, width, height, (uint)GBM_BO_TRANSFER_WRITE, &stride, &mapData);
        Assert.IsTrue(ptr != null, "Initial full-buffer gbm_bo_map(WRITE) returned null.");
        try
        {
            for (uint y = 0; y < height; y++)
            {
                uint* row = (uint*)((byte*)ptr + y * stride);
                for (uint x = 0; x < width; x++)
                {
                    row[x] = PatternA(x, y);
                }
            }
        }
        finally
        {
            gbm_bo_unmap(bo, mapData);
        }

        // 2. Map sub-region READ_WRITE, verify PatternA is read back, overwrite with PatternB
        uint subStride = 0;
        void* subMapData = null;
        void* subPtr = gbm_bo_map(bo, subX, subY, subW, subH, (uint)GBM_BO_TRANSFER_READ_WRITE, &subStride, &subMapData);
        Assert.IsTrue(subPtr != null, "Sub-region gbm_bo_map(READ_WRITE) returned null.");
        try
        {
            Assert.IsTrue(subStride >= subW * 4u, $"Sub-region stride {subStride} < {subW * 4u}.");
            for (uint ly = 0; ly < subH; ly++)
            {
                uint* row = (uint*)((byte*)subPtr + ly * subStride);
                for (uint lx = 0; lx < subW; lx++)
                {
                    uint gx = subX + lx;
                    uint gy = subY + ly;
                    Assert.AreEqual(PatternA(gx, gy), row[lx], $"Sub-region pre-read mismatch at global ({gx}, {gy}).");
                    row[lx] = PatternB(gx, gy);
                }
            }
        }
        finally
        {
            gbm_bo_unmap(bo, subMapData);
        }

        // 3. Read back full buffer and check inside vs outside sub-region
        uint fullStride = 0;
        void* fullMapData = null;
        void* fullPtr = gbm_bo_map(bo, 0, 0, width, height, (uint)GBM_BO_TRANSFER_READ, &fullStride, &fullMapData);
        Assert.IsTrue(fullPtr != null, "Full-buffer gbm_bo_map(READ) returned null.");
        try
        {
            for (uint y = 0; y < height; y++)
            {
                uint* row = (uint*)((byte*)fullPtr + y * fullStride);
                for (uint x = 0; x < width; x++)
                {
                    bool inside = x >= subX && x < subX + subW && y >= subY && y < subY + subH;
                    uint expected = inside ? PatternB(x, y) : PatternA(x, y);
                    Assert.AreEqual(expected, row[x], $"Full verification mismatch at ({x}, {y}) (inside={inside}).");
                }
            }
        }
        finally
        {
            gbm_bo_unmap(bo, fullMapData);
        }

        // 4. Read back a smaller sub-region inside the modified rectangle
        const uint innerX = subX + 5;
        const uint innerY = subY + 4;
        const uint innerW = 16;
        const uint innerH = 12;

        uint innerStride = 0;
        void* innerMapData = null;
        void* innerPtr = gbm_bo_map(bo, innerX, innerY, innerW, innerH, (uint)GBM_BO_TRANSFER_READ, &innerStride, &innerMapData);
        Assert.IsTrue(innerPtr != null, "Inner sub-region gbm_bo_map(READ) returned null.");
        try
        {
            for (uint ly = 0; ly < innerH; ly++)
            {
                uint* row = (uint*)((byte*)innerPtr + ly * innerStride);
                for (uint lx = 0; lx < innerW; lx++)
                {
                    Assert.AreEqual(PatternB(innerX + lx, innerY + ly), row[lx], $"Inner sub-region mismatch at local ({lx}, {ly}).");
                }
            }
        }
        finally
        {
            gbm_bo_unmap(bo, innerMapData);
        }
    }

    [TestMethod]
    public void BoWriteFollowedByMapReadback()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        const uint width = 64;
        const uint height = 64;

        // Per gbm.h, GBM_BO_USE_WRITE is guaranteed to work with GBM_BO_USE_CURSOR
        // (other flag combinations such as LINEAR | WRITE may be rejected with EINVAL by dri_gbm).
        gbm_bo_flags[] candidates =
        [
            GBM_BO_USE_CURSOR | GBM_BO_USE_WRITE,
            GBM_BO_USE_LINEAR | GBM_BO_USE_WRITE,
            GBM_BO_USE_SCANOUT | GBM_BO_USE_WRITE,
        ];

        gbm_bo bo = default;
        gbm_bo_flags chosenFlags = default;
        int lastErrno = 0;
        foreach (var candidate in candidates)
        {
            if (gbm_device_is_format_supported(dev, GBM_FORMAT_ARGB8888, (uint)candidate) == 0)
            {
                continue;
            }

            bo = GbmTestHelper.CreateBoCapturingErrno(dev, width, height, GBM_FORMAT_ARGB8888, (uint)candidate, out int candidateErrno);
            if (bo.Handle != 0)
            {
                chosenFlags = candidate;
                break;
            }

            // Preserve ENOTTY if encountered on the guaranteed CURSOR | WRITE candidate
            if (lastErrno == 0 || candidateErrno == GbmTestHelper.ENOTTY)
            {
                lastErrno = candidateErrno;
            }
        }

        GbmTestHelper.AssertBoCreated(bo, lastErrno, "gbm_bo_create(64x64, ARGB8888, GBM_BO_USE_CURSOR | GBM_BO_USE_WRITE)");

        using var boScope = new GbmBoScope(bo);

        uint boStride = gbm_bo_get_stride(bo);
        Assert.IsTrue(boStride >= width * 4u);

        int byteCount = checked((int)(boStride * height));
        byte[] sourceBytes = new byte[byteCount];
        fixed (byte* srcPtr = sourceBytes)
        {
            for (uint y = 0; y < height; y++)
            {
                uint* row = (uint*)(srcPtr + y * boStride);
                for (uint x = 0; x < width; x++)
                {
                    row[x] = PatternA(x, y);
                }
            }

            int rc = gbm_bo_write(bo, srcPtr, (nuint)byteCount);
            Assert.AreEqual(0, rc, $"gbm_bo_write({byteCount} bytes, flags={chosenFlags}) failed with {rc}.");
        }

        // Map and verify every written pixel round-trips cleanly
        uint readStride = 0;
        void* readMapData = null;
        void* readPtr = gbm_bo_map(bo, 0, 0, width, height, (uint)GBM_BO_TRANSFER_READ, &readStride, &readMapData);
        Assert.IsTrue(readPtr != null, "gbm_bo_map(READ) after gbm_bo_write returned null.");
        try
        {
            for (uint y = 0; y < height; y++)
            {
                uint* row = (uint*)((byte*)readPtr + y * readStride);
                for (uint x = 0; x < width; x++)
                {
                    Assert.AreEqual(PatternA(x, y), row[x], $"gbm_bo_write readback mismatch at ({x}, {y}).");
                }
            }
        }
        finally
        {
            gbm_bo_unmap(bo, readMapData);
        }
    }

    [TestMethod]
    public void BoWriteWithoutUseWriteFlagFailsCleanly()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        using var boScope = GbmTestHelper.CreateBo(dev, 64, 64, GBM_FORMAT_ARGB8888, GBM_BO_USE_RENDERING);
        var bo = boScope.Bo;

        byte[] data = new byte[gbm_bo_get_stride(bo) * 64];
        fixed (byte* ptr = data)
        {
            int rc = gbm_bo_write(bo, ptr, (nuint)data.Length);
            Assert.AreNotEqual(0, rc, "gbm_bo_write should fail on a BO created without GBM_BO_USE_WRITE.");
        }
    }
}

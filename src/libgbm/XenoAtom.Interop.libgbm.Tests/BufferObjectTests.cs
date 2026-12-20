// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libgbm;

[TestClass]
public unsafe class BufferObjectTests
{
    [TestMethod]
    public void CreateBoVariousSizesAndInspectAllProperties()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        (uint Width, uint Height, uint Format, gbm_bo_flags Flags, uint ExpectedBpp)[] specs =
        [
            (64, 64, GBM_FORMAT_ARGB8888, GBM_BO_USE_CURSOR | GBM_BO_USE_WRITE, 32),
            (64, 64, GBM_FORMAT_XRGB8888, GBM_BO_USE_LINEAR, 32),
            (256, 128, GBM_FORMAT_ARGB8888, GBM_BO_USE_RENDERING, 32),
            (13, 29, GBM_FORMAT_XRGB8888, GBM_BO_USE_LINEAR, 32),
            (127, 63, GBM_FORMAT_ARGB8888, GBM_BO_USE_RENDERING | GBM_BO_USE_LINEAR, 32),
            (1, 1, GBM_FORMAT_ARGB8888, GBM_BO_USE_LINEAR, 32),
            (64, 64, GBM_FORMAT_ARGB8888, GBM_BO_USE_SCANOUT, 32),
            (64, 64, GBM_FORMAT_ARGB8888, GBM_BO_USE_SCANOUT | GBM_BO_USE_RENDERING, 32),
            (64, 64, GBM_FORMAT_ABGR8888, GBM_BO_USE_RENDERING, 32),
            (64, 64, GBM_FORMAT_RGB565, GBM_BO_USE_RENDERING, 16),
        ];

        int tested = 0;
        foreach (var (width, height, format, flags, expectedBpp) in specs)
        {
            if (gbm_device_is_format_supported(dev, format, (uint)flags) == 0)
            {
                // Core XRGB/ARGB linear/rendering paths must always succeed
                if ((format == GBM_FORMAT_XRGB8888 || format == GBM_FORMAT_ARGB8888) &&
                    (flags == GBM_BO_USE_LINEAR || flags == GBM_BO_USE_RENDERING))
                {
                    Assert.Fail($"Expected core format 0x{format:X8} with flags {flags} to be supported.");
                }
                continue;
            }

            using var boScope = GbmTestHelper.CreateBo(dev, width, height, format, flags);
            var bo = boScope.Bo;
            tested++;

            Assert.AreEqual(width, gbm_bo_get_width(bo));
            Assert.AreEqual(height, gbm_bo_get_height(bo));
            Assert.AreEqual(format, gbm_bo_get_format(bo));
            Assert.AreEqual(expectedBpp, gbm_bo_get_bpp(bo));
            Assert.AreEqual(dev, gbm_bo_get_device(bo));

            uint minStride = width * (expectedBpp / 8);
            uint stride = gbm_bo_get_stride(bo);
            Assert.IsTrue(stride >= minStride, $"Stride {stride} < minimum {minStride} for {width}x{height} bpp={expectedBpp}");
            Assert.AreEqual(stride, gbm_bo_get_stride_for_plane(bo, 0));
            Assert.AreEqual(0u, gbm_bo_get_offset(bo, 0));

            int planeCount = gbm_bo_get_plane_count(bo);
            if ((flags & GBM_BO_USE_LINEAR) != 0)
            {
                Assert.AreEqual(1, planeCount, $"Expected 1 plane for linear single-plane RGB format 0x{format:X8}");
            }
            else
            {
                Assert.IsTrue(planeCount >= 1 && planeCount <= GBM_MAX_PLANES,
                    $"Unexpected plane count {planeCount} for format 0x{format:X8} flags={flags}");
            }

            ulong modifier = gbm_bo_get_modifier(bo);
            if ((flags & GBM_BO_USE_LINEAR) != 0)
            {
                Assert.IsTrue(
                    modifier == GbmTestHelper.DRM_FORMAT_MOD_LINEAR || modifier == GbmTestHelper.DRM_FORMAT_MOD_INVALID,
                    $"Unexpected modifier 0x{modifier:X16} for linear BO.");
            }

            // Exercise union return ABI on both x64 and arm64.
            // Note: DRM GEM handles are 32-bit (u32/s32); Mesa's gbm_dri_bo_get_handle_for_plane
            // only assigns the 32-bit field for dumb buffers, leaving upper 32 bits of the union unspecified.
            gbm_bo_handle handle = gbm_bo_get_handle(bo);
            gbm_bo_handle plane0Handle = gbm_bo_get_handle_for_plane(bo, 0);
            Assert.AreNotEqual(0u, handle.u32, "Expected non-zero GEM handle.");
            Assert.AreEqual(handle.u32, plane0Handle.u32, "Plane 0 GEM handle (u32) should match primary handle.");
            Assert.AreEqual(handle.s32, plane0Handle.s32, "Plane 0 GEM handle (s32) should match primary handle.");
        }

        Assert.IsTrue(tested >= 4, $"Expected at least 4 BO specs to be tested, got {tested}.");
    }

    [TestMethod]
    public void CreateBoWithLegacyEnumFormatsCanonicalizesFormat()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        using var boXrgb = GbmTestHelper.CreateBo(dev, 64, 64, (uint)GBM_BO_FORMAT_XRGB8888, GBM_BO_USE_LINEAR);
        Assert.AreEqual(GBM_FORMAT_XRGB8888, gbm_bo_get_format(boXrgb.Bo));
        Assert.AreEqual(32u, gbm_bo_get_bpp(boXrgb.Bo));

        using var boArgb = GbmTestHelper.CreateBo(dev, 64, 64, (uint)GBM_BO_FORMAT_ARGB8888, GBM_BO_USE_LINEAR);
        Assert.AreEqual(GBM_FORMAT_ARGB8888, gbm_bo_get_format(boArgb.Bo));
        Assert.AreEqual(32u, gbm_bo_get_bpp(boArgb.Bo));
    }

    [TestMethod]
    public void CreateBoWithModifiersAndModifiers2()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        ulong* modifiers = stackalloc ulong[1];
        modifiers[0] = GbmTestHelper.DRM_FORMAT_MOD_LINEAR;

        var bo1 = GbmTestHelper.CreateBoWithModifiersCapturingErrno(dev, 128, 64, GBM_FORMAT_ARGB8888, modifiers, 1, out int err1);
        GbmTestHelper.AssertBoCreated(bo1, err1, "gbm_bo_create_with_modifiers(DRM_FORMAT_MOD_LINEAR)");
        using (new GbmBoScope(bo1))
        {
            Assert.AreEqual(128u, gbm_bo_get_width(bo1));
            Assert.AreEqual(64u, gbm_bo_get_height(bo1));
            Assert.AreEqual(GBM_FORMAT_ARGB8888, gbm_bo_get_format(bo1));
            Assert.AreEqual(32u, gbm_bo_get_bpp(bo1));
            Assert.AreEqual(GbmTestHelper.DRM_FORMAT_MOD_LINEAR, gbm_bo_get_modifier(bo1));
            Assert.IsTrue(gbm_bo_get_stride(bo1) >= 128u * 4u);
            Assert.AreEqual(dev, gbm_bo_get_device(bo1));
            Assert.AreNotEqual(0u, gbm_bo_get_handle(bo1).u32);
        }

        var bo2 = GbmTestHelper.CreateBoWithModifiers2CapturingErrno(dev, 96, 48, GBM_FORMAT_XRGB8888, modifiers, 1, (uint)GBM_BO_USE_RENDERING, out int err2);
        GbmTestHelper.AssertBoCreated(bo2, err2, "gbm_bo_create_with_modifiers2(DRM_FORMAT_MOD_LINEAR, RENDERING)");
        using (new GbmBoScope(bo2))
        {
            Assert.AreEqual(96u, gbm_bo_get_width(bo2));
            Assert.AreEqual(48u, gbm_bo_get_height(bo2));
            Assert.AreEqual(GBM_FORMAT_XRGB8888, gbm_bo_get_format(bo2));
            Assert.AreEqual(GbmTestHelper.DRM_FORMAT_MOD_LINEAR, gbm_bo_get_modifier(bo2));
            Assert.IsTrue(gbm_bo_get_stride(bo2) >= 96u * 4u);
        }

        // Invalid parameters should return null cleanly (wrap in scopes so unexpected allocations never leak)
        using (var invalidZeroDims = new GbmBoScope(gbm_bo_create(dev, 0, 0, GBM_FORMAT_ARGB8888, (uint)GBM_BO_USE_LINEAR)))
        {
            Assert.AreEqual(nint.Zero, invalidZeroDims.Bo.Handle);
        }

        using (var invalidFmt = new GbmBoScope(gbm_bo_create(dev, 64, 64, 0xDEADBEEFu, (uint)GBM_BO_USE_LINEAR)))
        {
            Assert.AreEqual(nint.Zero, invalidFmt.Bo.Handle);
        }

        using (var invalidNullMods = new GbmBoScope(gbm_bo_create_with_modifiers(dev, 64, 64, GBM_FORMAT_ARGB8888, null, 1)))
        {
            Assert.AreEqual(nint.Zero, invalidNullMods.Bo.Handle);
        }

        using (var invalidZeroCount = new GbmBoScope(gbm_bo_create_with_modifiers(dev, 64, 64, GBM_FORMAT_ARGB8888, modifiers, 0)))
        {
            Assert.AreEqual(nint.Zero, invalidZeroCount.Bo.Handle);
        }

        // Specifying GBM_BO_USE_LINEAR with explicit modifiers is invalid per GBM contract
        using (var conflictingLinear = new GbmBoScope(gbm_bo_create_with_modifiers2(dev, 64, 64, GBM_FORMAT_ARGB8888, modifiers, 1, (uint)GBM_BO_USE_LINEAR)))
        {
            Assert.AreEqual(nint.Zero, conflictingLinear.Bo.Handle);
        }
    }

    [TestMethod]
    public void RenderNodeDeviceCreationAndBoAllocationBehavior()
    {
        GbmTestHelper.RequireLibgbm();
        TestPlatform.RequireDriDevicePath();

        var renderNodes = GbmTestHelper.EnumerateDriDevices(preferRenderNode: true)
            .Where(p => Path.GetFileName(p).StartsWith("renderD", StringComparison.Ordinal))
            .ToArray();

        if (renderNodes.Length == 0)
        {
            Assert.Inconclusive("No /dev/dri/renderD* node present.");
        }

        GbmDeviceScope? scope = null;
        var failures = new List<string>();
        foreach (var renderNode in renderNodes)
        {
            scope = GbmTestHelper.TryOpenSpecificDevice(renderNode, out var failure);
            if (scope is not null)
            {
                break;
            }

            if (failure is not null)
            {
                failures.Add(failure);
            }
        }

        if (scope is null)
        {
            Assert.Inconclusive($"No /dev/dri/renderD* node could create a gbm_device: {string.Join("; ", failures)}");
        }

        using (scope)
        {
            var dev = scope.Device;
            Assert.AreEqual(scope.Fd, gbm_device_get_fd(dev));
            Assert.IsFalse(string.IsNullOrWhiteSpace(gbm_device_get_backend_name(dev)));

            // Note: With vgem + Mesa kms_swrast, DRM_IOCTL_MODE_CREATE_DUMB is denied on renderD* nodes
            // so gbm_bo_create returns null cleanly; on hardware GPUs (or drivers with render allocation)
            // it succeeds and we verify its metadata and dma-buf export.
            var bo = gbm_bo_create(dev, 64, 32, GBM_FORMAT_ARGB8888, (uint)(GBM_BO_USE_LINEAR | GBM_BO_USE_RENDERING));
            if (bo.Handle != 0)
            {
                using var boScope = new GbmBoScope(bo);
                Assert.AreEqual(64u, gbm_bo_get_width(bo));
                Assert.AreEqual(32u, gbm_bo_get_height(bo));
                Assert.AreEqual(GBM_FORMAT_ARGB8888, gbm_bo_get_format(bo));
                Assert.AreEqual(dev, gbm_bo_get_device(bo));
                Assert.AreNotEqual(0u, gbm_bo_get_handle(bo).u32);

                int fd = gbm_bo_get_fd(bo);
                Assert.IsTrue(fd >= 0, $"gbm_bo_get_fd failed on {scope.DevicePath}: {fd}");
                using var ownedFd = new OwnedFd(fd);
            }
        }
    }

    [TestMethod]
    public void ExportDmaBufFdAndImportWithFd()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        const uint width = 64;
        const uint height = 48;

        using var srcScope = GbmTestHelper.CreateBo(dev, width, height, GBM_FORMAT_ARGB8888, GBM_BO_USE_LINEAR | GBM_BO_USE_RENDERING);
        var srcBo = srcScope.Bo;

        // Write a deterministic pixel pattern to the source BO before export
        uint mapStride = 0;
        void* mapData = null;
        void* ptr = gbm_bo_map(srcBo, 0, 0, width, height, (uint)GBM_BO_TRANSFER_READ_WRITE, &mapStride, &mapData);
        Assert.IsTrue(ptr != null, "gbm_bo_map failed on source BO.");
        try
        {
            for (uint y = 0; y < height; y++)
            {
                uint* row = (uint*)((byte*)ptr + y * mapStride);
                for (uint x = 0; x < width; x++)
                {
                    row[x] = 0xFF000000u | ((x * 3u & 0xFFu) << 16) | ((y * 5u & 0xFFu) << 8) | ((x ^ y) & 0xFFu);
                }
            }
        }
        finally
        {
            gbm_bo_unmap(srcBo, mapData);
        }

        // Export dma-buf fd via both gbm_bo_get_fd and gbm_bo_get_fd_for_plane
        int fd = gbm_bo_get_fd(srcBo);
        Assert.IsTrue(fd >= 0, $"gbm_bo_get_fd returned invalid fd {fd}.");

        using var ownedFd = new OwnedFd(fd);

        int planeFd = gbm_bo_get_fd_for_plane(srcBo, 0);
        Assert.IsTrue(planeFd >= 0, $"gbm_bo_get_fd_for_plane(0) returned invalid fd {planeFd}.");
        using (new OwnedFd(planeFd))
        {
            Assert.AreNotEqual(fd, planeFd, "Each dma-buf export call should return a distinct file descriptor.");
        }

        // Import via GBM_BO_IMPORT_FD
        var importData = new gbm_import_fd_data
        {
            fd = ownedFd.Fd,
            width = width,
            height = height,
            stride = gbm_bo_get_stride(srcBo),
            format = GBM_FORMAT_ARGB8888,
        };

        var importedBo = gbm_bo_import(dev, GBM_BO_IMPORT_FD, &importData, (uint)GBM_BO_USE_RENDERING);
        Assert.AreNotEqual(nint.Zero, importedBo.Handle, "gbm_bo_import(GBM_BO_IMPORT_FD) returned null.");

        using var importedScope = new GbmBoScope(importedBo);

        Assert.AreEqual(width, gbm_bo_get_width(importedBo));
        Assert.AreEqual(height, gbm_bo_get_height(importedBo));
        Assert.AreEqual(GBM_FORMAT_ARGB8888, gbm_bo_get_format(importedBo));
        Assert.AreEqual(importData.stride, gbm_bo_get_stride(importedBo));
        Assert.AreEqual(32u, gbm_bo_get_bpp(importedBo));
        Assert.AreEqual(dev, gbm_bo_get_device(importedBo));

        // Map imported BO and verify exact pixels match what was written into srcBo!
        uint readStride = 0;
        void* readMapData = null;
        void* readPtr = gbm_bo_map(importedBo, 0, 0, width, height, (uint)GBM_BO_TRANSFER_READ, &readStride, &readMapData);
        Assert.IsTrue(readPtr != null, "gbm_bo_map(READ) failed on imported BO.");
        try
        {
            for (uint y = 0; y < height; y++)
            {
                uint* row = (uint*)((byte*)readPtr + y * readStride);
                for (uint x = 0; x < width; x++)
                {
                    uint expected = 0xFF000000u | ((x * 3u & 0xFFu) << 16) | ((y * 5u & 0xFFu) << 8) | ((x ^ y) & 0xFFu);
                    Assert.AreEqual(expected, row[x], $"Imported BO pixel mismatch at ({x}, {y}).");
                }
            }
        }
        finally
        {
            gbm_bo_unmap(importedBo, readMapData);
        }
    }

    [TestMethod]
    public void ExportDmaBufFdAndImportWithFdModifier()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        const uint width = 80;
        const uint height = 40;

        ulong* modifiers = stackalloc ulong[1];
        modifiers[0] = GbmTestHelper.DRM_FORMAT_MOD_LINEAR;

        var srcBo = GbmTestHelper.CreateBoWithModifiers2CapturingErrno(dev, width, height, GBM_FORMAT_XRGB8888, modifiers, 1, (uint)GBM_BO_USE_RENDERING, out int srcErr);
        GbmTestHelper.AssertBoCreated(srcBo, srcErr, "gbm_bo_create_with_modifiers2(DRM_FORMAT_MOD_LINEAR, RENDERING)");

        using var srcScope = new GbmBoScope(srcBo);

        // Write pattern to source BO
        uint mapStride = 0;
        void* mapData = null;
        void* ptr = gbm_bo_map(srcBo, 0, 0, width, height, (uint)GBM_BO_TRANSFER_READ_WRITE, &mapStride, &mapData);
        Assert.IsTrue(ptr != null, "gbm_bo_map failed on source BO.");
        try
        {
            for (uint y = 0; y < height; y++)
            {
                uint* row = (uint*)((byte*)ptr + y * mapStride);
                for (uint x = 0; x < width; x++)
                {
                    row[x] = 0xAA000000u | ((y & 0xFFu) << 16) | ((x & 0xFFu) << 8) | ((x + y) & 0xFFu);
                }
            }
        }
        finally
        {
            gbm_bo_unmap(srcBo, mapData);
        }

        int planeFd = gbm_bo_get_fd_for_plane(srcBo, 0);
        Assert.IsTrue(planeFd >= 0, $"gbm_bo_get_fd_for_plane(0) failed: {planeFd}");

        gbm_bo importedBo;
        using (var ownedFd = new OwnedFd(planeFd))
        {
            gbm_import_fd_modifier_data modData = default;
            modData.width = width;
            modData.height = height;
            modData.format = GBM_FORMAT_XRGB8888;
            modData.num_fds = 1;
            modData.fds[0] = ownedFd.Fd;
            modData.strides[0] = (int)gbm_bo_get_stride_for_plane(srcBo, 0);
            modData.offsets[0] = (int)gbm_bo_get_offset(srcBo, 0);
            modData.modifier = gbm_bo_get_modifier(srcBo);

            importedBo = gbm_bo_import(dev, GBM_BO_IMPORT_FD_MODIFIER, &modData, (uint)GBM_BO_USE_RENDERING);
            Assert.AreNotEqual(nint.Zero, importedBo.Handle, "gbm_bo_import(GBM_BO_IMPORT_FD_MODIFIER) returned null.");
        }

        // ownedFd is now closed; importedBo must remain fully valid and readable!
        using var importedScope = new GbmBoScope(importedBo);

        Assert.AreEqual(width, gbm_bo_get_width(importedBo));
        Assert.AreEqual(height, gbm_bo_get_height(importedBo));
        Assert.AreEqual(GBM_FORMAT_XRGB8888, gbm_bo_get_format(importedBo));
        Assert.AreEqual(gbm_bo_get_stride(srcBo), gbm_bo_get_stride(importedBo));
        Assert.AreEqual(GbmTestHelper.DRM_FORMAT_MOD_LINEAR, gbm_bo_get_modifier(importedBo));

        uint readStride = 0;
        void* readMapData = null;
        void* readPtr = gbm_bo_map(importedBo, 0, 0, width, height, (uint)GBM_BO_TRANSFER_READ, &readStride, &readMapData);
        Assert.IsTrue(readPtr != null, "gbm_bo_map(READ) failed on modifier-imported BO.");
        try
        {
            for (uint y = 0; y < height; y++)
            {
                uint* row = (uint*)((byte*)readPtr + y * readStride);
                for (uint x = 0; x < width; x++)
                {
                    uint expected = 0xAA000000u | ((y & 0xFFu) << 16) | ((x & 0xFFu) << 8) | ((x + y) & 0xFFu);
                    Assert.AreEqual(expected, row[x], $"Modifier-imported BO pixel mismatch at ({x}, {y}).");
                }
            }
        }
        finally
        {
            gbm_bo_unmap(importedBo, readMapData);
        }
    }

    [TestMethod]
    public void ImportWithInvalidFdReturnsNull()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        var badData = new gbm_import_fd_data
        {
            fd = -1,
            width = 64,
            height = 64,
            stride = 256,
            format = GBM_FORMAT_ARGB8888,
        };

        using var boScope = new GbmBoScope(gbm_bo_import(dev, GBM_BO_IMPORT_FD, &badData, (uint)GBM_BO_USE_RENDERING));
        Assert.AreEqual(nint.Zero, boScope.Bo.Handle, "gbm_bo_import with fd=-1 should return null.");
    }
}

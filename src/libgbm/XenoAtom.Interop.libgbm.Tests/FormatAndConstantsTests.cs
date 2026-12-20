// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libgbm;

[TestClass]
public unsafe class FormatAndConstantsTests
{
    [TestMethod]
    public void StructLayoutsMatchNativeAbi()
    {
        // Opaque handle wrappers must match pointer size
        Assert.AreEqual(nint.Size, sizeof(gbm_device));
        Assert.AreEqual(nint.Size, sizeof(gbm_bo));
        Assert.AreEqual(nint.Size, sizeof(gbm_surface));

        // union gbm_bo_handle: 8-byte union with all fields at offset 0
        Assert.AreEqual(8, sizeof(gbm_bo_handle));
        Assert.AreEqual(nint.Zero, Marshal.OffsetOf<gbm_bo_handle>(nameof(gbm_bo_handle.ptr)));
        Assert.AreEqual(nint.Zero, Marshal.OffsetOf<gbm_bo_handle>(nameof(gbm_bo_handle.s32)));
        Assert.AreEqual(nint.Zero, Marshal.OffsetOf<gbm_bo_handle>(nameof(gbm_bo_handle.u32)));
        Assert.AreEqual(nint.Zero, Marshal.OffsetOf<gbm_bo_handle>(nameof(gbm_bo_handle.s64)));
        Assert.AreEqual(nint.Zero, Marshal.OffsetOf<gbm_bo_handle>(nameof(gbm_bo_handle.u64)));

        // Verify union aliasing semantics
        gbm_bo_handle h = default;
        h.u64 = 0x11223344AABBCCDDUL;
        Assert.AreEqual(unchecked((long)0x11223344AABBCCDDUL), h.s64);
        Assert.AreEqual(0xAABBCCDDU, h.u32);
        Assert.AreEqual(unchecked((int)0xAABBCCDDU), h.s32);
        if (nint.Size == 8)
        {
            Assert.AreEqual(unchecked((nuint)0x11223344AABBCCDDUL), (nuint)h.ptr);
        }

        // struct gbm_format_name_desc { char name[5]; }
        Assert.AreEqual(5, sizeof(gbm_format_name_desc));

        // struct gbm_import_fd_data { int fd; uint32_t width, height, stride, format; }
        Assert.AreEqual(20, sizeof(gbm_import_fd_data));
        Assert.AreEqual((nint)0, Marshal.OffsetOf<gbm_import_fd_data>(nameof(gbm_import_fd_data.fd)));
        Assert.AreEqual((nint)4, Marshal.OffsetOf<gbm_import_fd_data>(nameof(gbm_import_fd_data.width)));
        Assert.AreEqual((nint)8, Marshal.OffsetOf<gbm_import_fd_data>(nameof(gbm_import_fd_data.height)));
        Assert.AreEqual((nint)12, Marshal.OffsetOf<gbm_import_fd_data>(nameof(gbm_import_fd_data.stride)));
        Assert.AreEqual((nint)16, Marshal.OffsetOf<gbm_import_fd_data>(nameof(gbm_import_fd_data.format)));

        // struct gbm_import_fd_modifier_data { uint32_t width, height, format, num_fds; int fds[4], strides[4], offsets[4]; uint64_t modifier; }
        Assert.AreEqual(72, sizeof(gbm_import_fd_modifier_data));
        Assert.AreEqual((nint)0, Marshal.OffsetOf<gbm_import_fd_modifier_data>(nameof(gbm_import_fd_modifier_data.width)));
        Assert.AreEqual((nint)4, Marshal.OffsetOf<gbm_import_fd_modifier_data>(nameof(gbm_import_fd_modifier_data.height)));
        Assert.AreEqual((nint)8, Marshal.OffsetOf<gbm_import_fd_modifier_data>(nameof(gbm_import_fd_modifier_data.format)));
        Assert.AreEqual((nint)12, Marshal.OffsetOf<gbm_import_fd_modifier_data>(nameof(gbm_import_fd_modifier_data.num_fds)));
        Assert.AreEqual((nint)16, Marshal.OffsetOf<gbm_import_fd_modifier_data>(nameof(gbm_import_fd_modifier_data.fds)));
        Assert.AreEqual((nint)32, Marshal.OffsetOf<gbm_import_fd_modifier_data>(nameof(gbm_import_fd_modifier_data.strides)));
        Assert.AreEqual((nint)48, Marshal.OffsetOf<gbm_import_fd_modifier_data>(nameof(gbm_import_fd_modifier_data.offsets)));
        Assert.AreEqual((nint)64, Marshal.OffsetOf<gbm_import_fd_modifier_data>(nameof(gbm_import_fd_modifier_data.modifier)));
    }

    [TestMethod]
    public void HandleRecordStructsFormatAndCompareCorrectly()
    {
        var dev1 = new gbm_device(0x1234);
        var dev2 = new gbm_device(0x1234);
        var dev3 = new gbm_device(0x5678);
        Assert.AreEqual(dev1, dev2);
        Assert.AreNotEqual(dev1, dev3);
        Assert.StartsWith("0x", dev1.ToString());
        Assert.IsTrue(dev1.ToString().EndsWith("1234", StringComparison.Ordinal));

        var bo = new gbm_bo(0xABCD);
        Assert.StartsWith("0x", bo.ToString());
        Assert.IsTrue(bo.ToString().EndsWith("ABCD", StringComparison.Ordinal));

        var surface = new gbm_surface(0xBEEF);
        Assert.StartsWith("0x", surface.ToString());
        Assert.IsTrue(surface.ToString().EndsWith("BEEF", StringComparison.Ordinal));
    }

    [TestMethod]
    public void FlagsAndConstantsMatchGbmHeader()
    {
        (string Name, uint Expected, uint Actual)[] checks =
        [
            // Legacy gbm_bo_format enum
            (nameof(GBM_BO_FORMAT_XRGB8888), 0u, (uint)GBM_BO_FORMAT_XRGB8888),
            (nameof(GBM_BO_FORMAT_ARGB8888), 1u, (uint)GBM_BO_FORMAT_ARGB8888),

            // gbm_bo_flags bitmasks
            (nameof(GBM_BO_USE_SCANOUT), 1u << 0, (uint)GBM_BO_USE_SCANOUT),
            (nameof(GBM_BO_USE_CURSOR), 1u << 1, (uint)GBM_BO_USE_CURSOR),
            (nameof(GBM_BO_USE_CURSOR_64X64), (uint)GBM_BO_USE_CURSOR, (uint)GBM_BO_USE_CURSOR_64X64),
            (nameof(GBM_BO_USE_RENDERING), 1u << 2, (uint)GBM_BO_USE_RENDERING),
            (nameof(GBM_BO_USE_WRITE), 1u << 3, (uint)GBM_BO_USE_WRITE),
            (nameof(GBM_BO_USE_LINEAR), 1u << 4, (uint)GBM_BO_USE_LINEAR),
            (nameof(GBM_BO_USE_PROTECTED), 1u << 5, (uint)GBM_BO_USE_PROTECTED),
            (nameof(GBM_BO_USE_FRONT_RENDERING), 1u << 6, (uint)GBM_BO_USE_FRONT_RENDERING),

            // Fixed-rate compression flags and mask
            (nameof(GBM_BO_FIXED_COMPRESSION_DEFAULT), 1u << 7, (uint)GBM_BO_FIXED_COMPRESSION_DEFAULT),
            (nameof(GBM_BO_FIXED_COMPRESSION_1BPC), 2u << 7, (uint)GBM_BO_FIXED_COMPRESSION_1BPC),
            (nameof(GBM_BO_FIXED_COMPRESSION_12BPC), 13u << 7, (uint)GBM_BO_FIXED_COMPRESSION_12BPC),
            (nameof(GBM_BO_FIXED_COMPRESSION_MASK), (((1u << 11) - 1u) & ~((1u << 7) - 1u)), GBM_BO_FIXED_COMPRESSION_MASK),
            ("GBM_BO_FIXED_COMPRESSION_12BPC & MASK", (uint)GBM_BO_FIXED_COMPRESSION_12BPC, (uint)GBM_BO_FIXED_COMPRESSION_12BPC & GBM_BO_FIXED_COMPRESSION_MASK),

            // Transfer flags
            (nameof(GBM_BO_TRANSFER_READ), 1u << 0, (uint)GBM_BO_TRANSFER_READ),
            (nameof(GBM_BO_TRANSFER_WRITE), 1u << 1, (uint)GBM_BO_TRANSFER_WRITE),
            (nameof(GBM_BO_TRANSFER_READ_WRITE), (uint)(GBM_BO_TRANSFER_READ | GBM_BO_TRANSFER_WRITE), (uint)GBM_BO_TRANSFER_READ_WRITE),

            // Import types & plane limits
            (nameof(GBM_BO_IMPORT_WL_BUFFER), 0x5501u, GBM_BO_IMPORT_WL_BUFFER),
            (nameof(GBM_BO_IMPORT_EGL_IMAGE), 0x5502u, GBM_BO_IMPORT_EGL_IMAGE),
            (nameof(GBM_BO_IMPORT_FD), 0x5503u, GBM_BO_IMPORT_FD),
            (nameof(GBM_BO_IMPORT_FD_MODIFIER), 0x5504u, GBM_BO_IMPORT_FD_MODIFIER),
            (nameof(GBM_MAX_PLANES), 4u, (uint)GBM_MAX_PLANES),
            (nameof(GBM_FORMAT_BIG_ENDIAN), 1u << 31, GBM_FORMAT_BIG_ENDIAN),
        ];

        foreach (var (name, expected, actual) in checks)
        {
            Assert.AreEqual(expected, actual, $"Constant mismatch for {name}.");
        }
    }

    [TestMethod]
    public void FourCCFormatConstantsMatchEncoding()
    {
        (uint Format, string FourCC)[] expected =
        [
            (GBM_FORMAT_C8, "C8  "),
            (GBM_FORMAT_R8, "R8  "),
            (GBM_FORMAT_R16, "R16 "),
            (GBM_FORMAT_GR88, "GR88"),
            (GBM_FORMAT_RG1616, "RG32"),
            (GBM_FORMAT_GR1616, "GR32"),
            (GBM_FORMAT_RGB332, "RGB8"),
            (GBM_FORMAT_BGR233, "BGR8"),
            (GBM_FORMAT_XRGB4444, "XR12"),
            (GBM_FORMAT_XBGR4444, "XB12"),
            (GBM_FORMAT_RGBX4444, "RX12"),
            (GBM_FORMAT_BGRX4444, "BX12"),
            (GBM_FORMAT_ARGB4444, "AR12"),
            (GBM_FORMAT_ABGR4444, "AB12"),
            (GBM_FORMAT_RGBA4444, "RA12"),
            (GBM_FORMAT_BGRA4444, "BA12"),
            (GBM_FORMAT_XRGB1555, "XR15"),
            (GBM_FORMAT_XBGR1555, "XB15"),
            (GBM_FORMAT_RGBX5551, "RX15"),
            (GBM_FORMAT_BGRX5551, "BX15"),
            (GBM_FORMAT_ARGB1555, "AR15"),
            (GBM_FORMAT_ABGR1555, "AB15"),
            (GBM_FORMAT_RGBA5551, "RA15"),
            (GBM_FORMAT_BGRA5551, "BA15"),
            (GBM_FORMAT_RGB565, "RG16"),
            (GBM_FORMAT_BGR565, "BG16"),
            (GBM_FORMAT_RGB888, "RG24"),
            (GBM_FORMAT_BGR888, "BG24"),
            (GBM_FORMAT_XRGB8888, "XR24"),
            (GBM_FORMAT_XBGR8888, "XB24"),
            (GBM_FORMAT_RGBX8888, "RX24"),
            (GBM_FORMAT_BGRX8888, "BX24"),
            (GBM_FORMAT_ARGB8888, "AR24"),
            (GBM_FORMAT_ABGR8888, "AB24"),
            (GBM_FORMAT_RGBA8888, "RA24"),
            (GBM_FORMAT_BGRA8888, "BA24"),
            (GBM_FORMAT_XRGB2101010, "XR30"),
            (GBM_FORMAT_XBGR2101010, "XB30"),
            (GBM_FORMAT_RGBX1010102, "RX30"),
            (GBM_FORMAT_BGRX1010102, "BX30"),
            (GBM_FORMAT_ARGB2101010, "AR30"),
            (GBM_FORMAT_ABGR2101010, "AB30"),
            (GBM_FORMAT_RGBA1010102, "RA30"),
            (GBM_FORMAT_BGRA1010102, "BA30"),
            (GBM_FORMAT_XBGR16161616, "XB48"),
            (GBM_FORMAT_ABGR16161616, "AB48"),
            (GBM_FORMAT_XBGR16161616F, "XB4H"),
            (GBM_FORMAT_ABGR16161616F, "AB4H"),
            (GBM_FORMAT_YUYV, "YUYV"),
            (GBM_FORMAT_YVYU, "YVYU"),
            (GBM_FORMAT_UYVY, "UYVY"),
            (GBM_FORMAT_VYUY, "VYUY"),
            (GBM_FORMAT_AYUV, "AYUV"),
            (GBM_FORMAT_NV12, "NV12"),
            (GBM_FORMAT_NV21, "NV21"),
            (GBM_FORMAT_NV16, "NV16"),
            (GBM_FORMAT_NV61, "NV61"),
            (GBM_FORMAT_YUV410, "YUV9"),
            (GBM_FORMAT_YVU410, "YVU9"),
            (GBM_FORMAT_YUV411, "YU11"),
            (GBM_FORMAT_YVU411, "YV11"),
            (GBM_FORMAT_YUV420, "YU12"),
            (GBM_FORMAT_YVU420, "YV12"),
            (GBM_FORMAT_YUV422, "YU16"),
            (GBM_FORMAT_YVU422, "YV16"),
            (GBM_FORMAT_YUV444, "YU24"),
            (GBM_FORMAT_YVU444, "YV24"),
        ];

        foreach (var (format, fourcc) in expected)
        {
            uint encoded = GbmTestHelper.FourCC(fourcc[0], fourcc[1], fourcc[2], fourcc[3]);
            Assert.AreEqual(encoded, format, $"FourCC mismatch for '{fourcc}'.");
        }
    }

    [TestMethod]
    public void FormatGetNameMarshalsAndPopulatesDescriptor()
    {
        GbmTestHelper.RequireLibgbm();

        (uint Format, string ExpectedName)[] cases =
        [
            (GBM_FORMAT_XRGB8888, "XR24"),
            (GBM_FORMAT_ARGB8888, "AR24"),
            (GBM_FORMAT_ABGR8888, "AB24"),
            (GBM_FORMAT_XBGR8888, "XB24"),
            (GBM_FORMAT_RGBA8888, "RA24"),
            (GBM_FORMAT_BGRA8888, "BA24"),
            (GBM_FORMAT_RGB565, "RG16"),
            (GBM_FORMAT_RGB888, "RG24"),
            (GBM_FORMAT_XRGB2101010, "XR30"),
            (GBM_FORMAT_ARGB2101010, "AR30"),
            (GBM_FORMAT_ABGR16161616F, "AB4H"),
            (GBM_FORMAT_NV12, "NV12"),
            (GBM_FORMAT_YUV420, "YU12"),
            (GBM_FORMAT_YUYV, "YUYV"),
            (GBM_FORMAT_R8, "R8  "),
            (GBM_FORMAT_GR88, "GR88"),
            (GBM_FORMAT_C8, "C8  "),
            // Legacy enum values are canonicalized by libgbm
            ((uint)GBM_BO_FORMAT_XRGB8888, "XR24"),
            ((uint)GBM_BO_FORMAT_ARGB8888, "AR24"),
        ];

        foreach (var (format, expectedName) in cases)
        {
            gbm_format_name_desc desc = default;
            // Fill with non-zero sentinel bytes to verify NUL termination is written by libgbm
            for (int i = 0; i < 5; i++)
            {
                desc.name[i] = (byte)'?';
            }

            string name = gbm_format_get_name(format, &desc);
            Assert.AreEqual(expectedName, name, $"gbm_format_get_name mismatch for format 0x{format:X8}");
            Assert.AreEqual((byte)0, desc.name[4], $"Expected NUL terminator in desc.name[4] for '{expectedName}'");

            // Also verify raw pointer entry point returns pointer to desc.name
            gbm_format_name_desc rawDesc = default;
            byte* rawPtr = gbm_format_get_name_(format, &rawDesc);
            Assert.IsTrue(rawPtr == rawDesc.name, $"gbm_format_get_name_ did not return &desc.name for '{expectedName}'");
            string rawManaged = Marshal.PtrToStringUTF8((nint)rawPtr)!;
            Assert.AreEqual(expectedName, rawManaged);
        }
    }

    [TestMethod]
    public void CustomDllImportResolverCompatibilityAliasWorks()
    {
        DllImportResolver dummy = (_, _, _) => nint.Zero;
        var previous = LibgbmDllImporterResolver;
        try
        {
            LibgbmDllImporterResolver = dummy;
#pragma warning disable CS0618 // Testing backwards-compatible alias
            Assert.AreSame(dummy, LibdrmDllImporterResolver);
            LibdrmDllImporterResolver = null;
            Assert.IsNull(LibgbmDllImporterResolver);
#pragma warning restore CS0618
        }
        finally
        {
            LibgbmDllImporterResolver = previous;
        }
    }

    [TestMethod]
    public void CreateDeviceWithInvalidOrNonDrmFdReturnsNull()
    {
        GbmTestHelper.RequireLibgbm();

        var invalidDev = gbm_create_device(-1);
        try
        {
            Assert.AreEqual(nint.Zero, invalidDev.Handle, "gbm_create_device(-1) should return a null handle.");
        }
        finally
        {
            if (invalidDev.Handle != 0)
            {
                gbm_device_destroy(invalidDev);
            }
        }

        // A regular file descriptor is not a DRM device and must fail cleanly
        var tempDir = TestPlatform.CreateTempDirectory("libgbm-non-drm");
        try
        {
            var tempFile = Path.Combine(tempDir, "regular.bin");
            File.WriteAllBytes(tempFile, [1, 2, 3, 4]);
            using var fileHandle = File.OpenHandle(tempFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            bool addedRef = false;
            try
            {
                fileHandle.DangerousAddRef(ref addedRef);
                int fd = (int)fileHandle.DangerousGetHandle();
                var dev = gbm_create_device(fd);
                try
                {
                    Assert.AreEqual(nint.Zero, dev.Handle, "gbm_create_device on a regular file fd should return null.");
                }
                finally
                {
                    if (dev.Handle != 0)
                    {
                        gbm_device_destroy(dev);
                    }
                }
            }
            finally
            {
                if (addedRef)
                {
                    fileHandle.DangerousRelease();
                }
            }
        }
        finally
        {
            TestPlatform.TryDeleteDirectory(tempDir);
        }
    }
}

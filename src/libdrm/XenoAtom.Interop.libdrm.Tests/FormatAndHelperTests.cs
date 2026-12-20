// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libdrm;

/// <summary>
/// Tests libdrm format, FourCC, modifier, connector name, invalid-fd, and utility APIs
/// that do not require an open DRM device file descriptor.
/// </summary>
[TestClass]
public unsafe class FormatAndHelperTests
{
    [TestMethod]
    public void DrmAvailable_ReturnsValidBooleanStatus()
    {
        DrmTestHelper.RequireLibdrm();

        int available = drmAvailable();
        Assert.IsTrue(available is 0 or 1, $"Unexpected drmAvailable() return value: {available}");

        // drmAvailable() specifically probes minor 0 (/dev/dri/card0); only assert == 1 when card0 is accessible on a native kernel.
        if (TestPlatform.RequireDriDevice && File.Exists("/dev/dri/card0"))
        {
            try
            {
                using var card0 = File.OpenHandle("/dev/dri/card0", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                if (!DrmTestHelper.IsDrmIoctlBlockedByEmulator(DrmTestHelper.GetFd(card0)))
                {
                    Assert.AreEqual(1, available, "Expected drmAvailable() == 1 when /dev/dri/card0 is accessible on a native kernel.");
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Non-accessible card0; boolean range assertion above still holds.
            }
        }
    }

    [TestMethod]
    public void DrmGetFormatName_StandardFormats_ReturnExpectedNames()
    {
        DrmTestHelper.RequireLibdrm();

        var cases = new (uint Format, string Expected)[]
        {
            (DRM_FORMAT_INVALID, "INVALID"),
            (DRM_FORMAT_XRGB8888, "XR24"),
            (DRM_FORMAT_ARGB8888, "AR24"),
            (DRM_FORMAT_ABGR8888, "AB24"),
            (DRM_FORMAT_XBGR8888, "XB24"),
            (DRM_FORMAT_RGB565, "RG16"),
            (DRM_FORMAT_BGR565, "BG16"),
            (DRM_FORMAT_RGB888, "RG24"),
            (DRM_FORMAT_BGR888, "BG24"),
            (DRM_FORMAT_NV12, "NV12"),
            (DRM_FORMAT_NV21, "NV21"),
            (DRM_FORMAT_YUV420, "YU12"),
            (DRM_FORMAT_YVU420, "YV12"),
            (DRM_FORMAT_C8, "C8"),
            (DRM_FORMAT_R8, "R8"),
            (DRM_FORMAT_XRGB8888 | DRM_FORMAT_BIG_ENDIAN, "XR24_BE"),
        };

        foreach (var (format, expected) in cases)
        {
            string? managed = drmGetFormatName(format);
            Assert.AreEqual(expected, managed, $"Unexpected managed format name for 0x{format:X8}");

            byte* raw = drmGetFormatName_(format);
            Assert.IsTrue(raw != null, $"Expected non-null raw format name for 0x{format:X8}");
            try
            {
                Assert.AreEqual(expected, DrmTestHelper.ReadNullTerminatedUtf8(raw));
            }
            finally
            {
                drmFree(raw);
            }
        }
    }

    [TestMethod]
    public void DrmGetFormatModifierVendorAndName_StandardAndVendorModifiers_ReturnExpectedStrings()
    {
        DrmTestHelper.RequireLibdrm();

        var cases = new (ulong Modifier, string ExpectedVendor, string ExpectedName)[]
        {
            (DRM_FORMAT_MOD_LINEAR, "NONE", "LINEAR"),
            (DRM_FORMAT_MOD_INVALID, "NONE", "INVALID"),
            (I915_FORMAT_MOD_X_TILED, "INTEL", "X_TILED"),
            (I915_FORMAT_MOD_Y_TILED, "INTEL", "Y_TILED"),
            (I915_FORMAT_MOD_Yf_TILED, "INTEL", "Yf_TILED"),
            (DRM_FORMAT_MOD_BROADCOM_VC4_T_TILED, "BROADCOM", "VC4_T_TILED"),
            (DRM_FORMAT_MOD_NVIDIA_TEGRA_TILED, "NVIDIA", "TEGRA_TILED"),
        };

        foreach (var (modifier, expectedVendor, expectedName) in cases)
        {
            Assert.AreEqual(expectedVendor, drmGetFormatModifierVendor(modifier), $"Vendor mismatch for modifier 0x{modifier:X16}");
            Assert.AreEqual(expectedName, drmGetFormatModifierName(modifier), $"Name mismatch for modifier 0x{modifier:X16}");
        }

        // Verify unknown vendor returns null gracefully without leaking or throwing.
        const ulong unknownModifier = (0xFEUL << 56) | 0x1UL;
        Assert.IsNull(drmGetFormatModifierVendor(unknownModifier));
        Assert.IsNull(drmGetFormatModifierName(unknownModifier));
    }

    [TestMethod]
    public void HeapAllocatedStringHelpers_RepeatedCalls_FreeCleanly()
    {
        DrmTestHelper.RequireLibdrm();

        // Exercise repeated allocation + drmFree cycles to validate there is no double-free or heap corruption.
        for (int i = 0; i < 1000; i++)
        {
            Assert.AreEqual("XR24", drmGetFormatName(DRM_FORMAT_XRGB8888));
            Assert.AreEqual("NONE", drmGetFormatModifierVendor(DRM_FORMAT_MOD_LINEAR));
            Assert.AreEqual("LINEAR", drmGetFormatModifierName(DRM_FORMAT_MOD_LINEAR));
            Assert.IsNull(drmGetFormatModifierVendor((0xFEUL << 56) | (uint)i));
            Assert.IsNull(drmGetFormatModifierName((0xFEUL << 56) | (uint)i));
        }
    }

    [TestMethod]
    public void DrmModeGetConnectorTypeName_AllKnownAndUnknownConnectorTypes()
    {
        DrmTestHelper.RequireLibdrm();

        var cases = new (drm_mode_connector Type, string Expected)[]
        {
            (DRM_MODE_CONNECTOR_Unknown, "Unknown"),
            (DRM_MODE_CONNECTOR_VGA, "VGA"),
            (DRM_MODE_CONNECTOR_DVII, "DVI-I"),
            (DRM_MODE_CONNECTOR_DVID, "DVI-D"),
            (DRM_MODE_CONNECTOR_DVIA, "DVI-A"),
            (DRM_MODE_CONNECTOR_Composite, "Composite"),
            (DRM_MODE_CONNECTOR_SVIDEO, "SVIDEO"),
            (DRM_MODE_CONNECTOR_LVDS, "LVDS"),
            (DRM_MODE_CONNECTOR_Component, "Component"),
            (DRM_MODE_CONNECTOR_9PinDIN, "DIN"),
            (DRM_MODE_CONNECTOR_DisplayPort, "DP"),
            (DRM_MODE_CONNECTOR_HDMIA, "HDMI-A"),
            (DRM_MODE_CONNECTOR_HDMIB, "HDMI-B"),
            (DRM_MODE_CONNECTOR_TV, "TV"),
            (DRM_MODE_CONNECTOR_eDP, "eDP"),
            (DRM_MODE_CONNECTOR_VIRTUAL, "Virtual"),
            (DRM_MODE_CONNECTOR_DSI, "DSI"),
            (DRM_MODE_CONNECTOR_DPI, "DPI"),
            (DRM_MODE_CONNECTOR_WRITEBACK, "Writeback"),
            (DRM_MODE_CONNECTOR_SPI, "SPI"),
            (DRM_MODE_CONNECTOR_USB, "USB"),
        };

        foreach (var (connectorType, expected) in cases)
        {
            string? name = drmModeGetConnectorTypeName((uint)connectorType);
            Assert.AreEqual(expected, name, $"Unexpected connector name for {connectorType}");
        }

        // Unsupported connector types return NULL (static string table, not heap-allocated).
        Assert.IsNull(drmModeGetConnectorTypeName(9999));
        Assert.IsNull(drmModeGetConnectorTypeName(uint.MaxValue));
    }

    [TestMethod]
    public void InvalidFileDescriptorHelpers_BehaveSafely()
    {
        DrmTestHelper.RequireLibdrm();

        Assert.IsTrue(drmGetNodeTypeFromFd(-1) < 0, "drmGetNodeTypeFromFd(-1) should return negative error.");
        Assert.AreEqual(0, drmIsKMS(-1), "drmIsKMS(-1) should return 0.");

        // Note: libdrm implements drmIsMaster(fd) as `drmAuthMagic(fd, 0) != -EACCES`.
        // For fd=-1, drmAuthMagic returns -EBADF (!= -EACCES), so libdrm returns 1.
        int isMasterInvalid = drmIsMaster(-1);
        Assert.IsTrue(isMasterInvalid is 0 or 1, $"Unexpected drmIsMaster(-1) result: {isMasterInvalid}");

        Assert.IsNull(drmGetDeviceNameFromFd(-1));
        Assert.IsNull(drmGetDeviceNameFromFd2(-1));
        Assert.IsNull(drmGetPrimaryDeviceNameFromFd(-1));
        Assert.IsNull(drmGetRenderDeviceNameFromFd(-1));
    }

    [TestMethod]
    public void UtilityRoutines_MallocHashAndRandom_WorkCleanly()
    {
        DrmTestHelper.RequireLibdrm();

        // drmMalloc / drmFree
        byte* mem = (byte*)drmMalloc(128);
        Assert.IsTrue(mem != null, "drmMalloc(128) returned null.");
        try
        {
            for (int i = 0; i < 128; i++)
            {
                mem[i] = (byte)(i ^ 0x5A);
            }
            Assert.AreEqual((byte)(42 ^ 0x5A), mem[42]);
        }
        finally
        {
            drmFree(mem);
        }

        // drmHash*
        void* table = drmHashCreate();
        Assert.IsTrue(table != null, "drmHashCreate() returned null.");
        try
        {
            Assert.AreEqual(0, drmHashInsert(table, 100, (void*)0x1234));
            Assert.AreEqual(0, drmHashInsert(table, 200, (void*)0x5678));

            void* found = null;
            Assert.AreEqual(0, drmHashLookup(table, 100, &found));
            Assert.AreEqual((nint)0x1234, (nint)found);
            Assert.AreEqual(0, drmHashLookup(table, 200, &found));
            Assert.AreEqual((nint)0x5678, (nint)found);
            Assert.AreNotEqual(0, drmHashLookup(table, 999, &found));

            int count = 0;
            nuint key = 0;
            void* val = null;
            if (drmHashFirst(table, &key, &val) == 1)
            {
                do
                {
                    count++;
                }
                while (drmHashNext(table, &key, &val) == 1);
            }
            Assert.AreEqual(2, count);

            Assert.AreEqual(0, drmHashDelete(table, 100));
            Assert.AreNotEqual(0, drmHashLookup(table, 100, &found));
        }
        finally
        {
            Assert.AreEqual(0, drmHashDestroy(table));
        }

        // drmRandom*
        void* rng = drmRandomCreate(12345);
        Assert.IsTrue(rng != null, "drmRandomCreate() returned null.");
        try
        {
            nuint r1 = drmRandom(rng);
            nuint r2 = drmRandom(rng);
            Assert.AreNotEqual(r1, r2);

            double d = drmRandomDouble(rng);
            Assert.IsTrue(d >= 0.0 && d < 1.0, $"drmRandomDouble out of [0, 1): {d}");
        }
        finally
        {
            Assert.AreEqual(0, drmRandomDestroy(rng));
        }
    }
}

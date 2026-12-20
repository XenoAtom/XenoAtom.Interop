// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libdrm;

/// <summary>
/// Verifies that generated libdrm struct sizes, field offsets, and ioctl command numbers match
/// the Linux LP64 (x86_64 and aarch64) C ABI.
/// </summary>
[TestClass]
public unsafe class AbiLayoutTests
{
    [TestMethod]
    public void UserSpaceStructs_MatchLinuxLp64Sizes()
    {
        if (nint.Size != 8)
        {
            Assert.Inconclusive("LP64 struct size checks require a 64-bit runtime.");
        }

        Assert.AreEqual(56, sizeof(drmVersion), nameof(drmVersion));
        Assert.AreEqual(968, sizeof(drmStatsT), nameof(drmStatsT));
        Assert.AreEqual(32, sizeof(drmDevice), nameof(drmDevice));
        Assert.AreEqual(6, sizeof(drmPciBusInfo), nameof(drmPciBusInfo));
        Assert.AreEqual(10, sizeof(drmPciDeviceInfo), nameof(drmPciDeviceInfo));
        Assert.AreEqual(512, sizeof(drmPlatformBusInfo), nameof(drmPlatformBusInfo));
        Assert.AreEqual(512, sizeof(drmFauxBusInfo), nameof(drmFauxBusInfo));
        Assert.AreEqual(40, sizeof(drmEventContext), nameof(drmEventContext));
        Assert.AreEqual(24, sizeof(drmVBlank), nameof(drmVBlank));

        Assert.AreEqual(80, sizeof(drmModeRes), nameof(drmModeRes));
        Assert.AreEqual(68, sizeof(drmModeModeInfo), nameof(drmModeModeInfo));
        Assert.AreEqual(28, sizeof(drmModeFB), nameof(drmModeFB));
        Assert.AreEqual(80, sizeof(drmModeFB2), nameof(drmModeFB2));
        Assert.AreEqual(16, sizeof(drmModePropertyBlobRes), nameof(drmModePropertyBlobRes));
        Assert.AreEqual(88, sizeof(drmModePropertyRes), nameof(drmModePropertyRes));
        Assert.AreEqual(100, sizeof(drmModeCrtc), nameof(drmModeCrtc));
        Assert.AreEqual(20, sizeof(drmModeEncoder), nameof(drmModeEncoder));
        Assert.AreEqual(88, sizeof(drmModeConnector), nameof(drmModeConnector));
        Assert.AreEqual(24, sizeof(drmModeObjectProperties), nameof(drmModeObjectProperties));
        Assert.AreEqual(24, sizeof(drmModeFormatModifierIterator), nameof(drmModeFormatModifierIterator));
        Assert.AreEqual(56, sizeof(drmModePlane), nameof(drmModePlane));
        Assert.AreEqual(16, sizeof(drmModePlaneRes), nameof(drmModePlaneRes));
        Assert.AreEqual(8, sizeof(drmModeAtomicReq), nameof(drmModeAtomicReq));
        Assert.AreEqual(8, sizeof(drmModeAtomicReqPtr), nameof(drmModeAtomicReqPtr));
    }

    [TestMethod]
    public void KernelUapiIoctlStructs_MatchLinuxLp64SizesAndOffsets()
    {
        if (nint.Size != 8)
        {
            Assert.Inconclusive("LP64 struct size checks require a 64-bit runtime.");
        }

        Assert.AreEqual(64, sizeof(drm_version), nameof(drm_version));
        Assert.AreEqual(16, sizeof(drm_unique), nameof(drm_unique));
        Assert.AreEqual(16, sizeof(drm_get_cap), nameof(drm_get_cap));
        Assert.AreEqual(16, sizeof(drm_set_client_cap), nameof(drm_set_client_cap));
        Assert.AreEqual(12, sizeof(drm_prime_handle), nameof(drm_prime_handle));
        Assert.AreEqual(8, sizeof(drm_gem_close), nameof(drm_gem_close));

        Assert.AreEqual(32, sizeof(drm_mode_create_dumb), nameof(drm_mode_create_dumb));
        Assert.AreEqual(16, sizeof(drm_mode_map_dumb), nameof(drm_mode_map_dumb));
        Assert.AreEqual(4, sizeof(drm_mode_destroy_dumb), nameof(drm_mode_destroy_dumb));
        Assert.AreEqual(28, sizeof(drm_mode_fb_cmd), nameof(drm_mode_fb_cmd));
        Assert.AreEqual(104, sizeof(drm_mode_fb_cmd2), nameof(drm_mode_fb_cmd2));
        Assert.AreEqual(64, sizeof(drm_mode_card_res), nameof(drm_mode_card_res));
        Assert.AreEqual(104, sizeof(drm_mode_crtc), nameof(drm_mode_crtc));
        Assert.AreEqual(80, sizeof(drm_mode_get_connector), nameof(drm_mode_get_connector));
        Assert.AreEqual(20, sizeof(drm_mode_get_encoder), nameof(drm_mode_get_encoder));
        Assert.AreEqual(16, sizeof(drm_mode_get_plane_res), nameof(drm_mode_get_plane_res));
        Assert.AreEqual(32, sizeof(drm_mode_get_plane), nameof(drm_mode_get_plane));
        Assert.AreEqual(64, sizeof(drm_mode_get_property), nameof(drm_mode_get_property));
        Assert.AreEqual(40, sizeof(drm_mode_property_enum), nameof(drm_mode_property_enum));
        Assert.AreEqual(32, sizeof(drm_mode_obj_get_properties), nameof(drm_mode_obj_get_properties));
        Assert.AreEqual(16, sizeof(drm_mode_create_blob), nameof(drm_mode_create_blob));
        Assert.AreEqual(4, sizeof(drm_mode_destroy_blob), nameof(drm_mode_destroy_blob));
        Assert.AreEqual(16, sizeof(drm_mode_get_blob), nameof(drm_mode_get_blob));
        Assert.AreEqual(56, sizeof(drm_mode_atomic), nameof(drm_mode_atomic));

        Assert.AreEqual(8, sizeof(drm_syncobj_create), nameof(drm_syncobj_create));
        Assert.AreEqual(8, sizeof(drm_syncobj_destroy), nameof(drm_syncobj_destroy));
        Assert.AreEqual(24, sizeof(drm_syncobj_handle), nameof(drm_syncobj_handle));
        Assert.AreEqual(40, sizeof(drm_syncobj_wait), nameof(drm_syncobj_wait));
        Assert.AreEqual(48, sizeof(drm_syncobj_timeline_wait), nameof(drm_syncobj_timeline_wait));
        Assert.AreEqual(16, sizeof(drm_syncobj_array), nameof(drm_syncobj_array));
        Assert.AreEqual(24, sizeof(drm_syncobj_timeline_array), nameof(drm_syncobj_timeline_array));
        Assert.AreEqual(32, sizeof(drm_syncobj_transfer), nameof(drm_syncobj_transfer));
        Assert.AreEqual(24, sizeof(drm_syncobj_eventfd), nameof(drm_syncobj_eventfd));

        Assert.AreEqual(2200, sizeof(drm_sarea), nameof(drm_sarea));
        Assert.AreEqual(72, sizeof(drm_color_ctm), nameof(drm_color_ctm));
        Assert.AreEqual(32, sizeof(hdr_output_metadata), nameof(hdr_output_metadata));
        Assert.AreEqual(26, sizeof(hdr_metadata_infoframe), nameof(hdr_metadata_infoframe));

        // Representative LP64 field offsets (verifying padding & alignment of pointers and 64-bit members)
        Assert.AreEqual(16, (int)Marshal.OffsetOf<drmVersion>(nameof(drmVersion.name)));
        Assert.AreEqual(24, (int)Marshal.OffsetOf<drm_version>(nameof(drm_version.name)));
        Assert.AreEqual(16, (int)Marshal.OffsetOf<drmDevice>(nameof(drmDevice.businfo)));
        Assert.AreEqual(24, (int)Marshal.OffsetOf<drmDevice>(nameof(drmDevice.deviceinfo)));
        Assert.AreEqual(24, (int)Marshal.OffsetOf<drm_mode_create_dumb>(nameof(drm_mode_create_dumb.size)));
        Assert.AreEqual(8, (int)Marshal.OffsetOf<drm_mode_map_dumb>(nameof(drm_mode_map_dumb.offset)));
        Assert.AreEqual(16, (int)Marshal.OffsetOf<drmModeFB2>(nameof(drmModeFB2.modifier)));
        Assert.AreEqual(72, (int)Marshal.OffsetOf<drm_mode_fb_cmd2>(nameof(drm_mode_fb_cmd2.modifier)));
        Assert.AreEqual(16, (int)Marshal.OffsetOf<drm_syncobj_handle>(nameof(drm_syncobj_handle.point)));
        Assert.AreEqual(32, (int)Marshal.OffsetOf<drm_syncobj_wait>(nameof(drm_syncobj_wait.deadline_nsec)));
    }

    [TestMethod]
    public void IoctlNumbers_MatchCompleteLinuxLp64Encodings()
    {
        if (nint.Size != 8)
        {
            Assert.Inconclusive("LP64 ioctl checks require a 64-bit runtime.");
        }

        // Linux x86_64 & aarch64 generic _IOC(dir, type, nr, size):
        // dir: 0=NONE, 1=WRITE, 2=READ, 3=READ|WRITE
        static nuint Ioc(uint dir, uint nr, int size)
            => (nuint)(((ulong)dir << 30) | ((ulong)(uint)size << 16) | ((ulong)DRM_IOCTL_BASE << 8) | nr);

        static nuint Ior(uint nr, int size) => Ioc(2, nr, size);
        static nuint Iow(uint nr, int size) => Ioc(1, nr, size);
        static nuint Iowr(uint nr, int size) => Ioc(3, nr, size);

        (nuint Expected, nuint Actual, string Name)[] cases =
        [
            (Iowr(0x00, sizeof(drm_version)), DRM_IOCTL_VERSION, nameof(DRM_IOCTL_VERSION)),
            (Iowr(0x01, sizeof(drm_unique)), DRM_IOCTL_GET_UNIQUE, nameof(DRM_IOCTL_GET_UNIQUE)),
            (Ior(0x02, sizeof(drm_auth)), DRM_IOCTL_GET_MAGIC, nameof(DRM_IOCTL_GET_MAGIC)),
            (Iow(0x09, sizeof(drm_gem_close)), DRM_IOCTL_GEM_CLOSE, nameof(DRM_IOCTL_GEM_CLOSE)),
            (Iowr(0x0C, sizeof(drm_get_cap)), DRM_IOCTL_GET_CAP, nameof(DRM_IOCTL_GET_CAP)),
            (Iow(0x0D, sizeof(drm_set_client_cap)), DRM_IOCTL_SET_CLIENT_CAP, nameof(DRM_IOCTL_SET_CLIENT_CAP)),
            (Iowr(0x2D, sizeof(drm_prime_handle)), DRM_IOCTL_PRIME_HANDLE_TO_FD, nameof(DRM_IOCTL_PRIME_HANDLE_TO_FD)),
            (Iowr(0x2E, sizeof(drm_prime_handle)), DRM_IOCTL_PRIME_FD_TO_HANDLE, nameof(DRM_IOCTL_PRIME_FD_TO_HANDLE)),
            (Iowr(0xA0, sizeof(drm_mode_card_res)), DRM_IOCTL_MODE_GETRESOURCES, nameof(DRM_IOCTL_MODE_GETRESOURCES)),
            (Iowr(0xB2, sizeof(drm_mode_create_dumb)), DRM_IOCTL_MODE_CREATE_DUMB, nameof(DRM_IOCTL_MODE_CREATE_DUMB)),
            (Iowr(0xB3, sizeof(drm_mode_map_dumb)), DRM_IOCTL_MODE_MAP_DUMB, nameof(DRM_IOCTL_MODE_MAP_DUMB)),
            (Iowr(0xB4, sizeof(drm_mode_destroy_dumb)), DRM_IOCTL_MODE_DESTROY_DUMB, nameof(DRM_IOCTL_MODE_DESTROY_DUMB)),
            (Iowr(0xB8, sizeof(drm_mode_fb_cmd2)), DRM_IOCTL_MODE_ADDFB2, nameof(DRM_IOCTL_MODE_ADDFB2)),
            (Iowr(0xBC, sizeof(drm_mode_atomic)), DRM_IOCTL_MODE_ATOMIC, nameof(DRM_IOCTL_MODE_ATOMIC)),
            (Iowr(0xBD, sizeof(drm_mode_create_blob)), DRM_IOCTL_MODE_CREATEPROPBLOB, nameof(DRM_IOCTL_MODE_CREATEPROPBLOB)),
            (Iowr(0xBE, sizeof(drm_mode_destroy_blob)), DRM_IOCTL_MODE_DESTROYPROPBLOB, nameof(DRM_IOCTL_MODE_DESTROYPROPBLOB)),
            (Iowr(0xBF, sizeof(drm_syncobj_create)), DRM_IOCTL_SYNCOBJ_CREATE, nameof(DRM_IOCTL_SYNCOBJ_CREATE)),
            (Iowr(0xC0, sizeof(drm_syncobj_destroy)), DRM_IOCTL_SYNCOBJ_DESTROY, nameof(DRM_IOCTL_SYNCOBJ_DESTROY)),
            (Iowr(0xC1, sizeof(drm_syncobj_handle)), DRM_IOCTL_SYNCOBJ_HANDLE_TO_FD, nameof(DRM_IOCTL_SYNCOBJ_HANDLE_TO_FD)),
            (Iowr(0xC2, sizeof(drm_syncobj_handle)), DRM_IOCTL_SYNCOBJ_FD_TO_HANDLE, nameof(DRM_IOCTL_SYNCOBJ_FD_TO_HANDLE)),
            (Iowr(0xC3, sizeof(drm_syncobj_wait)), DRM_IOCTL_SYNCOBJ_WAIT, nameof(DRM_IOCTL_SYNCOBJ_WAIT)),
            (Iowr(0xC4, sizeof(drm_syncobj_array)), DRM_IOCTL_SYNCOBJ_RESET, nameof(DRM_IOCTL_SYNCOBJ_RESET)),
            (Iowr(0xC5, sizeof(drm_syncobj_array)), DRM_IOCTL_SYNCOBJ_SIGNAL, nameof(DRM_IOCTL_SYNCOBJ_SIGNAL)),
            (Iowr(0xCA, sizeof(drm_syncobj_timeline_wait)), DRM_IOCTL_SYNCOBJ_TIMELINE_WAIT, nameof(DRM_IOCTL_SYNCOBJ_TIMELINE_WAIT)),
            (Iowr(0xCB, sizeof(drm_syncobj_timeline_array)), DRM_IOCTL_SYNCOBJ_QUERY, nameof(DRM_IOCTL_SYNCOBJ_QUERY)),
            (Iowr(0xCC, sizeof(drm_syncobj_transfer)), DRM_IOCTL_SYNCOBJ_TRANSFER, nameof(DRM_IOCTL_SYNCOBJ_TRANSFER)),
            (Iowr(0xCD, sizeof(drm_syncobj_timeline_array)), DRM_IOCTL_SYNCOBJ_TIMELINE_SIGNAL, nameof(DRM_IOCTL_SYNCOBJ_TIMELINE_SIGNAL)),
            (Iowr(0xCE, sizeof(drm_mode_fb_cmd2)), DRM_IOCTL_MODE_GETFB2, nameof(DRM_IOCTL_MODE_GETFB2)),
            (Iowr(0xCF, sizeof(drm_syncobj_eventfd)), DRM_IOCTL_SYNCOBJ_EVENTFD, nameof(DRM_IOCTL_SYNCOBJ_EVENTFD)),
        ];

        foreach (var (expected, actual, name) in cases)
        {
            Assert.AreEqual(expected, actual, $"Ioctl encoding mismatch for {name} (expected 0x{(ulong)expected:X8}, actual 0x{(ulong)actual:X8}).");
        }
    }

    [TestMethod]
    public void DrmVersion_StringProperties_HandleEdgeCasesSafely()
    {
        // Default struct: null pointers, zero lengths
        var empty = default(drmVersion);
        Assert.AreEqual(string.Empty, empty.Name);
        Assert.AreEqual(string.Empty, empty.Date);
        Assert.AreEqual(string.Empty, empty.Desc);

        // Null pointers with non-zero lengths
        var nullWithLen = new drmVersion { name = null, name_len = 16, date = null, date_len = 8, desc = null, desc_len = 32 };
        Assert.AreEqual(string.Empty, nullWithLen.Name);
        Assert.AreEqual(string.Empty, nullWithLen.Date);
        Assert.AreEqual(string.Empty, nullWithLen.Desc);

        // Non-null pointers with negative lengths, bounded non-null-terminated UTF-8, and embedded null
        byte[] nonTerminated = Encoding.UTF8.GetBytes("vkms_extra");
        byte[] embeddedNull = Encoding.UTF8.GetBytes("2026\0ignored");
        byte[] validDesc = Encoding.UTF8.GetBytes("Virtual KMS");

        fixed (byte* pName = nonTerminated)
        fixed (byte* pDate = embeddedNull)
        fixed (byte* pDesc = validDesc)
        {
            var negativeLen = new drmVersion { name = pName, name_len = -5, date = pDate, date_len = -1, desc = pDesc, desc_len = 0 };
            Assert.AreEqual(string.Empty, negativeLen.Name);
            Assert.AreEqual(string.Empty, negativeLen.Date);
            Assert.AreEqual(string.Empty, negativeLen.Desc);

            var populated = new drmVersion { name = pName, name_len = 4, date = pDate, date_len = embeddedNull.Length, desc = pDesc, desc_len = validDesc.Length };
            Assert.AreEqual("vkms", populated.Name);
            Assert.AreEqual("2026", populated.Date);
            Assert.AreEqual("Virtual KMS", populated.Desc);
        }
    }

    [TestMethod]
    public void FourCcAndModifierConstants_HaveExpectedValues()
    {
        (uint Expected, uint Actual, string Name)[] fourCcCases =
        [
            (0x34325258u, DRM_FORMAT_XRGB8888, nameof(DRM_FORMAT_XRGB8888)),
            (0x34325241u, DRM_FORMAT_ARGB8888, nameof(DRM_FORMAT_ARGB8888)),
            (0x34324241u, DRM_FORMAT_ABGR8888, nameof(DRM_FORMAT_ABGR8888)),
            (0x36314752u, DRM_FORMAT_RGB565, nameof(DRM_FORMAT_RGB565)),
            (0x3231564Eu, DRM_FORMAT_NV12, nameof(DRM_FORMAT_NV12)),
            (0x32315559u, DRM_FORMAT_YUV420, nameof(DRM_FORMAT_YUV420)),
        ];

        foreach (var (expected, actual, name) in fourCcCases)
        {
            Assert.AreEqual(expected, actual, name);
        }

        (ulong Expected, ulong Actual, string Name)[] modifierCases =
        [
            (0UL, DRM_FORMAT_MOD_LINEAR, nameof(DRM_FORMAT_MOD_LINEAR)),
            (0x00FFFFFFFFFFFFFFUL, DRM_FORMAT_MOD_INVALID, nameof(DRM_FORMAT_MOD_INVALID)),
        ];

        foreach (var (expected, actual, name) in modifierCases)
        {
            Assert.AreEqual(expected, actual, name);
        }
    }
}

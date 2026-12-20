// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libdrm;

/// <summary>
/// Tests KMS mode-setting resource enumeration, property blobs, framebuffer APIs,
/// and the atomic request builder API across both KMS drivers (e.g. vkms) and
/// non-KMS GEM drivers (e.g. vgem).
/// </summary>
[TestClass]
public unsafe class ModeSettingAndAtomicTests
{
    [TestMethod]
    public void AtomicRequestBuilder_AllocAddCursorDuplicateMergeFree()
    {
        DrmTestHelper.RequireLibdrm();

        drmModeAtomicReqPtr req = drmModeAtomicAlloc();
        Assert.IsTrue(req.Value.Handle != 0, "drmModeAtomicAlloc returned null handle.");

        drmModeAtomicReqPtr dup = default;
        drmModeAtomicReqPtr extra = default;
        try
        {
            Assert.AreEqual(0, drmModeAtomicGetCursor(req));

            int c1 = drmModeAtomicAddProperty(req, object_id: 10, property_id: 100, value: 1);
            Assert.AreEqual(1, c1);
            Assert.AreEqual(1, drmModeAtomicGetCursor(req));

            int c2 = drmModeAtomicAddProperty(req, object_id: 10, property_id: 101, value: 2);
            Assert.AreEqual(2, c2);
            Assert.AreEqual(2, drmModeAtomicGetCursor(req));

            int c3 = drmModeAtomicAddProperty(req, object_id: 20, property_id: 200, value: 42);
            Assert.AreEqual(3, c3);
            Assert.AreEqual(3, drmModeAtomicGetCursor(req));

            // Roll back cursor to 2
            drmModeAtomicSetCursor(req, 2);
            Assert.AreEqual(2, drmModeAtomicGetCursor(req));

            // Duplicate request and verify independence
            dup = drmModeAtomicDuplicate(req);
            Assert.IsTrue(dup.Value.Handle != 0, "drmModeAtomicDuplicate returned null handle.");
            Assert.AreNotEqual(req.Value.Handle, dup.Value.Handle);
            Assert.AreEqual(2, drmModeAtomicGetCursor(dup));

            Assert.AreEqual(3, drmModeAtomicAddProperty(dup, object_id: 30, property_id: 300, value: 99));
            Assert.AreEqual(2, drmModeAtomicGetCursor(req), "Mutating duplicate must not affect original.");
            Assert.AreEqual(3, drmModeAtomicGetCursor(dup));

            // Merge another request into req
            extra = drmModeAtomicAlloc();
            Assert.IsTrue(extra.Value.Handle != 0);
            Assert.AreEqual(1, drmModeAtomicAddProperty(extra, object_id: 40, property_id: 400, value: 7));
            Assert.AreEqual(2, drmModeAtomicAddProperty(extra, object_id: 40, property_id: 401, value: 8));

            Assert.AreEqual(0, drmModeAtomicMerge(req, extra), "drmModeAtomicMerge failed.");
            Assert.AreEqual(4, drmModeAtomicGetCursor(req));
        }
        finally
        {
            drmModeAtomicFree(extra);
            drmModeAtomicFree(dup);
            drmModeAtomicFree(req);
            // Freeing a null/default atomic request must be a safe no-op.
            drmModeAtomicFree(default);
        }
    }

    [TestMethod]
    public void DrmModeAddFB2_AndWithModifiers_InvalidFd_ValidatesPointerDecayAbi()
    {
        DrmTestHelper.RequireLibdrm();

        // libdrm dereferences bo_handles/pitches/offsets/modifiers as pointers before issuing the ioctl,
        // so any value-vs-pointer ABI mismatch would immediately crash with SIGSEGV on x64 and arm64.
        uint* invalidHandles = stackalloc uint[4] { 1, 0, 0, 0 };
        uint* invalidPitches = stackalloc uint[4] { 256, 0, 0, 0 };
        uint* invalidOffsets = stackalloc uint[4] { 0, 0, 0, 0 };
        ulong* invalidModifiers = stackalloc ulong[4] { DRM_FORMAT_MOD_LINEAR, 0, 0, 0 };

        uint dummyFbId = 0;
        Assert.IsTrue(
            drmModeAddFB2(-1, 64, 64, DRM_FORMAT_XRGB8888, invalidHandles, invalidPitches, invalidOffsets, &dummyFbId, 0) < 0,
            "drmModeAddFB2(-1, ...) should return negative error cleanly.");
        Assert.IsTrue(
            drmModeAddFB2WithModifiers(-1, 64, 64, DRM_FORMAT_XRGB8888, invalidHandles, invalidPitches, invalidOffsets, invalidModifiers, &dummyFbId, (uint)DRM_MODE_FB_MODIFIERS) < 0,
            "drmModeAddFB2WithModifiers(-1, ...) should return negative error cleanly.");
    }

    [TestMethod]
    public void DrmModeAddFB2_AndWithModifiers_WithDumbBuffer_ExercisesFramebufferLifecycle()
    {
        using var handle = DrmTestHelper.OpenPrimaryDriDevice(out _);
        int fd = DrmTestHelper.GetFd(handle);
        DrmTestHelper.RequireDrmIoctlSupport(fd);

        // Pick framebuffer dimensions compatible with the driver's advertised KMS resource limits when available.
        uint fbWidth = 64;
        uint fbHeight = 64;
        bool hasKmsResources = false;
        drmModeRes* res = drmModeGetResources(fd);
        if (res != null)
        {
            hasKmsResources = true;
            try
            {
                if (res->min_width > 0 && fbWidth < res->min_width)
                {
                    fbWidth = res->min_width;
                }
                if (res->max_width > 0 && fbWidth > res->max_width)
                {
                    fbWidth = res->max_width;
                }
                if (res->min_height > 0 && fbHeight < res->min_height)
                {
                    fbHeight = res->min_height;
                }
                if (res->max_height > 0 && fbHeight > res->max_height)
                {
                    fbHeight = res->max_height;
                }
            }
            finally
            {
                drmModeFreeResources(res);
            }
        }

        uint boHandle = 0;
        uint pitch = 0;
        ulong size = 0;
        int createRc = drmModeCreateDumbBuffer(fd, fbWidth, fbHeight, 32, 0, &boHandle, &pitch, &size);
        if (createRc != 0)
        {
            ulong dumbCap = 0;
            bool advertisesDumb = drmGetCap(fd, DRM_CAP_DUMB_BUFFER, &dumbCap) == 0 && dumbCap != 0;
            if (!advertisesDumb)
            {
                Assert.Inconclusive($"Device does not support dumb buffers (rc={createRc}).");
            }
            Assert.AreEqual(0, createRc, $"Driver advertised DRM_CAP_DUMB_BUFFER=1 but drmModeCreateDumbBuffer failed with {createRc}.");
        }

        try
        {
            uint* handles = stackalloc uint[4] { boHandle, 0, 0, 0 };
            uint* pitches = stackalloc uint[4] { pitch, 0, 0, 0 };
            uint* offsets = stackalloc uint[4] { 0, 0, 0, 0 };
            ulong* modifiers = stackalloc ulong[4] { DRM_FORMAT_MOD_LINEAR, 0, 0, 0 };

            uint fbId = 0;
            int addFbRc = drmModeAddFB2(fd, fbWidth, fbHeight, DRM_FORMAT_XRGB8888, handles, pitches, offsets, &fbId, 0);

            if (addFbRc == 0)
            {
                Assert.IsTrue(fbId != 0, "Expected non-zero framebuffer ID.");
                try
                {
                    drmModeFB2* fb2 = drmModeGetFB2(fd, fbId);
                    Assert.IsTrue(fb2 != null, "drmModeGetFB2 returned null.");
                    try
                    {
                        Assert.AreEqual(fbId, fb2->fb_id);
                        Assert.AreEqual(fbWidth, fb2->width);
                        Assert.AreEqual(fbHeight, fb2->height);
                        Assert.AreEqual(DRM_FORMAT_XRGB8888, fb2->pixel_format);
                        Assert.AreEqual(pitch, fb2->pitches[0]);
                    }
                    finally
                    {
                        // GETFB2 returns newly opened GEM handles for master/CAP_SYS_ADMIN callers;
                        // close every distinct non-zero handle before freeing the drmModeFB2 struct.
                        CloseDistinctFb2Handles(fd, fb2);
                        drmModeFreeFB2(fb2);
                    }
                }
                finally
                {
                    Assert.AreEqual(0, drmModeRmFB(fd, fbId), "drmModeRmFB failed.");
                }

                // Also exercise drmModeAddFB2WithModifiers when modifiers are supported.
                ulong modCap = 0;
                if (drmGetCap(fd, DRM_CAP_ADDFB2_MODIFIERS, &modCap) == 0 && modCap != 0)
                {
                    uint modFbId = 0;
                    int addModRc = drmModeAddFB2WithModifiers(fd, fbWidth, fbHeight, DRM_FORMAT_XRGB8888, handles, pitches, offsets, modifiers, &modFbId, (uint)DRM_MODE_FB_MODIFIERS);
                    if (addModRc == 0)
                    {
                        Assert.IsTrue(modFbId != 0);
                        Assert.AreEqual(0, drmModeRmFB(fd, modFbId));
                    }
                    else
                    {
                        Assert.IsTrue(addModRc < 0, $"Unexpected positive error from drmModeAddFB2WithModifiers: {addModRc}.");
                    }
                }
            }
            else if (hasKmsResources && drmIsKMS(fd) == 1)
            {
                Assert.AreEqual(0, addFbRc, $"drmModeAddFB2 failed on KMS device with {addFbRc}.");
            }
            else
            {
                // Non-KMS driver (e.g. vgem): AddFB2 returns negative error cleanly.
                Assert.IsTrue(addFbRc < 0, $"Expected negative error on non-KMS device, got {addFbRc}.");
            }
        }
        finally
        {
            Assert.AreEqual(0, drmModeDestroyDumbBuffer(fd, boHandle));
        }
    }

    [TestMethod]
    public void DrmModeFreeFunctions_AcceptNullPointers()
    {
        DrmTestHelper.RequireLibdrm();

        drmModeFreeResources(null);
        drmModeFreeCrtc(null);
        drmModeFreeConnector(null);
        drmModeFreeEncoder(null);
        drmModeFreePlane(null);
        drmModeFreePlaneResources(null);
        drmModeFreeProperty(null);
        drmModeFreePropertyBlob(null);
        drmModeFreeObjectProperties(null);
        drmModeFreeFB(null);
        drmModeFreeFB2(null);
        drmModeFreeModeInfo(null);
    }

    [TestMethod]
    public void DrmModeResources_IteratesKmsObjectsOrHandlesNonKmsCleanly()
    {
        using var handle = DrmTestHelper.OpenPrimaryDriDevice(out _);
        int fd = DrmTestHelper.GetFd(handle);
        DrmTestHelper.RequireDrmIoctlSupport(fd);

        int isKms = drmIsKMS(fd);
        Assert.IsTrue(isKms is 0 or 1);

        drmModeRes* res = drmModeGetResources(fd);
        if (res == null)
        {
            // Expected on non-KMS drivers such as vgem.
            Assert.AreEqual(0, isKms, "drmModeGetResources returned null even though drmIsKMS reported 1.");

            drmModePlaneRes* unexpectedPlanes = drmModeGetPlaneResources(fd);
            try
            {
                Assert.IsTrue(unexpectedPlanes == null, "Non-KMS device should return null plane resources.");
            }
            finally
            {
                drmModeFreePlaneResources(unexpectedPlanes);
            }

            // Verify property blob creation fails cleanly on non-KMS drivers.
            byte* blobData = stackalloc byte[4] { 1, 2, 3, 4 };
            uint blobId = 0;
            Assert.IsTrue(drmModeCreatePropertyBlob(fd, blobData, 4, &blobId) < 0);
            return;
        }

        try
        {
            Assert.IsTrue(res->min_width <= res->max_width);
            Assert.IsTrue(res->min_height <= res->max_height);
            Assert.IsTrue(res->count_crtcs >= 0);
            Assert.IsTrue(res->count_connectors >= 0);
            Assert.IsTrue(res->count_encoders >= 0);
            Assert.IsTrue(res->count_fbs >= 0);

            // Iterate CRTCs
            for (int i = 0; i < res->count_crtcs; i++)
            {
                uint crtcId = res->crtcs[i];
                drmModeCrtc* crtc = drmModeGetCrtc(fd, crtcId);
                Assert.IsTrue(crtc != null, $"drmModeGetCrtc({crtcId}) returned null.");
                try
                {
                    Assert.AreEqual(crtcId, crtc->crtc_id);
                    VerifyObjectProperties(fd, crtcId, (uint)DRM_MODE_OBJECT_CRTC);
                }
                finally
                {
                    drmModeFreeCrtc(crtc);
                }
            }

            // Iterate Connectors passively using drmModeGetConnectorCurrent (avoids forced hardware probing).
            for (int i = 0; i < res->count_connectors; i++)
            {
                uint connId = res->connectors[i];
                drmModeConnector* conn = drmModeGetConnectorCurrent(fd, connId);
                Assert.IsTrue(conn != null, $"drmModeGetConnectorCurrent({connId}) returned null.");
                try
                {
                    Assert.AreEqual(connId, conn->connector_id);
                    if ((uint)conn->connector_type <= (uint)DRM_MODE_CONNECTOR_USB)
                    {
                        string? connTypeName = drmModeGetConnectorTypeName((uint)conn->connector_type);
                        Assert.IsNotNull(connTypeName, $"Known connector type {conn->connector_type} returned null name.");
                    }

                    for (int m = 0; m < conn->count_modes; m++)
                    {
                        string modeName = conn->modes[m].Name;
                        Assert.IsFalse(string.IsNullOrEmpty(modeName));
                    }

                    VerifyObjectProperties(fd, connId, (uint)DRM_MODE_OBJECT_CONNECTOR);
                }
                finally
                {
                    drmModeFreeConnector(conn);
                }
            }

            // Iterate Encoders
            for (int i = 0; i < res->count_encoders; i++)
            {
                uint encId = res->encoders[i];
                drmModeEncoder* enc = drmModeGetEncoder(fd, encId);
                Assert.IsTrue(enc != null, $"drmModeGetEncoder({encId}) returned null.");
                try
                {
                    Assert.AreEqual(encId, enc->encoder_id);
                }
                finally
                {
                    drmModeFreeEncoder(enc);
                }
            }

            // Enable universal planes and iterate Planes
            _ = drmSetClientCap(fd, DRM_CLIENT_CAP_UNIVERSAL_PLANES, 1);
            drmModePlaneRes* planeRes = drmModeGetPlaneResources(fd);
            if (planeRes != null)
            {
                try
                {
                    for (uint i = 0; i < planeRes->count_planes; i++)
                    {
                        uint planeId = planeRes->planes[i];
                        drmModePlane* plane = drmModeGetPlane(fd, planeId);
                        Assert.IsTrue(plane != null, $"drmModeGetPlane({planeId}) returned null.");
                        try
                        {
                            Assert.AreEqual(planeId, plane->plane_id);
                            for (uint f = 0; f < plane->count_formats; f++)
                            {
                                string? fmtName = drmGetFormatName(plane->formats[f]);
                                Assert.IsFalse(string.IsNullOrEmpty(fmtName));
                            }

                            VerifyObjectProperties(fd, planeId, (uint)DRM_MODE_OBJECT_PLANE);
                        }
                        finally
                        {
                            drmModeFreePlane(plane);
                        }
                    }
                }
                finally
                {
                    drmModeFreePlaneResources(planeRes);
                }
            }

            // Exercise Property Blobs (create -> get -> compare payload -> destroy)
            byte[] payload = [0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88];
            uint createdBlobId = 0;
            fixed (byte* pPayload = payload)
            {
                Assert.AreEqual(0, drmModeCreatePropertyBlob(fd, pPayload, (nuint)payload.Length, &createdBlobId), "drmModeCreatePropertyBlob failed.");
            }
            Assert.IsTrue(createdBlobId != 0);

            try
            {
                drmModePropertyBlobRes* blob = drmModeGetPropertyBlob(fd, createdBlobId);
                Assert.IsTrue(blob != null, "drmModeGetPropertyBlob returned null.");
                try
                {
                    Assert.AreEqual(createdBlobId, blob->id);
                    Assert.AreEqual((uint)payload.Length, blob->length);
                    Assert.IsTrue(blob->data != null);
                    var actual = new ReadOnlySpan<byte>(blob->data, (int)blob->length);
                    CollectionAssert.AreEqual(payload, actual.ToArray());
                }
                finally
                {
                    drmModeFreePropertyBlob(blob);
                }
            }
            finally
            {
                Assert.AreEqual(0, drmModeDestroyPropertyBlob(fd, createdBlobId), "drmModeDestroyPropertyBlob failed.");
            }
        }
        finally
        {
            drmModeFreeResources(res);
        }
    }

    private static void CloseDistinctFb2Handles(int fd, drmModeFB2* fb2)
    {
        for (int i = 0; i < 4; i++)
        {
            uint h = fb2->handles[i];
            if (h == 0)
            {
                continue;
            }

            bool duplicate = false;
            for (int j = 0; j < i; j++)
            {
                if (fb2->handles[j] == h)
                {
                    duplicate = true;
                    break;
                }
            }

            if (!duplicate)
            {
                _ = drmCloseBufferHandle(fd, h);
            }
        }
    }

    private static void VerifyObjectProperties(int fd, uint objectId, uint objectType)
    {
        drmModeObjectProperties* props = drmModeObjectGetProperties(fd, objectId, objectType);
        if (props == null)
        {
            return;
        }

        try
        {
            for (uint i = 0; i < props->count_props; i++)
            {
                uint propId = props->props[i];
                drmModePropertyRes* prop = drmModeGetProperty(fd, propId);
                Assert.IsTrue(prop != null, $"drmModeGetProperty({propId}) returned null.");
                try
                {
                    Assert.AreEqual(propId, prop->prop_id);
                    Assert.IsFalse(string.IsNullOrEmpty(prop->Name), $"Property {propId} had empty name.");
                }
                finally
                {
                    drmModeFreeProperty(prop);
                }
            }
        }
        finally
        {
            drmModeFreeObjectProperties(props);
        }
    }
}

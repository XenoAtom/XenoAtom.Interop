// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libdrm;

/// <summary>
/// Tests real kernel dumb buffer allocation/mapping, GEM ioctls, PRIME DMA-BUF export/import
/// round-trips, and drmIoctl error handling.
/// </summary>
[TestClass]
public unsafe class DumbBufferAndPrimeTests
{
    private const uint TestWidth = 64;
    private const uint TestHeight = 64;
    private const uint TestBpp = 32;

    [TestMethod]
    public void DumbBuffer_HighLevelApi_CreateMapWriteReadDestroy()
    {
        using var handle = DrmTestHelper.OpenPrimaryDriDevice(out _);
        int fd = DrmTestHelper.GetFd(handle);
        DrmTestHelper.RequireDrmIoctlSupport(fd);

        uint boHandle = 0;
        uint pitch = 0;
        ulong size = 0;
        int createRc = drmModeCreateDumbBuffer(fd, TestWidth, TestHeight, TestBpp, 0, &boHandle, &pitch, &size);
        if (createRc != 0 && !SupportsDumbBuffers(fd))
        {
            Assert.Inconclusive($"Device does not support dumb buffers (rc={createRc}).");
        }

        Assert.AreEqual(0, createRc, $"drmModeCreateDumbBuffer failed with {createRc}.");
        Assert.IsTrue(boHandle != 0, "Expected non-zero GEM buffer handle.");
        Assert.IsTrue(pitch >= TestWidth * (TestBpp / 8), $"Pitch {pitch} is smaller than row width.");
        Assert.IsTrue(size >= (ulong)pitch * TestHeight, $"Size {size} is smaller than pitch * height.");

        try
        {
            ulong offset = 0;
            Assert.AreEqual(0, drmModeMapDumbBuffer(fd, boHandle, &offset), "drmModeMapDumbBuffer failed.");

            void* mapped = DrmTestHelper.Mmap(null, checked((nuint)size), DrmTestHelper.PROT_READ | DrmTestHelper.PROT_WRITE, DrmTestHelper.MAP_SHARED, fd, checked((long)offset));
            Assert.AreNotEqual(DrmTestHelper.MAP_FAILED, (nint)mapped, "mmap on dumb buffer failed.");
            try
            {
                // Write a deterministic XRGB8888 pixel pattern and verify read-back.
                uint* pixels = (uint*)mapped;
                uint stridePixels = pitch / 4;
                for (uint y = 0; y < TestHeight; y++)
                {
                    for (uint x = 0; x < TestWidth; x++)
                    {
                        pixels[y * stridePixels + x] = 0xFF000000u | (y << 16) | (x << 8) | ((x ^ y) & 0xFFu);
                    }
                }

                for (uint y = 0; y < TestHeight; y++)
                {
                    for (uint x = 0; x < TestWidth; x++)
                    {
                        uint expected = 0xFF000000u | (y << 16) | (x << 8) | ((x ^ y) & 0xFFu);
                        Assert.AreEqual(expected, pixels[y * stridePixels + x], $"Pixel mismatch at ({x},{y}).");
                    }
                }
            }
            finally
            {
                Assert.AreEqual(0, DrmTestHelper.Munmap(mapped, checked((nuint)size)), "munmap failed.");
            }
        }
        finally
        {
            Assert.AreEqual(0, drmModeDestroyDumbBuffer(fd, boHandle), "drmModeDestroyDumbBuffer failed.");
        }
    }

    [TestMethod]
    public void DumbBuffer_RawIoctls_CreateMapWriteReadDestroy()
    {
        using var handle = DrmTestHelper.OpenPrimaryDriDevice(out _);
        int fd = DrmTestHelper.GetFd(handle);
        DrmTestHelper.RequireDrmIoctlSupport(fd);

        var create = new drm_mode_create_dumb
        {
            width = TestWidth,
            height = TestHeight,
            bpp = TestBpp,
            flags = 0,
        };

        int rc = drmIoctl(fd, DRM_IOCTL_MODE_CREATE_DUMB, &create);
        if (rc != 0 && !SupportsDumbBuffers(fd))
        {
            Assert.Inconclusive($"Device does not support DRM_IOCTL_MODE_CREATE_DUMB (rc={rc}).");
        }

        Assert.AreEqual(0, rc, $"DRM_IOCTL_MODE_CREATE_DUMB failed with {rc}.");
        Assert.IsTrue(create.handle != 0);
        Assert.IsTrue(create.pitch >= TestWidth * 4);
        Assert.IsTrue(create.size >= (ulong)create.pitch * TestHeight);

        try
        {
            var mapReq = new drm_mode_map_dumb
            {
                handle = create.handle,
            };
            Assert.AreEqual(0, drmIoctl(fd, DRM_IOCTL_MODE_MAP_DUMB, &mapReq), "DRM_IOCTL_MODE_MAP_DUMB failed.");

            void* mapped = DrmTestHelper.Mmap(null, checked((nuint)create.size), DrmTestHelper.PROT_READ | DrmTestHelper.PROT_WRITE, DrmTestHelper.MAP_SHARED, fd, checked((long)mapReq.offset));
            Assert.AreNotEqual(DrmTestHelper.MAP_FAILED, (nint)mapped, "mmap failed.");
            try
            {
                var span = new Span<byte>(mapped, checked((int)create.size));
                span.Fill(0xA5);
                Assert.AreEqual((byte)0xA5, span[0]);
                Assert.AreEqual((byte)0xA5, span[^1]);
            }
            finally
            {
                Assert.AreEqual(0, DrmTestHelper.Munmap(mapped, checked((nuint)create.size)));
            }
        }
        finally
        {
            var destroy = new drm_mode_destroy_dumb { handle = create.handle };
            Assert.AreEqual(0, drmIoctl(fd, DRM_IOCTL_MODE_DESTROY_DUMB, &destroy), "DRM_IOCTL_MODE_DESTROY_DUMB failed.");
        }
    }

    [TestMethod]
    public void PrimeDmaBuf_SameFdAndCrossFdRoundTrip_SharesPixelData()
    {
        using var handle1 = DrmTestHelper.OpenPrimaryDriDevice(out string devicePath);
        int fd1 = DrmTestHelper.GetFd(handle1);
        DrmTestHelper.RequireDrmIoctlSupport(fd1);

        ulong primeCap = 0;
        Assert.AreEqual(0, drmGetCap(fd1, DRM_CAP_PRIME, &primeCap));
        if ((primeCap & (DrmTestHelper.DRM_PRIME_CAP_EXPORT | DrmTestHelper.DRM_PRIME_CAP_IMPORT)) !=
            (DrmTestHelper.DRM_PRIME_CAP_EXPORT | DrmTestHelper.DRM_PRIME_CAP_IMPORT))
        {
            Assert.Inconclusive($"Device does not advertise both PRIME import and export (cap=0x{primeCap:X}).");
        }

        uint boHandle = 0;
        uint pitch = 0;
        ulong size = 0;
        int createRc = drmModeCreateDumbBuffer(fd1, TestWidth, TestHeight, TestBpp, 0, &boHandle, &pitch, &size);
        if (createRc != 0 && !SupportsDumbBuffers(fd1))
        {
            Assert.Inconclusive($"Device does not support dumb buffers (rc={createRc}).");
        }

        Assert.AreEqual(0, createRc, $"drmModeCreateDumbBuffer failed with {createRc}.");

        try
        {
            // Write a known sentinel pattern into the buffer through fd1.
            ulong offset1 = 0;
            Assert.AreEqual(0, drmModeMapDumbBuffer(fd1, boHandle, &offset1));
            void* map1 = DrmTestHelper.Mmap(null, checked((nuint)size), DrmTestHelper.PROT_READ | DrmTestHelper.PROT_WRITE, DrmTestHelper.MAP_SHARED, fd1, checked((long)offset1));
            Assert.AreNotEqual(DrmTestHelper.MAP_FAILED, (nint)map1);
            try
            {
                uint* p1 = (uint*)map1;
                p1[0] = 0xCAFEBABEu;
                p1[1] = 0x12345678u;
                p1[63] = 0xDEADC0DEu;
            }
            finally
            {
                Assert.AreEqual(0, DrmTestHelper.Munmap(map1, checked((nuint)size)));
            }

            // Export GEM handle to a real DMA-BUF file descriptor.
            int primeFd = -1;
            int exportRc = drmPrimeHandleToFD(fd1, boHandle, DrmTestHelper.DRM_CLOEXEC | DrmTestHelper.DRM_RDWR, &primeFd);
            Assert.AreEqual(0, exportRc, $"drmPrimeHandleToFD failed with {exportRc}.");
            Assert.IsTrue(primeFd >= 0, $"Expected valid dma-buf fd, got {primeFd}.");

            try
            {
                // Round-trip on the SAME DRM fd must return the exact same GEM handle.
                uint sameFdImported = 0;
                Assert.AreEqual(0, drmPrimeFDToHandle(fd1, primeFd, &sameFdImported), "drmPrimeFDToHandle on same fd failed.");
                Assert.AreEqual(boHandle, sameFdImported, "Same-fd PRIME round-trip must return the original GEM handle.");

                // Round-trip on a SECOND independent open fd of the same DRM device.
                using var handle2 = File.OpenHandle(devicePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                int fd2 = DrmTestHelper.GetFd(handle2);

                uint importedHandle2 = 0;
                Assert.AreEqual(0, drmPrimeFDToHandle(fd2, primeFd, &importedHandle2), "drmPrimeFDToHandle on second fd failed.");
                Assert.IsTrue(importedHandle2 != 0, "Expected non-zero imported GEM handle on second fd.");

                try
                {
                    // Map the imported handle on fd2 and verify we see the exact sentinel pixels written via fd1.
                    ulong offset2 = 0;
                    int map2Rc = drmModeMapDumbBuffer(fd2, importedHandle2, &offset2);
                    Assert.AreEqual(0, map2Rc, $"drmModeMapDumbBuffer on imported handle failed with {map2Rc}.");

                    void* map2 = DrmTestHelper.Mmap(null, checked((nuint)size), DrmTestHelper.PROT_READ | DrmTestHelper.PROT_WRITE, DrmTestHelper.MAP_SHARED, fd2, checked((long)offset2));
                    Assert.AreNotEqual(DrmTestHelper.MAP_FAILED, (nint)map2, "mmap on imported PRIME handle failed.");
                    try
                    {
                        uint* p2 = (uint*)map2;
                        Assert.AreEqual(0xCAFEBABEu, p2[0]);
                        Assert.AreEqual(0x12345678u, p2[1]);
                        Assert.AreEqual(0xDEADC0DEu, p2[63]);
                    }
                    finally
                    {
                        Assert.AreEqual(0, DrmTestHelper.Munmap(map2, checked((nuint)size)));
                    }
                }
                finally
                {
                    Assert.AreEqual(0, drmCloseBufferHandle(fd2, importedHandle2), "drmCloseBufferHandle failed.");
                }
            }
            finally
            {
                Assert.AreEqual(0, DrmTestHelper.CloseFd(primeFd), "close(primeFd) failed.");
            }
        }
        finally
        {
            Assert.AreEqual(0, drmModeDestroyDumbBuffer(fd1, boHandle));
        }
    }

    [TestMethod]
    public void PrimeDmaBuf_RawIoctls_ExportAndImport()
    {
        using var handle = DrmTestHelper.OpenPrimaryDriDevice(out _);
        int fd = DrmTestHelper.GetFd(handle);
        DrmTestHelper.RequireDrmIoctlSupport(fd);

        ulong primeCap = 0;
        Assert.AreEqual(0, drmGetCap(fd, DRM_CAP_PRIME, &primeCap));
        if ((primeCap & (DrmTestHelper.DRM_PRIME_CAP_EXPORT | DrmTestHelper.DRM_PRIME_CAP_IMPORT)) !=
            (DrmTestHelper.DRM_PRIME_CAP_EXPORT | DrmTestHelper.DRM_PRIME_CAP_IMPORT))
        {
            Assert.Inconclusive($"Device does not advertise both PRIME import and export (cap=0x{primeCap:X}).");
        }

        uint boHandle = 0;
        uint pitch = 0;
        ulong size = 0;
        int createRc = drmModeCreateDumbBuffer(fd, TestWidth, TestHeight, TestBpp, 0, &boHandle, &pitch, &size);
        if (createRc != 0 && !SupportsDumbBuffers(fd))
        {
            Assert.Inconclusive($"Device does not support dumb buffers (rc={createRc}).");
        }
        Assert.AreEqual(0, createRc);

        try
        {
            var exportArgs = new drm_prime_handle
            {
                handle = boHandle,
                flags = DrmTestHelper.DRM_CLOEXEC | DrmTestHelper.DRM_RDWR,
                fd = -1,
            };

            Assert.AreEqual(0, drmIoctl(fd, DRM_IOCTL_PRIME_HANDLE_TO_FD, &exportArgs), "DRM_IOCTL_PRIME_HANDLE_TO_FD failed.");
            Assert.IsTrue(exportArgs.fd >= 0);

            try
            {
                var importArgs = new drm_prime_handle
                {
                    fd = exportArgs.fd,
                };
                Assert.AreEqual(0, drmIoctl(fd, DRM_IOCTL_PRIME_FD_TO_HANDLE, &importArgs), "DRM_IOCTL_PRIME_FD_TO_HANDLE failed.");
                Assert.AreEqual(boHandle, importArgs.handle);
            }
            finally
            {
                Assert.AreEqual(0, DrmTestHelper.CloseFd(exportArgs.fd));
            }
        }
        finally
        {
            var gemClose = new drm_gem_close { handle = boHandle };
            Assert.AreEqual(0, drmIoctl(fd, DRM_IOCTL_GEM_CLOSE, &gemClose), "DRM_IOCTL_GEM_CLOSE failed.");
        }
    }

    [TestMethod]
    public void DrmIoctl_ErrorHandling_InvalidFdAndInvalidRequest()
    {
        using var handle = DrmTestHelper.OpenDriDevice(out _);
        int fd = DrmTestHelper.GetFd(handle);

        // Invalid fd (-1 -> EBADF)
        var ver = default(drm_version);
        Assert.AreEqual(-1, drmIoctl(-1, DRM_IOCTL_VERSION, &ver), "drmIoctl on fd=-1 should return -1.");

        // Bogus ioctl request on a valid DRM fd
        Assert.AreEqual(-1, drmIoctl(fd, 0xFFFFFFFFu, null), "drmIoctl with invalid request should return -1.");

        // High-level dumb buffer error handling
        uint dummyHandle = 0;
        uint dummyPitch = 0;
        ulong dummySize = 0;
        Assert.IsTrue(drmModeCreateDumbBuffer(-1, 64, 64, 32, 0, &dummyHandle, &dummyPitch, &dummySize) < 0);
        Assert.IsTrue(drmModeDestroyDumbBuffer(fd, 0xDEADBEEFu) < 0);
    }

    private static bool SupportsDumbBuffers(int fd)
    {
        ulong cap = 0;
        return drmGetCap(fd, DRM_CAP_DUMB_BUFFER, &cap) == 0 && cap != 0;
    }
}

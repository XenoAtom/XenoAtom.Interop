// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libgbm;

[TestClass]
public unsafe class SurfaceTests
{
    // Note: In Mesa's dri_gbm backend (libgbm.so.1 + dri_gbm.so), surface buffer-queue callbacks
    // (gbm_surface_lock_front_buffer, gbm_surface_release_buffer, gbm_surface_has_free_buffers)
    // are NULL in gbm_device->v0 until EGL's DRM platform (eglGetDisplay/eglInitialize) attaches
    // to the gbm_device. Without EGL initialized, calling gbm_surface_has_free_buffers jumps
    // through a NULL function pointer inside libgbm.so.1. These tests exercise the complete
    // EGL-independent gbm_surface lifecycle (create, create_with_modifiers, create_with_modifiers2,
    // error handling, and destroy).

    [TestMethod]
    public void SurfaceCreateAndDestroy()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        var surface = gbm_surface_create(dev, 640, 480, GBM_FORMAT_XRGB8888, (uint)(GBM_BO_USE_SCANOUT | GBM_BO_USE_RENDERING));
        if (surface.Handle == 0)
        {
            surface = gbm_surface_create(dev, 640, 480, GBM_FORMAT_XRGB8888, (uint)GBM_BO_USE_RENDERING);
        }

        Assert.AreNotEqual(nint.Zero, surface.Handle, "gbm_surface_create returned null for 640x480 XRGB8888.");
        using var surfaceScope = new GbmSurfaceScope(surface);

        // Also test ARGB8888 and legacy GBM_BO_FORMAT_* enum values
        var argbSurface = gbm_surface_create(dev, 320, 240, GBM_FORMAT_ARGB8888, (uint)GBM_BO_USE_RENDERING);
        Assert.AreNotEqual(nint.Zero, argbSurface.Handle, "gbm_surface_create returned null for 320x240 ARGB8888.");
        using var argbScope = new GbmSurfaceScope(argbSurface);

        var legacySurface = gbm_surface_create(dev, 128, 128, (uint)GBM_BO_FORMAT_XRGB8888, (uint)GBM_BO_USE_RENDERING);
        Assert.AreNotEqual(nint.Zero, legacySurface.Handle, "gbm_surface_create returned null for legacy GBM_BO_FORMAT_XRGB8888.");
        using var legacyScope = new GbmSurfaceScope(legacySurface);

        Assert.AreNotEqual(surface, argbSurface);
        Assert.AreNotEqual(argbSurface, legacySurface);
    }

    [TestMethod]
    public void SurfaceCreateWithModifiersAndModifiers2()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        ulong* modifiers = stackalloc ulong[1];
        modifiers[0] = GbmTestHelper.DRM_FORMAT_MOD_LINEAR;

        var surface1 = gbm_surface_create_with_modifiers(dev, 320, 240, GBM_FORMAT_ARGB8888, modifiers, 1);
        Assert.AreNotEqual(nint.Zero, surface1.Handle, "gbm_surface_create_with_modifiers(DRM_FORMAT_MOD_LINEAR) returned null.");
        using (new GbmSurfaceScope(surface1))
        {
            Assert.AreNotEqual(nint.Zero, surface1.Handle);
        }

        var surface2 = gbm_surface_create_with_modifiers2(dev, 256, 256, GBM_FORMAT_XRGB8888, modifiers, 1, (uint)GBM_BO_USE_RENDERING);
        Assert.AreNotEqual(nint.Zero, surface2.Handle, "gbm_surface_create_with_modifiers2(DRM_FORMAT_MOD_LINEAR, RENDERING) returned null.");
        using (new GbmSurfaceScope(surface2))
        {
            Assert.AreNotEqual(nint.Zero, surface2.Handle);
        }

        var surface3 = gbm_surface_create_with_modifiers2(dev, 640, 480, GBM_FORMAT_XRGB8888, modifiers, 1, (uint)(GBM_BO_USE_SCANOUT | GBM_BO_USE_RENDERING));
        if (surface3.Handle != 0)
        {
            using var s3Scope = new GbmSurfaceScope(surface3);
            Assert.AreNotEqual(nint.Zero, s3Scope.Surface.Handle);
        }
    }

    [TestMethod]
    public void SurfaceCreateWithInvalidArgumentsReturnsNull()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        // Both modifier-pointer/count mismatch cases must be rejected cleanly
        ulong* modifiers = stackalloc ulong[1];
        modifiers[0] = GbmTestHelper.DRM_FORMAT_MOD_LINEAR;

        using (var invalidNullMods = new GbmSurfaceScope(gbm_surface_create_with_modifiers(dev, 128, 128, GBM_FORMAT_ARGB8888, null, 1)))
        {
            Assert.AreEqual(nint.Zero, invalidNullMods.Surface.Handle, "Expected null surface when modifiers pointer is null with count > 0.");
        }

        using (var invalidZeroCount = new GbmSurfaceScope(gbm_surface_create_with_modifiers(dev, 128, 128, GBM_FORMAT_ARGB8888, modifiers, 0)))
        {
            Assert.AreEqual(nint.Zero, invalidZeroCount.Surface.Handle, "Expected null surface when modifiers pointer is non-null with count == 0.");
        }

        // Specifying GBM_BO_USE_LINEAR alongside explicit modifiers is explicitly forbidden by GBM
        using (var conflictingLinear = new GbmSurfaceScope(gbm_surface_create_with_modifiers2(dev, 128, 128, GBM_FORMAT_ARGB8888, modifiers, 1, (uint)GBM_BO_USE_LINEAR)))
        {
            Assert.AreEqual(nint.Zero, conflictingLinear.Surface.Handle, "Expected null surface when GBM_BO_USE_LINEAR is combined with explicit modifiers.");
        }
    }

    [TestMethod]
    public void SurfaceCreateMultipleConcurrentlyAndDestroy()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        gbm_surface s1 = default;
        gbm_surface s2 = default;
        gbm_surface s3 = default;

        try
        {
            s1 = gbm_surface_create(dev, 128, 128, GBM_FORMAT_ARGB8888, (uint)GBM_BO_USE_RENDERING);
            s2 = gbm_surface_create(dev, 256, 128, GBM_FORMAT_XRGB8888, (uint)GBM_BO_USE_RENDERING);
            s3 = gbm_surface_create(dev, 512, 256, GBM_FORMAT_ARGB8888, (uint)GBM_BO_USE_RENDERING);

            Assert.AreNotEqual(nint.Zero, s1.Handle);
            Assert.AreNotEqual(nint.Zero, s2.Handle);
            Assert.AreNotEqual(nint.Zero, s3.Handle);
            Assert.AreNotEqual(s1, s2);
            Assert.AreNotEqual(s2, s3);
            Assert.AreNotEqual(s1, s3);

            // Destroy in non-LIFO order to ensure independent surface allocations
            gbm_surface_destroy(s2);
            s2 = default;
            gbm_surface_destroy(s1);
            s1 = default;
            gbm_surface_destroy(s3);
            s3 = default;
        }
        finally
        {
            if (s3.Handle != 0) gbm_surface_destroy(s3);
            if (s2.Handle != 0) gbm_surface_destroy(s2);
            if (s1.Handle != 0) gbm_surface_destroy(s1);
        }
    }
}

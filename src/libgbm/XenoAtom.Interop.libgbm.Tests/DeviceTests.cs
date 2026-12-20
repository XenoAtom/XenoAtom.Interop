// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libgbm;

[TestClass]
public unsafe class DeviceTests
{
    [TestMethod]
    public void CreateAndInspectDeviceOnDriNodes()
    {
        GbmTestHelper.RequireLibgbm();
        TestPlatform.RequireDriDevicePath();

        var devices = GbmTestHelper.EnumerateDriDevices();
        Assert.IsTrue(devices.Length > 0, "Expected at least one /dev/dri node.");

        int succeeded = 0;
        var summary = new List<string>();

        foreach (var path in devices)
        {
            using var deviceScope = GbmTestHelper.TryOpenSpecificDevice(path, out var failure);
            if (deviceScope is null)
            {
                summary.Add(failure ?? $"{path}: failed");
                continue;
            }

            var dev = deviceScope.Device;
            succeeded++;
            Assert.AreEqual(deviceScope.Fd, gbm_device_get_fd(dev), $"gbm_device_get_fd mismatch on {path}");

            string backendName = gbm_device_get_backend_name(dev);
            Assert.IsFalse(string.IsNullOrWhiteSpace(backendName), $"Backend name was empty on {path}");

            byte* rawBackendName = gbm_device_get_backend_name_(dev);
            Assert.IsTrue(rawBackendName != null, $"gbm_device_get_backend_name_ returned null on {path}");
            Assert.AreEqual(backendName, Marshal.PtrToStringUTF8((nint)rawBackendName));

            summary.Add($"{path}: backend='{backendName}' fd={deviceScope.Fd}");
        }

        Console.WriteLine($"DRI device probe: {string.Join(", ", summary)}");
        Assert.IsTrue(succeeded > 0, $"gbm_create_device failed on all DRI nodes: {string.Join("; ", summary)}");
    }

    [TestMethod]
    public void DeviceLifecycleRepeatedCreateDestroy()
    {
        for (int i = 0; i < 5; i++)
        {
            using var scope = GbmTestHelper.OpenDevice();
            Assert.AreNotEqual(nint.Zero, scope.Device.Handle);
            Assert.AreEqual(scope.Fd, gbm_device_get_fd(scope.Device));
            string backend = gbm_device_get_backend_name(scope.Device);
            Assert.IsFalse(string.IsNullOrWhiteSpace(backend));
        }
    }

    [TestMethod]
    public void DeviceIsFormatSupportedMatrix()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        // Invalid format must never be reported as supported
        Assert.AreEqual(0, gbm_device_is_format_supported(dev, 0xDEADBEEFu, (uint)GBM_BO_USE_RENDERING));
        Assert.AreEqual(0, gbm_device_is_format_supported(dev, 0xDEADBEEFu, (uint)GBM_BO_USE_LINEAR));
        Assert.AreEqual(0, gbm_device_is_format_supported(dev, 0xDEADBEEFu, (uint)GBM_BO_USE_SCANOUT));

        // Core 32-bit RGB formats should be supported for rendering and/or linear allocation
        int xrgbRendering = gbm_device_is_format_supported(dev, GBM_FORMAT_XRGB8888, (uint)GBM_BO_USE_RENDERING);
        int argbRendering = gbm_device_is_format_supported(dev, GBM_FORMAT_ARGB8888, (uint)GBM_BO_USE_RENDERING);
        int xrgbLinear = gbm_device_is_format_supported(dev, GBM_FORMAT_XRGB8888, (uint)GBM_BO_USE_LINEAR);
        int argbLinear = gbm_device_is_format_supported(dev, GBM_FORMAT_ARGB8888, (uint)GBM_BO_USE_LINEAR);

        Assert.AreNotEqual(0, xrgbRendering, "Expected GBM_FORMAT_XRGB8888 with GBM_BO_USE_RENDERING to be supported.");
        Assert.AreNotEqual(0, argbRendering, "Expected GBM_FORMAT_ARGB8888 with GBM_BO_USE_RENDERING to be supported.");
        Assert.AreNotEqual(0, xrgbLinear, "Expected GBM_FORMAT_XRGB8888 with GBM_BO_USE_LINEAR to be supported.");
        Assert.AreNotEqual(0, argbLinear, "Expected GBM_FORMAT_ARGB8888 with GBM_BO_USE_LINEAR to be supported.");

        // Legacy GBM_BO_FORMAT_* values must match their canonical FourCC counterparts
        Assert.AreEqual(xrgbRendering != 0, gbm_device_is_format_supported(dev, (uint)GBM_BO_FORMAT_XRGB8888, (uint)GBM_BO_USE_RENDERING) != 0);
        Assert.AreEqual(argbRendering != 0, gbm_device_is_format_supported(dev, (uint)GBM_BO_FORMAT_ARGB8888, (uint)GBM_BO_USE_RENDERING) != 0);

        // Probe broader format x flag matrix without crashing
        uint[] formats = [GBM_FORMAT_XRGB8888, GBM_FORMAT_ARGB8888, GBM_FORMAT_ABGR8888, GBM_FORMAT_XBGR8888, GBM_FORMAT_RGB565];
        gbm_bo_flags[] flagSets =
        [
            GBM_BO_USE_SCANOUT,
            GBM_BO_USE_RENDERING,
            GBM_BO_USE_LINEAR,
            GBM_BO_USE_WRITE,
            GBM_BO_USE_SCANOUT | GBM_BO_USE_RENDERING,
            GBM_BO_USE_LINEAR | GBM_BO_USE_WRITE,
            GBM_BO_USE_CURSOR | GBM_BO_USE_WRITE,
        ];

        int supportedCount = 0;
        foreach (var fmt in formats)
        {
            foreach (var flags in flagSets)
            {
                int supported = gbm_device_is_format_supported(dev, fmt, (uint)flags);
                if (supported != 0)
                {
                    supportedCount++;
                }
            }
        }

        Assert.IsTrue(supportedCount >= 4, $"Expected multiple supported format/flag combinations, got {supportedCount}.");
    }

    [TestMethod]
    public void DeviceGetFormatModifierPlaneCount()
    {
        using var scope = GbmTestHelper.OpenDevice();
        var dev = scope.Device;

        int xrgbPlanes = gbm_device_get_format_modifier_plane_count(dev, GBM_FORMAT_XRGB8888, GbmTestHelper.DRM_FORMAT_MOD_LINEAR);
        int argbPlanes = gbm_device_get_format_modifier_plane_count(dev, GBM_FORMAT_ARGB8888, GbmTestHelper.DRM_FORMAT_MOD_LINEAR);
        int invalidPlanes = gbm_device_get_format_modifier_plane_count(dev, 0xDEADBEEFu, GbmTestHelper.DRM_FORMAT_MOD_LINEAR);

        Console.WriteLine($"Modifier plane counts (LINEAR): XRGB8888={xrgbPlanes}, ARGB8888={argbPlanes}, INVALID={invalidPlanes}");

        // Single-plane RGB formats with DRM_FORMAT_MOD_LINEAR report 1 plane on Mesa dri_gbm
        // (other drivers that do not support modifier queries may return -1 or 0).
        if (TestPlatform.IsAlpineTestEnvironment)
        {
            Assert.AreEqual(1, xrgbPlanes, $"Expected 1 plane for XRGB8888 LINEAR, got {xrgbPlanes}");
            Assert.AreEqual(1, argbPlanes, $"Expected 1 plane for ARGB8888 LINEAR, got {argbPlanes}");
        }
        else
        {
            Assert.IsTrue(xrgbPlanes is -1 or 0 or 1, $"Unexpected plane count for XRGB8888 LINEAR: {xrgbPlanes}");
            Assert.IsTrue(argbPlanes is -1 or 0 or 1, $"Unexpected plane count for ARGB8888 LINEAR: {argbPlanes}");
        }
        Assert.IsTrue(invalidPlanes <= 0, $"Expected <= 0 planes for invalid format, got {invalidPlanes}");
    }
}

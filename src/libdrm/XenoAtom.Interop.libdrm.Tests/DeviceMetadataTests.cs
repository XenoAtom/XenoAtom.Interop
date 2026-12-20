// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libdrm;

/// <summary>
/// Tests real /dev/dri device enumeration, device metadata, version, busid, node names,
/// capabilities, client capabilities, and magic authentication queries.
/// </summary>
[TestClass]
public unsafe class DeviceMetadataTests
{
    private static bool IsLibdrmSupportedBus(string devicePath, out string? subsystem)
    {
        subsystem = null;
        string nodeName = Path.GetFileName(devicePath);
        string subsystemLink = $"/sys/class/drm/{nodeName}/device/subsystem";
        try
        {
            var info = new FileInfo(subsystemLink);
            string? target = info.LinkTarget;
            if (!string.IsNullOrEmpty(target))
            {
                subsystem = Path.GetFileName(target.TrimEnd('/'));
                return subsystem is "pci" or "usb" or "platform" or "host1x" or "faux";
            }
        }
        catch
        {
            // Fall through when sysfs link is unavailable.
        }

        return true;
    }

    private static string[] GetAllDriDevicePaths()
    {
        if (!Directory.Exists("/dev/dri"))
        {
            return [];
        }

        var cards = Directory.GetFiles("/dev/dri", "card*");
        var renders = Directory.GetFiles("/dev/dri", "renderD*");
        Array.Sort(cards, StringComparer.Ordinal);
        Array.Sort(renders, StringComparer.Ordinal);
        return [.. cards, .. renders];
    }

    [TestMethod]
    public void DrmGetDevices2_EnumeratesAtLeastOneDriDevice()
    {
        using var handle = DrmTestHelper.OpenDriDevice(out _);

        int count = drmGetDevices2(0, null, 0);
        if (count == 0)
        {
            var allPaths = GetAllDriDevicePaths();
            var unsupportedSubsystems = new List<string>();
            bool anySupported = false;
            foreach (var p in allPaths)
            {
                if (IsLibdrmSupportedBus(p, out var sub))
                {
                    anySupported = true;
                }
                else
                {
                    unsupportedSubsystems.Add($"{Path.GetFileName(p)}({sub ?? "unknown"})");
                }
            }

            if (!anySupported && unsupportedSubsystems.Count > 0)
            {
                Assert.Inconclusive(
                    $"drmGetDevices2 returned 0 because all /dev/dri nodes are on buses not enumerated by libdrm (e.g. vmbus/hyperv_drm): {string.Join(", ", unsupportedSubsystems)}.");
            }
        }

        Assert.IsTrue(count >= 1, $"Expected at least 1 DRM device from drmGetDevices2, got {count}.");

        var devices = new drmDevice*[count];
        fixed (drmDevice** pDevices = devices)
        {
            int retrieved = drmGetDevices2(0, pDevices, count);
            Assert.IsTrue(retrieved >= 1 && retrieved <= count, $"Expected 1..{count} devices, got {retrieved}.");
            try
            {
                for (int i = 0; i < retrieved; i++)
                {
                    drmDevice* dev = pDevices[i];
                    Assert.IsTrue(dev != null, $"Device[{i}] pointer was null.");
                    Assert.IsTrue(dev->available_nodes != 0, $"Device[{i}] has no available_nodes.");
                    Assert.IsTrue(dev->nodes != null, $"Device[{i}] nodes array was null.");

                    Assert.IsTrue(
                        dev->bustype is DRM_BUS_PCI or DRM_BUS_USB or DRM_BUS_PLATFORM or DRM_BUS_HOST1X or DRM_BUS_FAUX,
                        $"Device[{i}] has unexpected bustype {dev->bustype}.");

                    if ((dev->available_nodes & (1 << DRM_NODE_PRIMARY)) != 0)
                    {
                        string? primaryPath = DrmTestHelper.ReadNullTerminatedUtf8(dev->nodes[DRM_NODE_PRIMARY]);
                        Assert.IsNotNull(primaryPath);
                        Assert.IsTrue(primaryPath.StartsWith("/dev/dri/card", StringComparison.Ordinal), $"Unexpected primary node: {primaryPath}");
                    }

                    if ((dev->available_nodes & (1 << DRM_NODE_RENDER)) != 0)
                    {
                        string? renderPath = DrmTestHelper.ReadNullTerminatedUtf8(dev->nodes[DRM_NODE_RENDER]);
                        Assert.IsNotNull(renderPath);
                        Assert.IsTrue(renderPath.StartsWith("/dev/dri/renderD", StringComparison.Ordinal), $"Unexpected render node: {renderPath}");
                    }

                    if (dev->bustype == DRM_BUS_FAUX)
                    {
                        Assert.IsTrue(dev->businfo.faux != null);
                        string? fauxName = DrmTestHelper.ReadNullTerminatedUtf8(dev->businfo.faux->name);
                        Assert.IsFalse(string.IsNullOrEmpty(fauxName));
                    }
                    else if (dev->bustype == DRM_BUS_PLATFORM)
                    {
                        Assert.IsTrue(dev->businfo.platform != null);
                        string? platformName = DrmTestHelper.ReadNullTerminatedUtf8(dev->businfo.platform->fullname);
                        Assert.IsFalse(string.IsNullOrEmpty(platformName));
                    }
                    else if (dev->bustype == DRM_BUS_PCI)
                    {
                        Assert.IsTrue(dev->businfo.pci != null);
                        Assert.IsTrue(dev->deviceinfo.pci != null);
                    }
                }
            }
            finally
            {
                drmFreeDevices(pDevices, retrieved);
            }
        }
    }

    [TestMethod]
    public void DrmGetDevice2_AndDrmDevicesEqual_InspectOpenDevice()
    {
        DrmTestHelper.RequireLibdrm();
        _ = TestPlatform.RequireDriDevicePath(preferRenderNode: false);

        // Scan accessible /dev/dri nodes so that hosts with an unsupported bus (e.g. Azure hyperv_drm on vmbus)
        // alongside a supported bus (e.g. vgem/vkms on faux/platform or a PCI GPU) still exercise drmGetDevice2.
        Microsoft.Win32.SafeHandles.SafeFileHandle? selectedHandle = null;
        drmDevice* dev = null;
        int lastRc = 0;
        var unsupportedNotes = new List<string>();

        foreach (var path in GetAllDriDevicePaths())
        {
            Microsoft.Win32.SafeHandles.SafeFileHandle candidate;
            try
            {
                candidate = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            }
            catch
            {
                continue;
            }

            int candidateFd = DrmTestHelper.GetFd(candidate);
            drmDevice* candidateDev = null;
            int rc = drmGetDevice2(candidateFd, 0, &candidateDev);
            if (rc == 0 && candidateDev != null)
            {
                selectedHandle = candidate;
                dev = candidateDev;
                break;
            }

            candidate.Dispose();
            lastRc = rc;
            if (rc == -DrmTestHelper.EINVAL && !IsLibdrmSupportedBus(path, out var sub))
            {
                unsupportedNotes.Add($"{Path.GetFileName(path)}({sub ?? "unknown"})");
                continue;
            }

            Assert.Fail($"drmGetDevice2 on '{path}' failed with unexpected error {rc}.");
        }

        if (selectedHandle == null || dev == null)
        {
            if (unsupportedNotes.Count > 0)
            {
                Assert.Inconclusive(
                    $"drmGetDevice2 returned -EINVAL on all accessible /dev/dri nodes due to unsupported bus subsystem (e.g. vmbus/hyperv_drm): {string.Join(", ", unsupportedNotes)}.");
            }

            Assert.Fail($"drmGetDevice2 failed with {lastRc} across all accessible /dev/dri nodes.");
        }

        using var handle = selectedHandle;
        int fd = DrmTestHelper.GetFd(handle);
        Assert.IsTrue(dev != null);
        try
        {
            Assert.IsTrue(dev->available_nodes != 0);
            Assert.AreEqual(1, drmDevicesEqual(dev, dev), "drmDevicesEqual should return 1 for the same device.");

            // If a render node also exists and is accessible for this card, verify drmGetDevice2 on it matches.
            string? renderName = drmGetRenderDeviceNameFromFd(fd);
            if (!string.IsNullOrEmpty(renderName) && File.Exists(renderName))
            {
                try
                {
                    using var renderHandle = File.OpenHandle(renderName, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                    int renderFd = DrmTestHelper.GetFd(renderHandle);
                    drmDevice* renderDev = null;
                    int rrc = drmGetDevice2(renderFd, 0, &renderDev);
                    Assert.AreEqual(0, rrc, $"drmGetDevice2 on render node failed with {rrc}.");
                    Assert.IsTrue(renderDev != null);
                    try
                    {
                        Assert.AreEqual(1, drmDevicesEqual(dev, renderDev), "Primary and render nodes of same device should be equal.");
                    }
                    finally
                    {
                        drmFreeDevice(&renderDev);
                        Assert.IsTrue(renderDev == null, "drmFreeDevice should null out the device pointer.");
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    // Optional render node is not accessible to current user.
                }
                catch (IOException)
                {
                    // Optional render node could not be opened.
                }
            }
        }
        finally
        {
            drmFreeDevice(&dev);
            Assert.IsTrue(dev == null, "drmFreeDevice should null out the device pointer.");
        }
    }

    [TestMethod]
    public void DrmGetVersion_AndLibVersion_ReturnDriverMetadata()
    {
        using var handle = DrmTestHelper.OpenDriDevice(out _);
        int fd = DrmTestHelper.GetFd(handle);
        DrmTestHelper.RequireDrmIoctlSupport(fd);

        drmVersion* ver = drmGetVersion(fd);
        Assert.IsTrue(ver != null, "drmGetVersion returned null.");
        try
        {
            Assert.IsTrue(ver->version_major >= 0, $"Invalid version_major: {ver->version_major}");
            Assert.IsTrue(ver->version_minor >= 0, $"Invalid version_minor: {ver->version_minor}");
            Assert.IsTrue(ver->version_patchlevel >= 0, $"Invalid version_patchlevel: {ver->version_patchlevel}");

            string driverName = ver->Name;
            string date = ver->Date;
            string desc = ver->Desc;

            Assert.IsFalse(string.IsNullOrWhiteSpace(driverName), "Driver name should not be empty.");
            Assert.IsNotNull(date);
            Assert.IsFalse(string.IsNullOrWhiteSpace(desc), "Driver description should not be empty.");
        }
        finally
        {
            drmFreeVersion(ver);
        }

        drmVersion* libVer = drmGetLibVersion(fd);
        if (libVer != null)
        {
            try
            {
                Assert.IsTrue(libVer->version_major >= 1);
            }
            finally
            {
                drmFreeVersion(libVer);
            }
        }
    }

    [TestMethod]
    public void DrmGetBusid_CanBeQueriedAndFreed()
    {
        using var handle = DrmTestHelper.OpenDriDevice(out _);
        int fd = DrmTestHelper.GetFd(handle);
        DrmTestHelper.RequireDrmIoctlSupport(fd);

        byte* busid = drmGetBusid(fd);
        if (busid != null)
        {
            try
            {
                string? text = DrmTestHelper.ReadNullTerminatedUtf8(busid);
                Assert.IsNotNull(text);
            }
            finally
            {
                drmFreeBusid(busid);
            }
        }
    }

    [TestMethod]
    public void DeviceNameAndNodeTypeHelpers_MatchOpenedPrimaryAndRenderNodes()
    {
        using var primaryHandle = DrmTestHelper.OpenDriDevice(out string primaryPath, preferRenderNode: false);
        int primaryFd = DrmTestHelper.GetFd(primaryHandle);

        int nodeType = drmGetNodeTypeFromFd(primaryFd);
        Assert.IsTrue(nodeType is DRM_NODE_PRIMARY or DRM_NODE_RENDER, $"Unexpected node type: {nodeType}");

        string? name2 = drmGetDeviceNameFromFd2(primaryFd);
        Assert.AreEqual(primaryPath, name2, "drmGetDeviceNameFromFd2 should match opened device path.");

        if (nodeType == DRM_NODE_PRIMARY)
        {
            string? legacyName = drmGetDeviceNameFromFd(primaryFd);
            Assert.AreEqual(primaryPath, legacyName, "drmGetDeviceNameFromFd should match primary card path.");

            string? resolvedPrimary = drmGetPrimaryDeviceNameFromFd(primaryFd);
            Assert.AreEqual(primaryPath, resolvedPrimary);
        }

        // Test render node if one is exposed (e.g., vgem exposes /dev/dri/renderD128).
        using var renderHandle = DrmTestHelper.TryOpenDriDeviceByPattern("renderD*", out string? renderPath);
        if (renderHandle != null && renderPath != null)
        {
            int renderFd = DrmTestHelper.GetFd(renderHandle);
            Assert.AreEqual(DRM_NODE_RENDER, drmGetNodeTypeFromFd(renderFd));
            if (!DrmTestHelper.IsDrmIoctlBlockedByEmulator(renderFd))
            {
                Assert.AreEqual(0, drmIsMaster(renderFd), "Render nodes are never DRM master.");
            }
            Assert.AreEqual(renderPath, drmGetDeviceNameFromFd2(renderFd));
            Assert.AreEqual(renderPath, drmGetRenderDeviceNameFromFd(renderFd));

            // Legacy drmGetDeviceNameFromFd only resolves card* nodes, so it returns null for renderD*.
            Assert.IsNull(drmGetDeviceNameFromFd(renderFd));

            string? associatedPrimary = drmGetPrimaryDeviceNameFromFd(renderFd);
            if (associatedPrimary != null)
            {
                Assert.IsTrue(associatedPrimary.StartsWith("/dev/dri/card", StringComparison.Ordinal), $"Unexpected primary path: {associatedPrimary}");
            }
        }
    }

    [TestMethod]
    public void DrmGetCap_AndSetClientCap_QueryRealDriverCapabilities()
    {
        using var handle = DrmTestHelper.OpenDriDevice(out _);
        int fd = DrmTestHelper.GetFd(handle);
        DrmTestHelper.RequireDrmIoctlSupport(fd);

        ulong primeCap = 0;
        Assert.AreEqual(0, drmGetCap(fd, DRM_CAP_PRIME, &primeCap), "DRM_CAP_PRIME should succeed.");
        Assert.IsTrue(
            (primeCap & (DrmTestHelper.DRM_PRIME_CAP_IMPORT | DrmTestHelper.DRM_PRIME_CAP_EXPORT)) != 0,
            $"Expected PRIME import or export capability, got 0x{primeCap:X}.");

        ulong monotonicCap = 0;
        Assert.AreEqual(0, drmGetCap(fd, DRM_CAP_TIMESTAMP_MONOTONIC, &monotonicCap), "DRM_CAP_TIMESTAMP_MONOTONIC should succeed.");
        Assert.IsTrue(monotonicCap is 0 or 1);

        // Query additional boolean capabilities (0 or 1 when supported; negative error when unsupported by driver).
        int[] booleanCaps =
        [
            DRM_CAP_DUMB_BUFFER,
            DRM_CAP_SYNCOBJ,
            DRM_CAP_SYNCOBJ_TIMELINE,
            DRM_CAP_ADDFB2_MODIFIERS,
            DRM_CAP_ASYNC_PAGE_FLIP,
        ];

        foreach (int cap in booleanCaps)
        {
            ulong value = ulong.MaxValue;
            int rc = drmGetCap(fd, (ulong)cap, &value);
            if (rc == 0)
            {
                Assert.IsTrue(value is 0 or 1, $"Expected boolean capability {cap} to be 0 or 1, got {value}.");
            }
            else
            {
                Assert.IsTrue(rc < 0, $"Unexpected positive drmGetCap({cap}) return code: {rc}");
            }
        }

        // Cursor dimension capabilities (> 0 when supported; negative error on non-KMS drivers).
        foreach (int cap in new[] { DRM_CAP_CURSOR_WIDTH, DRM_CAP_CURSOR_HEIGHT })
        {
            ulong value = 0;
            int rc = drmGetCap(fd, (ulong)cap, &value);
            if (rc == 0)
            {
                Assert.IsTrue(value > 0, $"Expected positive cursor dimension for cap {cap}, got {value}.");
            }
            else
            {
                Assert.IsTrue(rc < 0, $"Unexpected positive drmGetCap({cap}) return code: {rc}");
            }
        }

        // drmSetClientCap: succeeds on KMS drivers (vkms), returns negative error on non-KMS drivers (vgem).
        int rcPlanes = drmSetClientCap(fd, DRM_CLIENT_CAP_UNIVERSAL_PLANES, 1);
        int rcAtomic = drmSetClientCap(fd, DRM_CLIENT_CAP_ATOMIC, 1);
        if (drmIsKMS(fd) == 1)
        {
            Assert.AreEqual(0, rcPlanes, "KMS driver should accept DRM_CLIENT_CAP_UNIVERSAL_PLANES.");
            Assert.IsTrue(rcAtomic == 0 || rcAtomic < 0);
        }
        else
        {
            Assert.IsTrue(rcPlanes <= 0);
            Assert.IsTrue(rcAtomic <= 0);
        }
    }

    [TestMethod]
    public void DrmGetMagic_SucceedsOnPrimaryNode()
    {
        using var handle = DrmTestHelper.OpenDriDevice(out _, preferRenderNode: false);
        int fd = DrmTestHelper.GetFd(handle);
        DrmTestHelper.RequireDrmIoctlSupport(fd);

        drm_magic_t magic = default;
        int rc = drmGetMagic(fd, &magic);

        if (drmGetNodeTypeFromFd(fd) == DRM_NODE_PRIMARY)
        {
            Assert.AreEqual(0, rc, $"drmGetMagic failed on primary node with {rc}.");
            Assert.IsTrue(magic.Value != 0, "Expected non-zero DRM magic token on primary node.");
        }
        else
        {
            // Render nodes reject DRM_IOCTL_GET_MAGIC with -EACCES.
            Assert.IsTrue(rc < 0, $"Expected drmGetMagic to fail on non-primary node, got {rc}.");
        }
    }
}

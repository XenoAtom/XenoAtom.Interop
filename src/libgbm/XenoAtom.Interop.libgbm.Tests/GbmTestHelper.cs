// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libgbm;

internal static unsafe partial class GbmTestHelper
{
    /// <summary>
    /// Linux ENOTTY errno (25) returned by qemu-user for untranslated DRM ioctls.
    /// </summary>
    public const int ENOTTY = 25;

    /// <summary>
    /// DRM_FORMAT_MOD_LINEAR = fourcc_mod_code(NONE, 0) = 0.
    /// </summary>
    public const ulong DRM_FORMAT_MOD_LINEAR = 0UL;

    /// <summary>
    /// DRM_FORMAT_MOD_INVALID = fourcc_mod_code(NONE, DRM_FORMAT_MOD_RESERVED) = ((1ULL << 56) - 1).
    /// </summary>
    public const ulong DRM_FORMAT_MOD_INVALID = 0x00ffffffffffffffUL;

    [LibraryImport("libc", EntryPoint = "__errno_location")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int* GetErrnoLocation();

    public static int* TryGetErrnoPointer()
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        try
        {
            return GetErrnoLocation();
        }
        catch (DllNotFoundException)
        {
            return null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    public static uint FourCC(char a, char b, char c, char d)
        => (uint)(byte)a | ((uint)(byte)b << 8) | ((uint)(byte)c << 16) | ((uint)(byte)d << 24);

    public static void RequireLibgbm()
        => TestPlatform.RequireLinuxNativeLibrary("libgbm", "libgbm.so.1", "libgbm.so");

    public static string[] EnumerateDriDevices(bool preferRenderNode = false)
    {
        if (!OperatingSystem.IsLinux() || !Directory.Exists("/dev/dri"))
        {
            return [];
        }

        var patterns = preferRenderNode
            ? new[] { "renderD*", "card*" }
            : new[] { "card*", "renderD*" };

        var results = new List<string>();
        foreach (var pattern in patterns)
        {
            var files = Directory.GetFiles("/dev/dri", pattern);
            Array.Sort(files, StringComparer.Ordinal);
            results.AddRange(files);
        }

        return results.ToArray();
    }

    public static GbmDeviceScope? TryOpenSpecificDevice(string path, out string? failureReason)
    {
        SafeFileHandle? handle = null;
        bool addedRef = false;
        try
        {
            handle = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            handle.DangerousAddRef(ref addedRef);
            int fd = (int)handle.DangerousGetHandle();
            var dev = gbm_create_device(fd);
            if (dev.Handle != 0)
            {
                failureReason = null;
                return new GbmDeviceScope(path, handle, fd, dev);
            }

            failureReason = $"{path}: gbm_create_device({fd}) returned null";
        }
        catch (Exception ex)
        {
            failureReason = $"{path}: {ex.GetType().Name}: {ex.Message}";
        }

        if (handle is not null)
        {
            if (addedRef)
            {
                handle.DangerousRelease();
            }

            handle.Dispose();
        }

        return null;
    }

    /// <summary>
    /// Opens a real GBM device backed by an accessible /dev/dri node.
    /// </summary>
    public static GbmDeviceScope OpenDevice(bool preferRenderNode = false)
    {
        RequireLibgbm();
        var defaultPath = TestPlatform.RequireDriDevicePath(preferRenderNode);

        var candidates = new List<string> { defaultPath };
        foreach (var path in EnumerateDriDevices(preferRenderNode))
        {
            if (!candidates.Contains(path, StringComparer.Ordinal))
            {
                candidates.Add(path);
            }
        }

        var failures = new List<string>();
        foreach (var path in candidates)
        {
            var scope = TryOpenSpecificDevice(path, out var failure);
            if (scope is not null)
            {
                return scope;
            }

            if (failure is not null)
            {
                failures.Add(failure);
            }
        }

        var message = $"Unable to create a gbm_device on any /dev/dri node: {string.Join("; ", failures)}";
        if (TestPlatform.RequireDriDevice)
        {
            Assert.Fail(message);
        }

        Assert.Inconclusive(message);
        return null!;
    }

    private static readonly Lazy<bool> s_isQemuUserMode = new(DetectQemuUserModeEmulation);

    public static bool IsQemuUserModeEmulation() => s_isQemuUserMode.Value;

    private static bool DetectQemuUserModeEmulation()
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        try
        {
            var target = File.ResolveLinkTarget("/proc/1/exe", returnFinalTarget: false);
            if (target is not null && target.FullName.Contains("qemu-", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        catch
        {
            // Ignore permission errors and fall back to /proc/cpuinfo check below
        }

        if (RuntimeInformation.OSArchitecture == Architecture.Arm64)
        {
            try
            {
                // QEMU user-mode arm64 synthesizes /proc/cpuinfo with reserved implementer ID 0x00.
                foreach (var line in File.ReadLines("/proc/cpuinfo"))
                {
                    if (line.StartsWith("CPU implementer", StringComparison.OrdinalIgnoreCase) &&
                        line.Contains("0x00", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch
            {
                // Best-effort detection only
            }
        }

        return false;
    }

    public static void AssertBoCreated(gbm_bo bo, int errno, string context)
    {
        if (bo.Handle != 0)
        {
            return;
        }

        if (errno == ENOTTY && IsQemuUserModeEmulation())
        {
            Assert.Inconclusive(
                $"{context} returned null with errno=ENOTTY ({ENOTTY}) under QEMU user-mode emulation (qemu-user does not translate Linux DRM ioctls such as DRM_IOCTL_MODE_CREATE_DUMB). Run on native {RuntimeInformation.OSArchitecture} Linux to execute kernel DRM BO tests.");
        }

        Assert.Fail($"{context} returned null (errno={errno}).");
    }

    public static gbm_bo CreateBoCapturingErrno(gbm_device device, uint width, uint height, uint format, uint flags, out int errno)
    {
        int* errnoPtr = TryGetErrnoPointer();
        if (errnoPtr != null)
        {
            *errnoPtr = 0;
        }

        var bo = gbm_bo_create(device, width, height, format, flags);
        errno = errnoPtr != null ? *errnoPtr : 0;
        return bo;
    }

    public static gbm_bo CreateBoWithModifiersCapturingErrno(gbm_device device, uint width, uint height, uint format, ulong* modifiers, uint count, out int errno)
    {
        int* errnoPtr = TryGetErrnoPointer();
        if (errnoPtr != null)
        {
            *errnoPtr = 0;
        }

        var bo = gbm_bo_create_with_modifiers(device, width, height, format, modifiers, count);
        errno = errnoPtr != null ? *errnoPtr : 0;
        return bo;
    }

    public static gbm_bo CreateBoWithModifiers2CapturingErrno(gbm_device device, uint width, uint height, uint format, ulong* modifiers, uint count, uint flags, out int errno)
    {
        int* errnoPtr = TryGetErrnoPointer();
        if (errnoPtr != null)
        {
            *errnoPtr = 0;
        }

        var bo = gbm_bo_create_with_modifiers2(device, width, height, format, modifiers, count, flags);
        errno = errnoPtr != null ? *errnoPtr : 0;
        return bo;
    }

    public static GbmBoScope CreateBo(gbm_device device, uint width, uint height, uint format, uint flags)
    {
        var bo = CreateBoCapturingErrno(device, width, height, format, flags, out int errno);
        AssertBoCreated(bo, errno, $"gbm_bo_create({width}x{height}, format=0x{format:X8}, flags=0x{flags:X})");
        return new GbmBoScope(bo);
    }

    public static GbmBoScope CreateBo(gbm_device device, uint width, uint height, uint format, gbm_bo_flags flags)
        => CreateBo(device, width, height, format, (uint)flags);
}

internal sealed class GbmDeviceScope : IDisposable
{
    private readonly SafeFileHandle _fdHandle;
    private bool _disposed;

    public string DevicePath { get; }
    public int Fd { get; }
    public gbm_device Device { get; }

    public GbmDeviceScope(string devicePath, SafeFileHandle fdHandle, int fd, gbm_device device)
    {
        DevicePath = devicePath;
        _fdHandle = fdHandle;
        Fd = fd;
        Device = device;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (Device.Handle != 0)
            {
                gbm_device_destroy(Device);
            }
        }
        finally
        {
            _fdHandle.DangerousRelease();
            _fdHandle.Dispose();
        }
    }
}

internal sealed class GbmBoScope : IDisposable
{
    private bool _disposed;

    public gbm_bo Bo { get; }

    public GbmBoScope(gbm_bo bo)
    {
        Bo = bo;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (Bo.Handle != 0)
        {
            gbm_bo_destroy(Bo);
        }
    }
}

internal sealed class GbmSurfaceScope : IDisposable
{
    private bool _disposed;

    public gbm_surface Surface { get; }

    public GbmSurfaceScope(gbm_surface surface)
    {
        Surface = surface;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (Surface.Handle != 0)
        {
            gbm_surface_destroy(Surface);
        }
    }
}

internal sealed class OwnedFd : IDisposable
{
    private readonly SafeFileHandle _handle;

    public int Fd { get; }

    public OwnedFd(int fd)
    {
        if (fd < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fd), fd, "Expected a non-negative Linux file descriptor.");
        }

        Fd = fd;
        _handle = new SafeFileHandle((nint)fd, ownsHandle: true);
    }

    public void Dispose() => _handle.Dispose();
}

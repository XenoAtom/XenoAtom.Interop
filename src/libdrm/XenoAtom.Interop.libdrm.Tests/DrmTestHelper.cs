// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace XenoAtom.Interop.Tests;

internal static unsafe partial class DrmTestHelper
{
    public const int PROT_READ = 0x1;
    public const int PROT_WRITE = 0x2;
    public const int MAP_SHARED = 0x01;
    public const int EINVAL = 22;
    public const int ENOTTY = 25;
    public const int ETIME = 62;
    public static readonly nint MAP_FAILED = new(-1);

    // Linux DRM / fcntl constants (identical on x86_64 and aarch64 Linux)
    public const uint DRM_RDWR = 2; // O_RDWR
    public const uint DRM_CLOEXEC = 0x80000; // O_CLOEXEC

    public const ulong DRM_PRIME_CAP_IMPORT = 0x1;
    public const ulong DRM_PRIME_CAP_EXPORT = 0x2;

    public const uint DRM_SYNCOBJ_CREATE_SIGNALED = 1u << 0;
    public const uint DRM_SYNCOBJ_WAIT_FLAGS_WAIT_ALL = 1u << 0;
    public const uint DRM_SYNCOBJ_WAIT_FLAGS_WAIT_FOR_SUBMIT = 1u << 1;

    [LibraryImport("libc", EntryPoint = "mmap", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial void* Mmap(void* addr, nuint length, int prot, int flags, int fd, long offset);

    [LibraryImport("libc", EntryPoint = "munmap", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int Munmap(void* addr, nuint length);

    [LibraryImport("libc", EntryPoint = "close", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int CloseFd(int fd);

    [LibraryImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static partial int IoctlRaw(int fd, nuint request, void* arg);

    /// <summary>
    /// Detects user-mode CPU emulation (such as qemu-aarch64-static on an x64 host) where
    /// DRM ioctls ('d' / 0x64) are not translated and fail with ENOTTY before reaching the kernel.
    /// Real Linux kernels (native x64 and native arm64) always handle DRM_IOCTL_VERSION on a /dev/dri fd.
    /// </summary>
    public static bool IsDrmIoctlBlockedByEmulator(int fd)
    {
        var ver = default(libdrm.drm_version);
        int rc = IoctlRaw(fd, libdrm.DRM_IOCTL_VERSION, &ver);
        return rc == -1 && Marshal.GetLastPInvokeError() == ENOTTY;
    }

    public static void RequireDrmIoctlSupport(int fd)
    {
        if (IsDrmIoctlBlockedByEmulator(fd))
        {
            Assert.Inconclusive(
                "DRM kernel ioctls returned ENOTTY (25), indicating user-mode emulation (e.g. qemu-aarch64) without DRM ioctl translation. " +
                "Native x64 and native arm64 Linux kernels execute these ioctls directly.");
        }
    }

    public static void RequireLibdrm()
    {
        TestPlatform.RequireLinuxNativeLibrary("libdrm", "libdrm.so.2", "libdrm.so");
    }

    public static SafeFileHandle OpenDriDevice(out string devicePath, bool preferRenderNode = false)
    {
        RequireLibdrm();
        devicePath = TestPlatform.RequireDriDevicePath(preferRenderNode);
        return File.OpenHandle(devicePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
    }

    /// <summary>
    /// Opens an accessible primary /dev/dri/card* node required for dumb-buffer and KMS operations.
    /// Does not silently fall back to a render node, which Linux rejects for dumb-buffer/KMS ioctls.
    /// </summary>
    public static SafeFileHandle OpenPrimaryDriDevice(out string devicePath)
    {
        RequireLibdrm();
        _ = TestPlatform.RequireDriDevicePath(preferRenderNode: false);

        var handle = TryOpenDriDeviceByPattern("card*", out string? path);
        if (handle != null && path != null)
        {
            devicePath = path;
            return handle;
        }

        Assert.Inconclusive("No accessible primary /dev/dri/card* device found (only render nodes are available).");
        devicePath = null!;
        return null!;
    }

    public static SafeFileHandle? TryOpenDriDeviceByPattern(string pattern, out string? devicePath)
    {
        devicePath = null;
        if (!OperatingSystem.IsLinux() || !Directory.Exists("/dev/dri"))
        {
            return null;
        }

        var files = Directory.GetFiles("/dev/dri", pattern);
        Array.Sort(files, StringComparer.Ordinal);
        foreach (var file in files)
        {
            try
            {
                var handle = File.OpenHandle(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                devicePath = file;
                return handle;
            }
            catch
            {
                // Try next device
            }
        }

        return null;
    }

    public static int GetFd(SafeFileHandle handle)
    {
        return checked((int)handle.DangerousGetHandle());
    }

    public static string? ReadNullTerminatedUtf8(byte* ptr)
    {
        return ptr == null ? null : Marshal.PtrToStringUTF8((nint)ptr);
    }
}

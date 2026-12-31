// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace XenoAtom.Interop.Tests;

internal static class TestPlatform
{
    public static bool IsAlpineTestEnvironment =>
        string.Equals(Environment.GetEnvironmentVariable("XENOATOM_INTEROP_ALPINE_TEST"), "1", StringComparison.Ordinal);

    public static bool RequireDriDevice =>
        string.Equals(Environment.GetEnvironmentVariable("XENOATOM_INTEROP_REQUIRE_DRI"), "1", StringComparison.Ordinal);

    public static bool IsMuslLinux =>
        OperatingSystem.IsLinux() && (
            (RuntimeInformation.OSArchitecture == Architecture.X64 && File.Exists("/lib/ld-musl-x86_64.so.1")) ||
            (RuntimeInformation.OSArchitecture == Architecture.Arm64 && File.Exists("/lib/ld-musl-aarch64.so.1")));

    public static bool IsX64 => RuntimeInformation.OSArchitecture == Architecture.X64;

    public static bool IsArm64 => RuntimeInformation.OSArchitecture == Architecture.Arm64;

    public static void RequireLinux(string libraryName)
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Inconclusive($"{libraryName} tests require Linux.");
        }
    }

    public static void RequireMusl()
    {
        if (IsMuslLinux)
        {
            return;
        }

        if (IsAlpineTestEnvironment)
        {
            Assert.Fail($"Expected musl dynamic linker on Alpine ({RuntimeInformation.OSArchitecture}), but it was not found.");
        }

        Assert.Inconclusive($"musl tests require Alpine/musl Linux (current OS: {RuntimeInformation.OSDescription}, arch: {RuntimeInformation.OSArchitecture}).");
    }

    public static void RequireLinuxNativeLibrary(string libraryDisplayName, params string[] sonames)
    {
        RequireLinux(libraryDisplayName);

        foreach (var name in sonames)
        {
            if (NativeLibrary.TryLoad(name, out var handle))
            {
                NativeLibrary.Free(handle);
                return;
            }
        }

        var message = $"Native library '{libraryDisplayName}' (tried: {string.Join(", ", sonames)}) is not installed on this system.";
        if (IsAlpineTestEnvironment)
        {
            Assert.Fail(message);
        }

        Assert.Inconclusive(message);
    }

    public static string? TryFindDriDevice(bool preferRenderNode = false)
    {
        if (!OperatingSystem.IsLinux() || !Directory.Exists("/dev/dri"))
        {
            return null;
        }

        var primaryOrder = preferRenderNode
            ? new[] { "renderD*", "card*" }
            : new[] { "card*", "renderD*" };

        foreach (var pattern in primaryOrder)
        {
            var files = Directory.GetFiles("/dev/dri", pattern);
            Array.Sort(files, StringComparer.Ordinal);
            foreach (var file in files)
            {
                try
                {
                    using var handle = File.OpenHandle(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                    return file;
                }
                catch
                {
                    // Try next candidate
                }
            }
        }

        return null;
    }

    public static string RequireDriDevicePath(bool preferRenderNode = false)
    {
        RequireLinux("DRM/GBM");

        var device = TryFindDriDevice(preferRenderNode);
        if (device is not null)
        {
            return device;
        }

        var message = "No accessible /dev/dri/card* or /dev/dri/renderD* device found (load vkms or vgem and pass --device /dev/dri).";
        if (RequireDriDevice)
        {
            Assert.Fail(message);
        }

        Assert.Inconclusive(message);
        return null!;
    }

    /// <summary>
    /// Checks that the native binaries of the package are the ones of its list, and that the notices are for the same version. The project of the tests imports NativeFiles.props.
    /// </summary>
    public static void CheckNativeFiles(int count)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "package");
        var list = File.ReadAllText(Path.Combine(folder, "native-files.txt")).ReplaceLineEndings("\n");
        var title = list[list.IndexOf("native files of ", StringComparison.Ordinal)..list.IndexOf(". ", StringComparison.Ordinal)];
        StringAssert.Contains(File.ReadLines(Path.Combine(folder, "licenses", "THIRD-PARTY-NOTICES.txt")).First(), $"{title}. ");

        var entries = list.Split("\n\n").Where(x => x.StartsWith("runtimes/", StringComparison.Ordinal)).ToList();
        Assert.HasCount(count, entries);
        Assert.HasCount(count, Directory.GetFiles(Path.Combine(folder, "runtimes"), "*", SearchOption.AllDirectories));

        foreach (var entry in entries)
        {
            var lines = entry.Trim().Split('\n').Select(x => x.Trim()).ToArray();
            var package = GetValue("package ");
            var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, lines[0]))));
            Assert.AreEqual(package == "the same" ? GetValue("release ") : package.Split(',')[0], hash, lines[0]);

            string GetValue(string name) => lines.Single(x => x.StartsWith(name, StringComparison.Ordinal))[name.Length..];
        }
    }

    public static string CreateTempDirectory(string prefix)
    {
        var path = Path.Combine(Path.GetTempPath(), $"xenoatom-interop-{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    public static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libkmod;

/// <summary>
/// Builds a real synthetic Linux kernel module tree in a temporary directory using gcc and depmod,
/// along with a modprobe.d configuration directory, for testing libkmod on x64 and arm64 Alpine Linux.
/// </summary>
internal sealed unsafe class SyntheticKmodFixture : IDisposable
{
    public const string KernelVersion = "6.12.0-xenotest";

    public string RootDir { get; }
    public string ModulesDir { get; }
    public string MiscDir { get; }
    public string ConfigDir { get; }
    public string ConfigFile { get; }
    public string BaseKoPath { get; }
    public string ChildKoPath { get; }
    public string ExtraKoPath { get; }

    private SyntheticKmodFixture(string rootDir)
    {
        RootDir = rootDir;
        ModulesDir = Path.Combine(rootDir, "lib", "modules", KernelVersion);
        MiscDir = Path.Combine(ModulesDir, "kernel", "drivers", "misc");
        ConfigDir = Path.Combine(rootDir, "etc", "modprobe.d");
        ConfigFile = Path.Combine(ConfigDir, "xenotest.conf");
        BaseKoPath = Path.Combine(MiscDir, "xeno_base.ko");
        ChildKoPath = Path.Combine(MiscDir, "xeno_child.ko");
        ExtraKoPath = Path.Combine(MiscDir, "xeno_extra.ko");
    }

    public static bool TryCreate(out SyntheticKmodFixture? fixture, out string? skipReason)
    {
        fixture = null;
        skipReason = null;

        if (!OperatingSystem.IsLinux())
        {
            skipReason = "libkmod tests require Linux.";
            return false;
        }

        if (!TryLoadLibkmod(out var libHandle))
        {
            skipReason = "Native library 'libkmod' (libkmod.so.2 / libkmod.so) is not installed on this system.";
            if (TestPlatform.IsAlpineTestEnvironment)
            {
                Assert.Fail(skipReason);
            }
            return false;
        }
        NativeLibrary.Free(libHandle);

        foreach (var tool in new[] { "gcc", "depmod" })
        {
            if (!IsToolAvailable(tool))
            {
                skipReason = $"Required build tool '{tool}' is not installed on this system.";
                if (TestPlatform.IsAlpineTestEnvironment)
                {
                    Assert.Fail(skipReason);
                }
                return false;
            }
        }

        fixture = Create();
        return true;
    }

    public static SyntheticKmodFixture RequireFixture(SyntheticKmodFixture? fixture, string? skipReason)
    {
        TestPlatform.RequireLinuxNativeLibrary("libkmod", "libkmod.so.2", "libkmod.so");
        if (fixture is null)
        {
            var reason = skipReason ?? "Synthetic libkmod fixture could not be initialized.";
            if (TestPlatform.IsAlpineTestEnvironment)
            {
                Assert.Fail(reason);
            }
            Assert.Inconclusive(reason);
        }
        return fixture!;
    }

    public static SyntheticKmodFixture RequireAndCreate()
    {
        if (!TryCreate(out var fixture, out var skipReason))
        {
            Assert.Inconclusive(skipReason ?? "Synthetic libkmod prerequisites are unavailable.");
        }
        return fixture!;
    }

    public static bool HasExport(string symbolName)
    {
        if (!OperatingSystem.IsLinux() || !TryLoadLibkmod(out var handle))
        {
            return false;
        }

        try
        {
            return NativeLibrary.TryGetExport(handle, symbolName, out _);
        }
        finally
        {
            NativeLibrary.Free(handle);
        }
    }

    private static bool TryLoadLibkmod(out nint handle)
    {
        return NativeLibrary.TryLoad("libkmod.so.2", out handle)
            || NativeLibrary.TryLoad("libkmod.so", out handle);
    }

    private static bool IsToolAvailable(string toolName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv))
        {
            return false;
        }

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, toolName);
            if (File.Exists(candidate))
            {
                return true;
            }
        }

        return false;
    }

    public static SyntheticKmodFixture Create()
    {
        var rootDir = TestPlatform.CreateTempDirectory("libkmod");
        var fixture = new SyntheticKmodFixture(rootDir);
        try
        {
            fixture.Build();
            return fixture;
        }
        catch
        {
            fixture.Dispose();
            throw;
        }
    }

    private void Build()
    {
        Directory.CreateDirectory(MiscDir);
        Directory.CreateDirectory(ConfigDir);
        var srcDir = Path.Combine(RootDir, "src");
        Directory.CreateDirectory(srcDir);

        // 1. xeno_base.ko: exports xeno_base_helper symbol + CRC and rich .modinfo
        var baseSource = Path.Combine(srcDir, "xeno_base.c");
        File.WriteAllText(baseSource, """
            #include <stdint.h>

            static const char m_license[] __attribute__((section(".modinfo"), used, aligned(1))) = "license=Dual BSD/GPL";
            static const char m_desc[] __attribute__((section(".modinfo"), used, aligned(1))) = "description=XenoAtom base test module";
            static const char m_author[] __attribute__((section(".modinfo"), used, aligned(1))) = "author=XenoAtom";
            static const char m_version[] __attribute__((section(".modinfo"), used, aligned(1))) = "version=1.0.0";
            static const char m_alias[] __attribute__((section(".modinfo"), used, aligned(1))) = "alias=xenotest:base*";
            static const char m_parm[] __attribute__((section(".modinfo"), used, aligned(1))) = "parm=debug:Enable debug logging";
            static const char m_parmtype[] __attribute__((section(".modinfo"), used, aligned(1))) = "parmtype=debug:bool";

            int xeno_base_helper(int x) { return x + 42; }

            static const char ksym_str_base[] __attribute__((section("__ksymtab_strings"), used, aligned(1))) = "xeno_base_helper";
            const void * const __ksymtab_xeno_base_helper __attribute__((section("__ksymtab"), used)) = (const void *)&xeno_base_helper;
            const uint32_t __crc_xeno_base_helper __attribute__((section("__kcrctab"), used)) = 0x12345678u;
            """);

        // 2. xeno_child.ko: depends on xeno_base_helper (real ELF undefined symbol + __versions + .modinfo)
        var childSource = Path.Combine(srcDir, "xeno_child.c");
        File.WriteAllText(childSource, """
            #include <stdint.h>

            static const char m_license[] __attribute__((section(".modinfo"), used, aligned(1))) = "license=Dual BSD/GPL";
            static const char m_desc[] __attribute__((section(".modinfo"), used, aligned(1))) = "description=XenoAtom child test module";
            static const char m_author[] __attribute__((section(".modinfo"), used, aligned(1))) = "author=XenoAtom";
            static const char m_version[] __attribute__((section(".modinfo"), used, aligned(1))) = "version=2.0.0";
            static const char m_alias1[] __attribute__((section(".modinfo"), used, aligned(1))) = "alias=xenotest:alpha*";
            static const char m_alias2[] __attribute__((section(".modinfo"), used, aligned(1))) = "alias=xenotest:multi*";
            static const char m_parm[] __attribute__((section(".modinfo"), used, aligned(1))) = "parm=mode:Operating mode";
            static const char m_parmtype[] __attribute__((section(".modinfo"), used, aligned(1))) = "parmtype=mode:int";
            static const char m_depends[] __attribute__((section(".modinfo"), used, aligned(1))) = "depends=xeno_base";
            static const char m_softdep[] __attribute__((section(".modinfo"), used, aligned(1))) = "softdep=pre: xeno_base post: xeno_extra";
            static const char m_weakdep[] __attribute__((section(".modinfo"), used, aligned(1))) = "weakdep=xeno_extra";

            extern int xeno_base_helper(int x);
            int xeno_child_entry(int x) { return xeno_base_helper(x); }

            struct modversion_info {
                unsigned long crc;
                char name[64 - sizeof(unsigned long)];
            };

            static const struct modversion_info ____versions[] __attribute__((section("__versions"), used, aligned(8))) = {
                { 0x12345678UL, "xeno_base_helper" },
                { 0x0000BEEFUL, "module_layout" },
            };
            """);

        // 3. xeno_extra.ko: second module sharing xenotest:multi* alias (for list traversal and blacklist filtering)
        var extraSource = Path.Combine(srcDir, "xeno_extra.c");
        File.WriteAllText(extraSource, """
            #include <stdint.h>

            static const char m_license[] __attribute__((section(".modinfo"), used, aligned(1))) = "license=Dual BSD/GPL";
            static const char m_desc[] __attribute__((section(".modinfo"), used, aligned(1))) = "description=XenoAtom extra test module";
            static const char m_author[] __attribute__((section(".modinfo"), used, aligned(1))) = "author=XenoAtom";
            static const char m_version[] __attribute__((section(".modinfo"), used, aligned(1))) = "version=1.5.0";
            static const char m_alias1[] __attribute__((section(".modinfo"), used, aligned(1))) = "alias=xenotest:multi*";
            static const char m_alias2[] __attribute__((section(".modinfo"), used, aligned(1))) = "alias=xenotest:extra*";

            int xeno_extra_helper(int x) { return x * 2; }

            static const char ksym_str_extra[] __attribute__((section("__ksymtab_strings"), used, aligned(1))) = "xeno_extra_helper";
            const void * const __ksymtab_xeno_extra_helper __attribute__((section("__ksymtab"), used)) = (const void *)&xeno_extra_helper;
            const uint32_t __crc_xeno_extra_helper __attribute__((section("__kcrctab"), used)) = 0x87654321u;
            """);

        CompileModule(baseSource, BaseKoPath);
        CompileModule(childSource, ChildKoPath);
        CompileModule(extraSource, ExtraKoPath);

        // Create modules.order, modules.builtin, and modules.builtin.modinfo
        File.WriteAllText(
            Path.Combine(ModulesDir, "modules.order"),
            "kernel/drivers/misc/xeno_base.ko\nkernel/drivers/misc/xeno_child.ko\nkernel/drivers/misc/xeno_extra.ko\n");

        File.WriteAllText(
            Path.Combine(ModulesDir, "modules.builtin"),
            "kernel/drivers/misc/xeno_builtin.ko\n");

        var builtinModinfo = string.Join('\0',
            "xeno_builtin.license=Dual BSD/GPL",
            "xeno_builtin.description=XenoAtom builtin test module",
            "xeno_builtin.author=XenoAtom",
            "xeno_builtin.alias=xenotest:builtin*") + "\0";
        File.WriteAllBytes(Path.Combine(ModulesDir, "modules.builtin.modinfo"), Encoding.UTF8.GetBytes(builtinModinfo));

        // Run depmod to generate real binary indexes (modules.dep.bin, modules.alias.bin, modules.symbols.bin, modules.builtin.bin, etc.)
        RunTool("depmod", "-b", RootDir, KernelVersion);

        // Create modprobe.d/xenotest.conf with all supported directives
        // libkmod keeps the CR of a line: the literal has it in a checkout of Windows
        File.WriteAllText(ConfigFile, """
            # Synthetic modprobe configuration for XenoAtom.Interop.libkmod tests
            alias xeno-alias-child xeno_child
            alias xeno-alias-builtin xeno_builtin
            options xeno_child debug=1 mode=3
            blacklist xeno_extra
            softdep xeno_child pre: xeno_base post: xeno_extra
            weakdep xeno_child xeno_extra
            install xeno_base /bin/true --install-base
            remove xeno_base /bin/true --remove-base
            """.ReplaceLineEndings("\n"));
    }

    private static void CompileModule(string sourceFile, string outputKo)
    {
        RunTool(
            "gcc",
            "-c",
            "-ffreestanding",
            "-fno-pic",
            "-fno-stack-protector",
            "-fno-asynchronous-unwind-tables",
            "-O2",
            sourceFile,
            "-o",
            outputKo);
    }

    private static void RunTool(string fileName, params string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start '{fileName}'.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Best-effort process cleanup
            }
            throw new TimeoutException($"Command '{fileName} {string.Join(' ', args)}' timed out after 60 seconds.");
        }

        var stdout = stdoutTask.GetAwaiter().GetResult();
        var stderr = stderrTask.GetAwaiter().GetResult();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Command '{fileName} {string.Join(' ', args)}' failed with exit code {process.ExitCode}.\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        }
    }

    /// <summary>
    /// Creates a kmod_ctx configured with this fixture's ModulesDir and ConfigDir.
    /// </summary>
    public kmod_ctx CreateContext(bool includeConfig = true)
    {
        using var configPaths = includeConfig
            ? new NativeUtf8StringArray(ConfigDir)
            : new NativeUtf8StringArray();

        var ctx = kmod_new(ModulesDir, configPaths.Pointer);
        Assert.AreNotEqual(nint.Zero, ctx.Handle, "kmod_new returned null context.");
        return ctx;
    }

    public void Dispose()
    {
        TestPlatform.TryDeleteDirectory(RootDir);
    }
}

/// <summary>
/// Allocates a null-terminated native array of UTF-8 C strings (const char * const *) for libkmod APIs.
/// </summary>
internal sealed unsafe class NativeUtf8StringArray : IDisposable
{
    private byte** _array;
    private int _count;

    public byte** Pointer => _array;

    public NativeUtf8StringArray(params string[] values)
    {
        _count = values.Length;
        _array = (byte**)NativeMemory.AllocZeroed((nuint)(values.Length + 1), (nuint)sizeof(byte*));
        try
        {
            for (int i = 0; i < values.Length; i++)
            {
                var bytes = Encoding.UTF8.GetBytes(values[i]);
                var buf = (byte*)NativeMemory.Alloc((nuint)(bytes.Length + 1));
                fixed (byte* src = bytes)
                {
                    Buffer.MemoryCopy(src, buf, bytes.Length + 1, bytes.Length);
                }
                buf[bytes.Length] = 0;
                _array[i] = buf;
            }
            _array[values.Length] = null;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_array != null)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_array[i] != null)
                {
                    NativeMemory.Free(_array[i]);
                    _array[i] = null;
                }
            }
            NativeMemory.Free(_array);
            _array = null;
            _count = 0;
        }
    }
}

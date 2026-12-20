// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libkmod;

[TestClass]
public unsafe class LiveKernelModuleTests
{
    [TestMethod]
    public void DefaultContextCreationAndUnref()
    {
        TestPlatform.RequireLinuxNativeLibrary("libkmod", "libkmod.so.2", "libkmod.so");

        var ctx = kmod_new((ReadOnlySpan<char>)default, null);
        Assert.AreNotEqual(nint.Zero, ctx.Handle);
        try
        {
            var dirname = kmod_get_dirname(ctx);
            Assert.IsFalse(string.IsNullOrEmpty(dirname));
        }
        finally
        {
            Assert.AreEqual(nint.Zero, kmod_unref(ctx).Handle);
        }
    }

    [TestMethod]
    public void EnumerateLoadedKernelModulesAndInspectLiveState()
    {
        TestPlatform.RequireLinuxNativeLibrary("libkmod", "libkmod.so.2", "libkmod.so");

        var ctx = kmod_new((ReadOnlySpan<char>)default, null);
        Assert.AreNotEqual(nint.Zero, ctx.Handle);
        try
        {
            if (!File.Exists("/proc/modules"))
            {
                Assert.Inconclusive("/proc/modules is not available in this container.");
            }

            var beforeModules = ReadProcModuleNames();
            int rc = kmod_module_new_from_loaded(ctx, out var list);
            var afterModules = ReadProcModuleNames();

            Assert.AreEqual(0, rc, $"kmod_module_new_from_loaded failed with rc={rc}.");
            try
            {
                var loadedNames = new HashSet<string>(StringComparer.Ordinal);
                int inspectedWithLiveState = 0;

                for (var curr = list; curr.Handle != 0; curr = kmod_list_next(list, curr))
                {
                    var mod = kmod_module_get_module(curr);
                    Assert.AreNotEqual(nint.Zero, mod.Handle);
                    try
                    {
                        var name = kmod_module_get_name(mod);
                        Assert.IsFalse(string.IsNullOrEmpty(name));
                        loadedNames.Add(name);

                        var sysModuleDir = $"/sys/module/{name}";
                        var coresizePath = Path.Combine(sysModuleDir, "coresize");
                        var refcntPath = Path.Combine(sysModuleDir, "refcnt");
                        var initstatePath = Path.Combine(sysModuleDir, "initstate");

                        nint size = kmod_module_get_size(mod);
                        if (File.Exists(coresizePath))
                        {
                            Assert.IsGreaterThan(0, size, $"Expected positive size for loaded module '{name}', got {size}.");
                        }

                        if (File.Exists(refcntPath))
                        {
                            int refcnt = kmod_module_get_refcnt(mod);
                            // Re-check existence in case the module was unloaded concurrently
                            if (File.Exists(refcntPath))
                            {
                                Assert.IsGreaterThanOrEqualTo(0, refcnt, $"Unexpected refcnt={refcnt} for '{name}'.");
                            }
                        }

                        if (File.Exists(initstatePath))
                        {
                            int initstate = kmod_module_get_initstate(mod);
                            if (File.Exists(initstatePath))
                            {
                                Assert.IsGreaterThanOrEqualTo(0, initstate, $"Unexpected initstate={initstate} for '{name}'.");
                                var stateStr = kmod_module_initstate_str((kmod_module_initstate)initstate);
                                Assert.IsFalse(string.IsNullOrEmpty(stateStr));
                                inspectedWithLiveState++;
                            }
                        }

                        // Enumerate holders (if any) and properly release both modules and list
                        var holders = kmod_module_get_holders(mod);
                        if (holders.Handle != 0)
                        {
                            try
                            {
                                for (var h = holders; h.Handle != 0; h = kmod_list_next(holders, h))
                                {
                                    var holderMod = kmod_module_get_module(h);
                                    Assert.AreNotEqual(nint.Zero, holderMod.Handle);
                                    try
                                    {
                                        Assert.IsFalse(string.IsNullOrEmpty(kmod_module_get_name(holderMod)));
                                    }
                                    finally
                                    {
                                        kmod_module_unref(holderMod);
                                    }
                                }
                            }
                            finally
                            {
                                kmod_module_unref_list(holders);
                            }
                        }

                        // Enumerate live sections if accessible (typically requires root on /sys/module/<name>/sections)
                        var sections = kmod_module_get_sections(mod);
                        if (sections.Handle != 0)
                        {
                            try
                            {
                                for (var s = sections; s.Handle != 0; s = kmod_list_next(sections, s))
                                {
                                    var secName = kmod_module_section_get_name(s);
                                    Assert.IsFalse(string.IsNullOrEmpty(secName));
                                    Assert.AreEqual(secName, Marshal.PtrToStringUTF8((nint)kmod_module_section_get_name_(s)));
                                    _ = kmod_module_section_get_address(s);
                                }
                            }
                            finally
                            {
                                kmod_module_section_free_list(sections);
                            }
                        }
                    }
                    finally
                    {
                        kmod_module_unref(mod);
                    }
                }

                // Compare exact set/count when surrounding /proc/modules snapshots are stable;
                // otherwise verify every module present in both snapshots was enumerated.
                if (beforeModules.SetEquals(afterModules))
                {
                    Assert.AreEqual(beforeModules.Count, loadedNames.Count, "Loaded module count should match stable /proc/modules snapshot.");
                }
                else
                {
                    foreach (var stableName in beforeModules.Intersect(afterModules))
                    {
                        Assert.IsTrue(loadedNames.Contains(stableName), $"Expected stable loaded module '{stableName}' to be enumerated.");
                    }
                }

                if (beforeModules.Count > 0 && afterModules.Count > 0 && Directory.Exists("/sys/module"))
                {
                    Assert.IsGreaterThan(0, inspectedWithLiveState, "Expected at least one loaded module with readable /sys/module live state.");
                }
            }
            finally
            {
                if (list.Handle != 0)
                {
                    kmod_module_unref_list(list);
                }
            }
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    private static HashSet<string> ReadProcModuleNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in File.ReadAllLines("/proc/modules"))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            int spaceIdx = line.IndexOf(' ');
            var name = spaceIdx > 0 ? line[..spaceIdx] : line.Trim();
            if (!string.IsNullOrEmpty(name))
            {
                names.Add(name.Replace('-', '_'));
            }
        }
        return names;
    }
}

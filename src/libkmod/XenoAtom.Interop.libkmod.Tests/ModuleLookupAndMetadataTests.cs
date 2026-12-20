// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libkmod;

[TestClass]
public unsafe class ModuleLookupAndMetadataTests
{
    private static SyntheticKmodFixture? _fixture;
    private static string? _fixtureSkipReason;

    [ClassInitialize]
    public static void ClassInit(TestContext _)
    {
        SyntheticKmodFixture.TryCreate(out _fixture, out _fixtureSkipReason);
    }

    [ClassCleanup]
    public static void ClassCleanup()
    {
        _fixture?.Dispose();
        _fixture = null;
        _fixtureSkipReason = null;
    }

    [TestMethod]
    public void ModuleNewFromNameNormalizationAndRefcounting()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext();
        try
        {
            // Hyphens are normalized to underscores by libkmod
            int rc = kmod_module_new_from_name(ctx, "xeno-child", out var mod);
            Assert.AreEqual(0, rc);
            Assert.AreNotEqual(nint.Zero, mod.Handle);
            try
            {
                Assert.AreEqual("xeno_child", kmod_module_get_name(mod));
                Assert.AreEqual("xeno_child", Marshal.PtrToStringUTF8((nint)kmod_module_get_name_(mod)));

                var modRef = kmod_module_ref(mod);
                Assert.AreEqual(mod, modRef);

                // First unref drops refcount from 2 to 1 and returns mod
                var afterFirst = kmod_module_unref(modRef);
                Assert.AreEqual(mod, afterFirst);
            }
            finally
            {
                // Final unref drops refcount from 1 to 0 and returns NULL
                var afterFinal = kmod_module_unref(mod);
                Assert.AreEqual(nint.Zero, afterFinal.Handle);
            }
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    [TestMethod]
    public void ModuleNewFromNameLookupResolvesNamesOnly()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext();
        try
        {
            Assert.AreEqual(0, kmod_load_resources(ctx));

            // Lookup loadable module by name
            Assert.AreEqual(0, kmod_module_new_from_name_lookup(ctx, "xeno_child", out var child));
            Assert.AreNotEqual(nint.Zero, child.Handle);
            try
            {
                Assert.AreEqual("xeno_child", kmod_module_get_name(child));
                Assert.AreEqual(Path.GetFullPath(fixture.ChildKoPath), kmod_module_get_path(child));
            }
            finally
            {
                kmod_module_unref(child);
            }

            // Lookup builtin module by name
            Assert.AreEqual(0, kmod_module_new_from_name_lookup(ctx, "xeno_builtin", out var builtin));
            Assert.AreNotEqual(nint.Zero, builtin.Handle);
            try
            {
                Assert.AreEqual("xeno_builtin", kmod_module_get_name(builtin));
                Assert.IsNull(kmod_module_get_path(builtin));
            }
            finally
            {
                kmod_module_unref(builtin);
            }

            // Aliases must NOT be resolved by kmod_module_new_from_name_lookup
            Assert.AreEqual(0, kmod_module_new_from_name_lookup(ctx, "xeno-alias-child", out var notFoundAlias));
            Assert.AreEqual(nint.Zero, notFoundAlias.Handle);

            Assert.AreEqual(0, kmod_module_new_from_name_lookup(ctx, "xenotest:alpha123", out var notFoundModalias));
            Assert.AreEqual(nint.Zero, notFoundModalias.Handle);
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    [TestMethod]
    public void ModuleNewFromPathLoadsKoAndRejectsMissingFile()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext();
        try
        {
            Assert.AreEqual(0, kmod_module_new_from_path(ctx, fixture.ChildKoPath, out var mod));
            Assert.AreNotEqual(nint.Zero, mod.Handle);
            try
            {
                Assert.AreEqual("xeno_child", kmod_module_get_name(mod));
                Assert.AreEqual(Path.GetFullPath(fixture.ChildKoPath), kmod_module_get_path(mod));
                Assert.AreEqual(Path.GetFullPath(fixture.ChildKoPath), Marshal.PtrToStringUTF8((nint)kmod_module_get_path_(mod)));
            }
            finally
            {
                kmod_module_unref(mod);
            }

            // Nonexistent path returns < 0 (-ENOENT)
            var missingPath = Path.Combine(fixture.MiscDir, "does_not_exist.ko");
            int rc = kmod_module_new_from_path(ctx, missingPath, out var missing);
            Assert.IsLessThan(0, rc);
            Assert.AreEqual(nint.Zero, missing.Handle);
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    [TestMethod]
    public void ModuleNewFromLookupByNameConfigAliasModaliasSymbolAndBuiltin()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext();
        try
        {
            Assert.AreEqual(0, kmod_load_resources(ctx));

            // 1. Direct module name
            CollectionAssert.AreEqual(new[] { "xeno_base" }, LookupModuleNames(ctx, "xeno_base"));

            // 2. Config alias from xenotest.conf
            CollectionAssert.AreEqual(new[] { "xeno_child" }, LookupModuleNames(ctx, "xeno-alias-child"));

            // 3. ELF .modinfo modalias (xenotest:alpha* -> xeno_child)
            CollectionAssert.AreEqual(new[] { "xeno_child" }, LookupModuleNames(ctx, "xenotest:alpha123"));

            // 4. ELF exported symbol alias (symbol:xeno_base_helper -> xeno_base)
            CollectionAssert.AreEqual(new[] { "xeno_base" }, LookupModuleNames(ctx, "symbol:xeno_base_helper"));

            // 5. Builtin module by name, config alias, and builtin modalias
            CollectionAssert.AreEqual(new[] { "xeno_builtin" }, LookupModuleNames(ctx, "xeno_builtin"));
            CollectionAssert.AreEqual(new[] { "xeno_builtin" }, LookupModuleNames(ctx, "xeno-alias-builtin"));
            CollectionAssert.AreEqual(new[] { "xeno_builtin" }, LookupModuleNames(ctx, "xenotest:builtin99"));

            // 6. Multi-match modalias (xenotest:multi* -> xeno_child + xeno_extra)
            var multi = LookupModuleNames(ctx, "xenotest:multi42");
            Assert.HasCount(2, multi);
            CollectionAssert.AreEquivalent(new[] { "xeno_child", "xeno_extra" }, multi);

            // 7. Unknown alias -> rc == 0, empty list
            Assert.AreEqual(0, kmod_module_new_from_lookup(ctx, "xenotest:no_such_device", out var emptyList));
            Assert.AreEqual(nint.Zero, emptyList.Handle);
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    [TestMethod]
    public void ListTraversalForwardReverseAndSingleElement()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext();
        try
        {
            Assert.AreEqual(0, kmod_load_resources(ctx));

            // Multi-element list (2 modules matching xenotest:multi42)
            Assert.AreEqual(0, kmod_module_new_from_lookup(ctx, "xenotest:multi42", out var multiList));
            Assert.AreNotEqual(nint.Zero, multiList.Handle);
            try
            {
                // prev of head is NULL
                Assert.AreEqual(nint.Zero, kmod_list_prev(multiList, multiList).Handle);

                var forward = new List<string>();
                for (var curr = multiList; curr.Handle != 0; curr = kmod_list_next(multiList, curr))
                {
                    var mod = kmod_module_get_module(curr);
                    Assert.AreNotEqual(nint.Zero, mod.Handle);
                    try
                    {
                        forward.Add(kmod_module_get_name(mod));
                    }
                    finally
                    {
                        kmod_module_unref(mod);
                    }
                }

                Assert.HasCount(2, forward);

                var last = kmod_list_last(multiList);
                Assert.AreNotEqual(nint.Zero, last.Handle);
                Assert.AreNotEqual(multiList, last);
                Assert.AreEqual(nint.Zero, kmod_list_next(multiList, last).Handle);

                var reverse = new List<string>();
                for (var curr = last; curr.Handle != 0; curr = kmod_list_prev(multiList, curr))
                {
                    var mod = kmod_module_get_module(curr);
                    Assert.AreNotEqual(nint.Zero, mod.Handle);
                    try
                    {
                        reverse.Add(kmod_module_get_name(mod));
                    }
                    finally
                    {
                        kmod_module_unref(mod);
                    }
                }

                reverse.Reverse();
                CollectionAssert.AreEqual(forward, reverse);
            }
            finally
            {
                Assert.AreEqual(0, kmod_module_unref_list(multiList));
            }

            // Single-element list: kmod_list_last(head) == head
            Assert.AreEqual(0, kmod_module_new_from_lookup(ctx, "xenotest:alpha123", out var singleList));
            Assert.AreNotEqual(nint.Zero, singleList.Handle);
            try
            {
                Assert.AreEqual(singleList, kmod_list_last(singleList));
                Assert.AreEqual(nint.Zero, kmod_list_next(singleList, singleList).Handle);
                Assert.AreEqual(nint.Zero, kmod_list_prev(singleList, singleList).Handle);
            }
            finally
            {
                Assert.AreEqual(0, kmod_module_unref_list(singleList));
            }
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    [TestMethod]
    public void ModuleMetadataOptionsCommandsDependenciesSoftdepsAndWeakdeps()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext();
        try
        {
            Assert.AreEqual(0, kmod_load_resources(ctx));

            // xeno_child metadata
            Assert.AreEqual(0, kmod_module_new_from_name_lookup(ctx, "xeno_child", out var child));
            Assert.AreNotEqual(nint.Zero, child.Handle);
            try
            {
                Assert.AreEqual("xeno_child", kmod_module_get_name(child));
                Assert.AreEqual(Path.GetFullPath(fixture.ChildKoPath), kmod_module_get_path(child));
                Assert.AreEqual("debug=1 mode=3", kmod_module_get_options(child));
                Assert.AreEqual("debug=1 mode=3", Marshal.PtrToStringUTF8((nint)kmod_module_get_options_(child)));
                Assert.IsNull(kmod_module_get_install_commands(child));
                Assert.IsNull(kmod_module_get_remove_commands(child));

                // Hard dependency from modules.dep.bin -> xeno_base
                var deps = kmod_module_get_dependencies(child);
                Assert.AreNotEqual(nint.Zero, deps.Handle, "Expected xeno_child to have dependency xeno_base.");
                try
                {
                    var depNames = ExtractModuleNames(deps);
                    CollectionAssert.AreEqual(new[] { "xeno_base" }, depNames);
                }
                finally
                {
                    kmod_module_unref_list(deps);
                }

                // Softdeps: pre: xeno_base, post: xeno_extra
                Assert.AreEqual(0, kmod_module_get_softdeps(child, out var pre, out var post));
                try
                {
                    var preNames = ExtractModuleNames(pre);
                    var postNames = ExtractModuleNames(post);
                    CollectionAssert.Contains(preNames, "xeno_base");
                    CollectionAssert.Contains(postNames, "xeno_extra");
                }
                finally
                {
                    if (pre.Handle != 0) kmod_module_unref_list(pre);
                    if (post.Handle != 0) kmod_module_unref_list(post);
                }

                // Weakdeps: xeno_extra (introduced in kmod 33)
                if (SyntheticKmodFixture.HasExport("kmod_module_get_weakdeps"))
                {
                    Assert.AreEqual(0, kmod_module_get_weakdeps(child, out var weak));
                    try
                    {
                        var weakNames = ExtractModuleNames(weak);
                        CollectionAssert.Contains(weakNames, "xeno_extra");
                    }
                    finally
                    {
                        if (weak.Handle != 0) kmod_module_unref_list(weak);
                    }
                }
                else if (TestPlatform.IsAlpineTestEnvironment)
                {
                    Assert.Fail("Expected kmod_module_get_weakdeps export in Alpine 3.25 libkmod.");
                }
            }
            finally
            {
                kmod_module_unref(child);
            }

            // xeno_base metadata: install/remove commands and no hard dependencies
            Assert.AreEqual(0, kmod_module_new_from_name_lookup(ctx, "xeno_base", out var baseMod));
            Assert.AreNotEqual(nint.Zero, baseMod.Handle);
            try
            {
                Assert.AreEqual("/bin/true --install-base", kmod_module_get_install_commands(baseMod));
                Assert.AreEqual("/bin/true --install-base", Marshal.PtrToStringUTF8((nint)kmod_module_get_install_commands_(baseMod)));
                Assert.AreEqual("/bin/true --remove-base", kmod_module_get_remove_commands(baseMod));
                Assert.AreEqual("/bin/true --remove-base", Marshal.PtrToStringUTF8((nint)kmod_module_get_remove_commands_(baseMod)));

                var baseDeps = kmod_module_get_dependencies(baseMod);
                Assert.AreEqual(nint.Zero, baseDeps.Handle);

                // Unloaded synthetic module has no live kernel sections in /sys/module
                var sections = kmod_module_get_sections(baseMod);
                Assert.AreEqual(nint.Zero, sections.Handle);
            }
            finally
            {
                kmod_module_unref(baseMod);
            }
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    [TestMethod]
    public void ModuleElfInfoSymbolsDependencySymbolsAndVersions()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext();
        try
        {
            Assert.AreEqual(0, kmod_load_resources(ctx));

            // 1. Inspect xeno_base .modinfo and exported symbols (__ksymtab + __kcrctab)
            Assert.AreEqual(0, kmod_module_new_from_name_lookup(ctx, "xeno_base", out var baseMod));
            Assert.AreNotEqual(nint.Zero, baseMod.Handle);
            try
            {
                int infoCount = kmod_module_get_info(baseMod, out var infoList);
                Assert.IsGreaterThan(0, infoCount);
                Assert.AreNotEqual(nint.Zero, infoList.Handle);
                try
                {
                    var info = new List<(string Key, string Value)>();
                    for (var curr = infoList; curr.Handle != 0; curr = kmod_list_next(infoList, curr))
                    {
                        var key = kmod_module_info_get_key(curr);
                        var val = kmod_module_info_get_value(curr);
                        Assert.AreEqual(key, Marshal.PtrToStringUTF8((nint)kmod_module_info_get_key_(curr)));
                        Assert.AreEqual(val, Marshal.PtrToStringUTF8((nint)kmod_module_info_get_value_(curr)));
                        info.Add((key, val));
                    }

                    Assert.AreEqual(infoCount, info.Count);
                    CollectionAssert.Contains(info, ("license", "Dual BSD/GPL"));
                    CollectionAssert.Contains(info, ("description", "XenoAtom base test module"));
                    CollectionAssert.Contains(info, ("author", "XenoAtom"));
                    CollectionAssert.Contains(info, ("version", "1.0.0"));
                    CollectionAssert.Contains(info, ("alias", "xenotest:base*"));
                    CollectionAssert.Contains(info, ("parm", "debug:Enable debug logging"));
                    CollectionAssert.Contains(info, ("parmtype", "debug:bool"));
                }
                finally
                {
                    kmod_module_info_free_list(infoList);
                }

                // Exported symbols
                int symCount = kmod_module_get_symbols(baseMod, out var symList);
                Assert.IsGreaterThan(0, symCount, $"Expected exported symbols in xeno_base.ko, got rc={symCount}.");
                Assert.AreNotEqual(nint.Zero, symList.Handle);
                try
                {
                    var syms = new List<(string Name, ulong Crc)>();
                    for (var curr = symList; curr.Handle != 0; curr = kmod_list_next(symList, curr))
                    {
                        var name = kmod_module_symbol_get_symbol(curr);
                        var crc = kmod_module_symbol_get_crc(curr);
                        Assert.AreEqual(name, Marshal.PtrToStringUTF8((nint)kmod_module_symbol_get_symbol_(curr)));
                        syms.Add((name, crc));
                    }

                    Assert.IsTrue(
                        syms.Any(s => s.Name == "xeno_base_helper" && s.Crc == 0x12345678UL),
                        $"Expected xeno_base_helper (0x12345678), got: {string.Join(", ", syms.Select(s => $"{s.Name}=0x{s.Crc:X}"))}");
                }
                finally
                {
                    kmod_module_symbols_free_list(symList);
                }
            }
            finally
            {
                kmod_module_unref(baseMod);
            }

            // 2. Inspect xeno_child .modinfo, __versions, and dependency symbols
            Assert.AreEqual(0, kmod_module_new_from_name_lookup(ctx, "xeno_child", out var childMod));
            Assert.AreNotEqual(nint.Zero, childMod.Handle);
            try
            {
                // __versions section
                int verCount = kmod_module_get_versions(childMod, out var verList);
                Assert.AreEqual(2, verCount);
                Assert.AreNotEqual(nint.Zero, verList.Handle);
                try
                {
                    var versions = new List<(string Symbol, ulong Crc)>();
                    for (var curr = verList; curr.Handle != 0; curr = kmod_list_next(verList, curr))
                    {
                        var sym = kmod_module_version_get_symbol(curr);
                        var crc = kmod_module_version_get_crc(curr);
                        Assert.AreEqual(sym, Marshal.PtrToStringUTF8((nint)kmod_module_version_get_symbol_(curr)));
                        versions.Add((sym, crc));
                    }

                    CollectionAssert.Contains(versions, ("xeno_base_helper", 0x12345678UL));
                    CollectionAssert.Contains(versions, ("module_layout", 0x0000BEEFUL));
                }
                finally
                {
                    kmod_module_versions_free_list(verList);
                }

                // Dependency symbols
                int depSymCount = kmod_module_get_dependency_symbols(childMod, out var depSymList);
                Assert.IsGreaterThan(0, depSymCount);
                Assert.AreNotEqual(nint.Zero, depSymList.Handle);
                try
                {
                    var depSyms = new List<(string Symbol, ulong Crc, int Bind)>();
                    for (var curr = depSymList; curr.Handle != 0; curr = kmod_list_next(depSymList, curr))
                    {
                        var sym = kmod_module_dependency_symbol_get_symbol(curr);
                        var crc = kmod_module_dependency_symbol_get_crc(curr);
                        var bind = kmod_module_dependency_symbol_get_bind(curr);
                        Assert.AreEqual(sym, Marshal.PtrToStringUTF8((nint)kmod_module_dependency_symbol_get_symbol_(curr)));
                        depSyms.Add((sym, crc, bind));
                    }

                    Assert.IsTrue(
                        depSyms.Any(s => s.Symbol == "xeno_base_helper" && s.Crc == 0x12345678UL && s.Bind == 'U'),
                        $"Expected undefined dependency symbol xeno_base_helper (0x12345678, bind='U'), got: {string.Join(", ", depSyms.Select(s => $"{s.Symbol}=0x{s.Crc:X}:{(char)s.Bind}({s.Bind})"))}");
                }
                finally
                {
                    kmod_module_dependency_symbols_free_list(depSymList);
                }
            }
            finally
            {
                kmod_module_unref(childMod);
            }

            // 3. Builtin module .modinfo from modules.builtin.modinfo
            Assert.AreEqual(0, kmod_module_new_from_name_lookup(ctx, "xeno_builtin", out var builtinMod));
            Assert.AreNotEqual(nint.Zero, builtinMod.Handle);
            try
            {
                int builtinInfoCount = kmod_module_get_info(builtinMod, out var builtinInfo);
                Assert.IsGreaterThan(0, builtinInfoCount);
                Assert.AreNotEqual(nint.Zero, builtinInfo.Handle);
                try
                {
                    var entries = new List<(string Key, string Value)>();
                    for (var curr = builtinInfo; curr.Handle != 0; curr = kmod_list_next(builtinInfo, curr))
                    {
                        entries.Add((kmod_module_info_get_key(curr), kmod_module_info_get_value(curr)));
                    }

                    CollectionAssert.Contains(entries, ("license", "Dual BSD/GPL"));
                    CollectionAssert.Contains(entries, ("description", "XenoAtom builtin test module"));
                    CollectionAssert.Contains(entries, ("alias", "xenotest:builtin*"));
                }
                finally
                {
                    kmod_module_info_free_list(builtinInfo);
                }
            }
            finally
            {
                kmod_module_unref(builtinMod);
            }
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    [TestMethod]
    public void ModuleFiltersBlacklistAndBuiltinAndInitstate()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext();
        try
        {
            Assert.AreEqual(0, kmod_load_resources(ctx));

            // 1. Blacklist filter on multi-match list [xeno_child, xeno_extra] removes xeno_extra
            Assert.AreEqual(0, kmod_module_new_from_lookup(ctx, "xenotest:multi42", out var multiList));
            Assert.AreNotEqual(nint.Zero, multiList.Handle);
            try
            {
                Assert.AreEqual(0, kmod_module_apply_filter(ctx, KMOD_FILTER_BLACKLIST, multiList, out var filtered));
                Assert.AreNotEqual(nint.Zero, filtered.Handle);
                try
                {
                    CollectionAssert.AreEqual(new[] { "xeno_child" }, ExtractModuleNames(filtered));
                }
                finally
                {
                    kmod_module_unref_list(filtered);
                }

                // Deprecated kmod_module_get_filtered_blacklist should behave identically
                Assert.AreEqual(0, kmod_module_get_filtered_blacklist(ctx, multiList, out var legacyFiltered));
                Assert.AreNotEqual(nint.Zero, legacyFiltered.Handle);
                try
                {
                    CollectionAssert.AreEqual(new[] { "xeno_child" }, ExtractModuleNames(legacyFiltered));
                }
                finally
                {
                    kmod_module_unref_list(legacyFiltered);
                }

                // Builtin filter keeps both non-builtin loadable modules
                Assert.AreEqual(0, kmod_module_apply_filter(ctx, KMOD_FILTER_BUILTIN, multiList, out var nonBuiltin));
                try
                {
                    CollectionAssert.AreEquivalent(new[] { "xeno_child", "xeno_extra" }, ExtractModuleNames(nonBuiltin));
                }
                finally
                {
                    if (nonBuiltin.Handle != 0) kmod_module_unref_list(nonBuiltin);
                }
            }
            finally
            {
                kmod_module_unref_list(multiList);
            }

            // 2. Builtin filter on xeno_builtin removes it completely
            Assert.AreEqual(0, kmod_module_new_from_lookup(ctx, "xeno_builtin", out var builtinList));
            Assert.AreNotEqual(nint.Zero, builtinList.Handle);
            try
            {
                var builtinMod = kmod_module_get_module(builtinList);
                try
                {
                    Assert.AreEqual((int)KMOD_MODULE_BUILTIN, kmod_module_get_initstate(builtinMod));
                }
                finally
                {
                    kmod_module_unref(builtinMod);
                }

                Assert.AreEqual(0, kmod_module_apply_filter(ctx, KMOD_FILTER_BUILTIN, builtinList, out var filteredBuiltin));
                Assert.AreEqual(nint.Zero, filteredBuiltin.Handle, "Builtin module should be filtered out by KMOD_FILTER_BUILTIN.");
            }
            finally
            {
                kmod_module_unref_list(builtinList);
            }

            // 3. Initstate string translations
            Assert.AreEqual("builtin", kmod_module_initstate_str(KMOD_MODULE_BUILTIN));
            Assert.AreEqual("live", kmod_module_initstate_str(KMOD_MODULE_LIVE));
            Assert.AreEqual("coming", kmod_module_initstate_str(KMOD_MODULE_COMING));
            Assert.AreEqual("going", kmod_module_initstate_str(KMOD_MODULE_GOING));
            Assert.AreEqual("builtin", Marshal.PtrToStringUTF8((nint)kmod_module_initstate_str_(KMOD_MODULE_BUILTIN)));
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    [ThreadStatic]
    private static List<(string Name, bool Install, string? Options)>? _probeActions;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ProbePrintActionCallback(kmod_module mod, byte install, byte* options)
    {
        var name = kmod_module_get_name(mod);
        var opts = options != null ? Marshal.PtrToStringUTF8((nint)options) : null;
        _probeActions?.Add((name, install != 0, opts));
    }

    [TestMethod]
    public void DryRunProbeBlacklistAndPrintActionCallback()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext();
        try
        {
            Assert.AreEqual(0, kmod_load_resources(ctx));

            // 1. Blacklisted module stops early with KMOD_PROBE_APPLY_BLACKLIST
            Assert.AreEqual(0, kmod_module_new_from_name_lookup(ctx, "xeno_extra", out var extraMod));
            try
            {
                int rc = kmod_module_probe_insert_module(
                    extraMod,
                    KMOD_PROBE_DRY_RUN | KMOD_PROBE_APPLY_BLACKLIST,
                    (byte*)null,
                    null,
                    null,
                    null);
                Assert.AreEqual((int)KMOD_PROBE_APPLY_BLACKLIST, rc);
            }
            finally
            {
                kmod_module_unref(extraMod);
            }

            // 2. Dry-run probe of xeno_child resolves xeno_base (install command) + xeno_child (insmod) and invokes print_action
            Assert.AreEqual(0, kmod_module_new_from_name_lookup(ctx, "xeno_child", out var childMod));
            var actions = new List<(string Name, bool Install, string? Options)>();
            _probeActions = actions;
            try
            {
                int rc = kmod_module_probe_insert_module(
                    childMod,
                    KMOD_PROBE_DRY_RUN | KMOD_PROBE_IGNORE_LOADED,
                    "extra_arg=1",
                    null,
                    null,
                    &ProbePrintActionCallback);
                Assert.AreEqual(0, rc);
                Assert.IsTrue(
                    actions.Any(a => a.Name == "xeno_base" && a.Install),
                    $"Expected install action for xeno_base, got: {string.Join(", ", actions)}");
                Assert.IsTrue(
                    actions.Any(a => a.Name == "xeno_child" && !a.Install && a.Options is not null && a.Options.Contains("extra_arg=1")),
                    $"Expected insmod action for xeno_child with extra_arg=1, got: {string.Join(", ", actions)}");
            }
            finally
            {
                _probeActions = null;
                kmod_module_unref(childMod);
            }
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    [TestMethod]
    public void ReusingOutVariablesAcrossCallsDoesNotAbortOrLeakStaleHandles()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext();
        try
        {
            Assert.AreEqual(0, kmod_load_resources(ctx));

            // Reusing a non-zero kmod_list across kmod_module_new_from_lookup must not fail with -ENOSYS
            kmod_list list = new kmod_list(new nint(0x1234));
            Assert.AreEqual(0, kmod_module_new_from_lookup(ctx, "xeno_child", out list));
            Assert.AreNotEqual(nint.Zero, list.Handle);
            kmod_module_unref_list(list);
            // Deliberately keep stale non-zero handle in `list` and call again!
            Assert.AreEqual(0, kmod_module_new_from_lookup(ctx, "xeno_base", out list));
            Assert.AreNotEqual(nint.Zero, list.Handle);
            kmod_module_unref_list(list);

            // Reusing a non-zero kmod_module across kmod_module_new_from_name_lookup for a missing module must zero out handle
            kmod_module mod = new kmod_module(new nint(0x5678));
            Assert.AreEqual(0, kmod_module_new_from_name_lookup(ctx, "does_not_exist", out mod));
            Assert.AreEqual(nint.Zero, mod.Handle, "kmod_module_new_from_name_lookup must clear out parameter when module is not found.");

            // Reusing non-zero kmod_list variables across get_info/get_symbols/get_versions/get_dependency_symbols/get_softdeps/get_weakdeps
            // must not trigger libkmod's assert(*list == NULL) -> SIGABRT
            kmod_module baseMod = default;
            kmod_module childMod = default;
            try
            {
                Assert.AreEqual(0, kmod_module_new_from_name_lookup(ctx, "xeno_base", out baseMod));
                Assert.AreEqual(0, kmod_module_new_from_name_lookup(ctx, "xeno_child", out childMod));

                kmod_list reused = new kmod_list(new nint(0xDEAD));
                Assert.IsGreaterThan(0, kmod_module_get_info(baseMod, out reused));
                kmod_module_info_free_list(reused);

                // `reused` still holds the freed non-zero pointer; calling again must succeed without SIGABRT
                Assert.IsGreaterThan(0, kmod_module_get_info(childMod, out reused));
                kmod_module_info_free_list(reused);

                Assert.IsGreaterThan(0, kmod_module_get_symbols(baseMod, out reused));
                kmod_module_symbols_free_list(reused);

                Assert.IsGreaterThan(0, kmod_module_get_dependency_symbols(childMod, out reused));
                kmod_module_dependency_symbols_free_list(reused);

                Assert.IsGreaterThan(0, kmod_module_get_versions(childMod, out reused));
                kmod_module_versions_free_list(reused);

                kmod_list pre = new kmod_list(new nint(0xBEEF));
                kmod_list post = new kmod_list(new nint(0xCAFE));
                Assert.AreEqual(0, kmod_module_get_softdeps(childMod, out pre, out post));
                if (pre.Handle != 0) kmod_module_unref_list(pre);
                if (post.Handle != 0) kmod_module_unref_list(post);

                if (SyntheticKmodFixture.HasExport("kmod_module_get_weakdeps"))
                {
                    Assert.AreEqual(0, kmod_module_get_weakdeps(childMod, out reused));
                    if (reused.Handle != 0) kmod_module_unref_list(reused);
                }
            }
            finally
            {
                if (childMod.Handle != 0) kmod_module_unref(childMod);
                if (baseMod.Handle != 0) kmod_module_unref(baseMod);
            }
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    private static List<string> LookupModuleNames(kmod_ctx ctx, string alias)
    {
        int rc = kmod_module_new_from_lookup(ctx, alias, out var list);
        Assert.AreEqual(0, rc, $"kmod_module_new_from_lookup('{alias}') failed with rc={rc}.");
        if (list.Handle == 0)
        {
            return new List<string>();
        }

        try
        {
            return ExtractModuleNames(list);
        }
        finally
        {
            kmod_module_unref_list(list);
        }
    }

    private static List<string> ExtractModuleNames(kmod_list list)
    {
        var names = new List<string>();
        for (var curr = list; curr.Handle != 0; curr = kmod_list_next(list, curr))
        {
            var mod = kmod_module_get_module(curr);
            Assert.AreNotEqual(nint.Zero, mod.Handle);
            try
            {
                names.Add(kmod_module_get_name(mod));
            }
            finally
            {
                kmod_module_unref(mod);
            }
        }
        return names;
    }
}

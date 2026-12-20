// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libkmod;

[TestClass]
public unsafe class ResourcesAndIndexTests
{
    [TestMethod]
    public void LoadUnloadAndValidateResources()
    {
        using var fixture = SyntheticKmodFixture.RequireAndCreate();
        var ctx = fixture.CreateContext();
        try
        {
            Assert.AreEqual(0, kmod_load_resources(ctx));
            Assert.AreEqual(KMOD_RESOURCES_OK, kmod_validate_resources(ctx));

            // Unload and reload cycle
            kmod_unload_resources(ctx);
            Assert.AreEqual(0, kmod_load_resources(ctx));
            Assert.AreEqual(KMOD_RESOURCES_OK, kmod_validate_resources(ctx));

            // Touching an index file (modules.dep.bin) invalidates loaded indexes -> MUST_RELOAD
            var depBinPath = Path.Combine(fixture.ModulesDir, "modules.dep.bin");
            Assert.IsTrue(File.Exists(depBinPath));
            var futureTime = File.GetLastWriteTimeUtc(depBinPath).AddSeconds(5);
            File.SetLastWriteTimeUtc(depBinPath, futureTime);

            Assert.AreEqual(KMOD_RESOURCES_MUST_RELOAD, kmod_validate_resources(ctx));

            // Reloading resources resolves MUST_RELOAD back to OK
            kmod_unload_resources(ctx);
            Assert.AreEqual(0, kmod_load_resources(ctx));
            Assert.AreEqual(KMOD_RESOURCES_OK, kmod_validate_resources(ctx));

            // Modifying the watched config directory (adding a new .conf file / updating its mtime) invalidates the context -> MUST_RECREATE
            var extraConf = Path.Combine(fixture.ConfigDir, "zz_added.conf");
            File.WriteAllText(extraConf, "# added config\n");
            Directory.SetLastWriteTimeUtc(fixture.ConfigDir, Directory.GetLastWriteTimeUtc(fixture.ConfigDir).AddSeconds(5));

            Assert.AreEqual(KMOD_RESOURCES_MUST_RECREATE, kmod_validate_resources(ctx));
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    [TestMethod]
    public void DumpAllModuleIndexesToFileDescriptor()
    {
        using var fixture = SyntheticKmodFixture.RequireAndCreate();
        var dumpDir = TestPlatform.CreateTempDirectory("libkmod-dump");
        kmod_ctx ctx = default;
        try
        {
            ctx = fixture.CreateContext();
            Assert.AreEqual(0, kmod_load_resources(ctx));

            var depDump = DumpIndexToString(ctx, KMOD_INDEX_MODULES_DEP, Path.Combine(dumpDir, "dep.txt"));
            StringAssert.Contains(depDump, "xeno_base");
            StringAssert.Contains(depDump, "xeno_child");
            StringAssert.Contains(depDump, "kernel/drivers/misc/xeno_child.ko: kernel/drivers/misc/xeno_base.ko");

            var aliasDump = DumpIndexToString(ctx, KMOD_INDEX_MODULES_ALIAS, Path.Combine(dumpDir, "alias.txt"));
            StringAssert.Contains(aliasDump, "xenotest:alpha*");
            StringAssert.Contains(aliasDump, "xeno_child");
            StringAssert.Contains(aliasDump, "xenotest:base*");
            StringAssert.Contains(aliasDump, "xeno_base");

            var symbolDump = DumpIndexToString(ctx, KMOD_INDEX_MODULES_SYMBOL, Path.Combine(dumpDir, "symbol.txt"));
            StringAssert.Contains(symbolDump, "symbol:xeno_base_helper");
            StringAssert.Contains(symbolDump, "xeno_base");

            var builtinDump = DumpIndexToString(ctx, KMOD_INDEX_MODULES_BUILTIN, Path.Combine(dumpDir, "builtin.txt"));
            StringAssert.Contains(builtinDump, "xeno_builtin");

            var builtinAliasDump = DumpIndexToString(ctx, KMOD_INDEX_MODULES_BUILTIN_ALIAS, Path.Combine(dumpDir, "builtin_alias.txt"));
            StringAssert.Contains(builtinAliasDump, "xenotest:builtin*");
            StringAssert.Contains(builtinAliasDump, "xeno_builtin");
        }
        finally
        {
            if (ctx.Handle != 0)
            {
                kmod_unref(ctx);
            }
            TestPlatform.TryDeleteDirectory(dumpDir);
        }
    }

    private static string DumpIndexToString(kmod_ctx ctx, kmod_index indexType, string outputPath)
    {
        using (var handle = File.OpenHandle(outputPath, FileMode.Create, FileAccess.ReadWrite, FileShare.Read))
        {
            int fd = (int)handle.DangerousGetHandle();
            int rc = kmod_dump_index(ctx, indexType, fd);
            Assert.AreEqual(0, rc, $"kmod_dump_index failed for {indexType} with rc={rc}.");
        }

        return File.ReadAllText(outputPath);
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libkmod;

[TestClass]
public unsafe class ConfigIteratorTests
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
    public void ConfigIteratorsReturnAllDirectives()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext();
        try
        {
            var blacklists = ReadConfigEntries(kmod_config_get_blacklists(ctx));
            Assert.IsTrue(
                blacklists.Any(e => e.Key == "xeno_extra" && e.Value is null),
                $"Expected blacklist entry for xeno_extra, got: {FormatEntries(blacklists)}");

            var installCmds = ReadConfigEntries(kmod_config_get_install_commands(ctx));
            Assert.IsTrue(
                installCmds.Any(e => e.Key == "xeno_base" && e.Value == "/bin/true --install-base"),
                $"Expected install command for xeno_base, got: {FormatEntries(installCmds)}");

            var removeCmds = ReadConfigEntries(kmod_config_get_remove_commands(ctx));
            Assert.IsTrue(
                removeCmds.Any(e => e.Key == "xeno_base" && e.Value == "/bin/true --remove-base"),
                $"Expected remove command for xeno_base, got: {FormatEntries(removeCmds)}");

            var aliases = ReadConfigEntries(kmod_config_get_aliases(ctx));
            Assert.IsTrue(
                aliases.Any(e => e.Key == "xeno_alias_child" && e.Value == "xeno_child"),
                $"Expected alias xeno_alias_child -> xeno_child, got: {FormatEntries(aliases)}");
            Assert.IsTrue(
                aliases.Any(e => e.Key == "xeno_alias_builtin" && e.Value == "xeno_builtin"),
                $"Expected alias xeno_alias_builtin -> xeno_builtin, got: {FormatEntries(aliases)}");

            var options = ReadConfigEntries(kmod_config_get_options(ctx));
            Assert.IsTrue(
                options.Any(e => e.Key == "xeno_child" && e.Value == "debug=1 mode=3"),
                $"Expected options for xeno_child, got: {FormatEntries(options)}");

            var softdeps = ReadConfigEntries(kmod_config_get_softdeps(ctx));
            Assert.IsTrue(
                softdeps.Any(e => e.Key == "xeno_child" && e.Value is not null && e.Value.Contains("pre: xeno_base") && e.Value.Contains("post: xeno_extra")),
                $"Expected softdep for xeno_child, got: {FormatEntries(softdeps)}");

            if (SyntheticKmodFixture.HasExport("kmod_config_get_weakdeps"))
            {
                var weakdeps = ReadConfigEntries(kmod_config_get_weakdeps(ctx));
                Assert.IsTrue(
                    weakdeps.Any(e => e.Key == "xeno_child" && e.Value is not null && e.Value.Contains("xeno_extra")),
                    $"Expected weakdep for xeno_child, got: {FormatEntries(weakdeps)}");
            }
            else if (TestPlatform.IsAlpineTestEnvironment)
            {
                Assert.Fail("Expected kmod_config_get_weakdeps export in Alpine 3.25 libkmod.");
            }
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    [TestMethod]
    public void ConfigIteratorSupportsAutoRecyclingAndRawPointers()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext();
        try
        {
            var iter = kmod_config_get_aliases(ctx);
            Assert.AreNotEqual(nint.Zero, iter.Handle);
            try
            {
                var firstPass = new List<(string Key, string? Value)>();
                while (kmod_config_iter_next(iter))
                {
                    var key = kmod_config_iter_get_key(iter);
                    var val = kmod_config_iter_get_value(iter);
                    var rawKey = Marshal.PtrToStringUTF8((nint)kmod_config_iter_get_key_(iter));
                    var rawValPtr = kmod_config_iter_get_value_(iter);
                    var rawVal = rawValPtr != null ? Marshal.PtrToStringUTF8((nint)rawValPtr) : null;

                    Assert.AreEqual(key, rawKey);
                    Assert.AreEqual(val, rawVal);
                    firstPass.Add((key, val));
                }

                Assert.IsGreaterThanOrEqualTo(2, firstPass.Count);

                // kmod_config_iter_next is documented as auto-recycling after returning false
                var secondPass = new List<(string Key, string? Value)>();
                while (kmod_config_iter_next(iter))
                {
                    secondPass.Add((kmod_config_iter_get_key(iter), kmod_config_iter_get_value(iter)));
                }

                CollectionAssert.AreEqual(firstPass, secondPass);
            }
            finally
            {
                kmod_config_iter_free_iter(iter);
            }
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    [TestMethod]
    public void EmptyConfigPathsSkipsModprobeConfiguration()
    {
        var fixture = SyntheticKmodFixture.RequireFixture(_fixture, _fixtureSkipReason);

        var ctx = fixture.CreateContext(includeConfig: false);
        try
        {
            var blacklists = ReadConfigEntries(kmod_config_get_blacklists(ctx));
            Assert.IsFalse(blacklists.Any(e => e.Key == "xeno_extra"), "Expected xenotest.conf blacklist to be skipped.");

            var aliases = ReadConfigEntries(kmod_config_get_aliases(ctx));
            Assert.IsFalse(aliases.Any(e => e.Key == "xeno_alias_child"), "Expected xenotest.conf aliases to be skipped.");

            // Note: libkmod still parses kernel command-line options from /proc/cmdline even with an empty config_paths vector,
            // so assert that none of our xenotest.conf module options are loaded.
            var options = ReadConfigEntries(kmod_config_get_options(ctx));
            Assert.IsFalse(options.Any(e => e.Key == "xeno_child"), "Expected xenotest.conf options to be skipped.");

            var installCmds = ReadConfigEntries(kmod_config_get_install_commands(ctx));
            Assert.IsFalse(installCmds.Any(e => e.Key == "xeno_base"), "Expected xenotest.conf install commands to be skipped.");

            var removeCmds = ReadConfigEntries(kmod_config_get_remove_commands(ctx));
            Assert.IsFalse(removeCmds.Any(e => e.Key == "xeno_base"), "Expected xenotest.conf remove commands to be skipped.");
        }
        finally
        {
            kmod_unref(ctx);
        }
    }

    private static List<(string Key, string? Value)> ReadConfigEntries(kmod_config_iter iter)
    {
        Assert.AreNotEqual(nint.Zero, iter.Handle, "Expected non-null config iterator.");
        var entries = new List<(string Key, string? Value)>();
        try
        {
            while (kmod_config_iter_next(iter))
            {
                entries.Add((kmod_config_iter_get_key(iter), kmod_config_iter_get_value(iter)));
            }
        }
        finally
        {
            kmod_config_iter_free_iter(iter);
        }
        return entries;
    }

    private static string FormatEntries(List<(string Key, string? Value)> entries) =>
        string.Join(", ", entries.Select(e => $"{e.Key}={e.Value ?? "<null>"}"));
}

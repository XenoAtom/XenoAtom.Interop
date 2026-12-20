// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.musl;

[TestClass]
public unsafe class SystemProcessTimeTests
{
    private static string ReadFixedNullTerminatedAscii(byte* ptr, int maxLen)
    {
        var span = new ReadOnlySpan<byte>(ptr, maxLen);
        var zeroIdx = span.IndexOf((byte)0);
        if (zeroIdx >= 0)
        {
            span = span[..zeroIdx];
        }
        return Encoding.UTF8.GetString(span);
    }

    [TestMethod]
    public void TestUname()
    {
        TestPlatform.RequireMusl();

        utsname info = default;
        Assert.AreEqual(0, uname(ref info));

        var sysname = ReadFixedNullTerminatedAscii(info.sysname, 65);
        var nodename = ReadFixedNullTerminatedAscii(info.nodename, 65);
        var release = ReadFixedNullTerminatedAscii(info.release, 65);
        var version = ReadFixedNullTerminatedAscii(info.version, 65);
        var machine = ReadFixedNullTerminatedAscii(info.machine, 65);

        Assert.AreEqual("Linux", sysname);
        Assert.IsFalse(string.IsNullOrWhiteSpace(nodename));
        Assert.IsFalse(string.IsNullOrWhiteSpace(release));
        Assert.IsFalse(string.IsNullOrWhiteSpace(version));

        var expectedMachine = TestPlatform.IsX64 ? "x86_64" : "aarch64";
        Assert.AreEqual(expectedMachine, machine);
    }

    [TestMethod]
    public void TestProcessAndUserIds()
    {
        TestPlatform.RequireMusl();

        var pid = getpid();
        var ppid = getppid();
        var tid = gettid();

        Assert.IsTrue(pid.Value > 0);
        Assert.AreEqual(Environment.ProcessId, pid.Value);
        Assert.IsTrue(ppid.Value >= 0);
        Assert.IsTrue(tid.Value > 0);

        var pgidSelf = getpgid(0);
        var pgidExplicit = getpgid(pid);
        var pgrp = getpgrp();
        Assert.AreEqual(pgidSelf, pgidExplicit);
        Assert.AreEqual(pgrp, pgidSelf);
        Assert.IsTrue(pgidSelf.Value > 0);

        var sidSelf = getsid(0);
        var sidExplicit = getsid(pid);
        Assert.AreEqual(sidSelf, sidExplicit);
        Assert.IsTrue(sidSelf.Value > 0);

        // User/group IDs are valid unsigned integers (often 0 inside Docker containers).
        var uid = getuid();
        var euid = geteuid();
        var gid = getgid();
        var egid = getegid();
        Assert.AreEqual(uid, euid);
        Assert.AreEqual(gid, egid);

        // getgroups (validates unsized array parameter gid_t* without extra ref indirection)
        var groupCount = getgroups(0, null);
        Assert.IsTrue(groupCount >= 0, $"getgroups(0, null) failed: errno={errno}");
        if (groupCount > 0)
        {
            var groups = new gid_t[groupCount];
            fixed (gid_t* pGroups = groups)
            {
                var actualCount = getgroups(groupCount, pGroups);
                Assert.AreEqual(groupCount, actualCount, $"getgroups({groupCount}, ptr) failed: errno={errno}");
            }
        }

        // Hostname check
        byte* hostBuf = stackalloc byte[256];
        Assert.AreEqual(0, gethostname(hostBuf, 256));
        var hostname = ReadFixedNullTerminatedAscii(hostBuf, 256);
        Assert.IsFalse(string.IsNullOrWhiteSpace(hostname));
    }

    [TestMethod]
    public void TestArchSpecificSyscallGetpidAndGettid()
    {
        TestPlatform.RequireMusl();

        nint sysGetPid;
        nint sysGetTid;
        if (TestPlatform.IsX64)
        {
            sysGetPid = musl.x86_64.SYS_getpid;
            sysGetTid = musl.x86_64.SYS_gettid;
        }
        else if (TestPlatform.IsArm64)
        {
            sysGetPid = musl.aarch64.SYS_getpid;
            sysGetTid = musl.aarch64.SYS_gettid;
        }
        else
        {
            Assert.Fail($"Unsupported architecture: {RuntimeInformation.OSArchitecture}");
            return;
        }

        var pidViaSyscall = syscall(sysGetPid);
        var tidViaSyscall = syscall(sysGetTid);

        Assert.AreEqual((nint)getpid().Value, pidViaSyscall);
        Assert.AreEqual((nint)gettid().Value, tidViaSyscall);

        // Verify gettid on a dedicated worker thread differs from main thread's tid while getpid stays identical.
        nint workerPid = 0;
        nint workerTid = 0;
        var thread = new Thread(() =>
        {
            workerPid = syscall(sysGetPid);
            workerTid = syscall(sysGetTid);
        });
        thread.Start();
        thread.Join();

        Assert.AreEqual(pidViaSyscall, workerPid);
        Assert.IsTrue(workerTid > 0);
        Assert.AreNotEqual(tidViaSyscall, workerTid);
    }

    [TestMethod]
    public void TestSysconfAndSysinfo()
    {
        TestPlatform.RequireMusl();

        var pageSize = sysconf(_SC_PAGESIZE);
        Assert.IsTrue(pageSize >= 4096 && (pageSize & (pageSize - 1)) == 0, $"Invalid page size: {pageSize}");
        Assert.AreEqual(Environment.SystemPageSize, (int)pageSize);
        Assert.AreEqual((int)pageSize, getpagesize());

        var onlineProcs = sysconf(_SC_NPROCESSORS_ONLN);
        Assert.IsTrue(onlineProcs >= 1);
        Assert.AreEqual((int)onlineProcs, get_nprocs());
        Assert.IsTrue(get_nprocs_conf() >= get_nprocs());

        var openMax = sysconf(_SC_OPEN_MAX);
        Assert.IsTrue(openMax >= 64);

        var clkTck = sysconf(_SC_CLK_TCK);
        Assert.IsTrue(clkTck > 0);

        Assert.IsTrue(get_phys_pages() > 0);
        Assert.IsTrue(get_avphys_pages() >= 0);

        sysinfo_t info = default;
        Assert.AreEqual(0, sysinfo(ref info));
        Assert.IsTrue(info.uptime > 0);
        Assert.IsTrue(info.totalram > 0);
        Assert.IsTrue(info.procs >= 1);
        Assert.IsTrue(info.mem_unit >= 1);
    }

    [TestMethod]
    public void TestGetrlimitPrlimitAndGetrusage()
    {
        TestPlatform.RequireMusl();

        rlimit nofile = default;
        Assert.AreEqual(0, getrlimit(RLIMIT_NOFILE, ref nofile));
        Assert.IsTrue(nofile.rlim_cur.Value > 0);
        Assert.IsTrue(nofile.rlim_max.Value >= nofile.rlim_cur.Value);

        // Query via prlimit with null new_limit (read-only)
        rlimit prNofile = default;
        Assert.AreEqual(0, prlimit(0, RLIMIT_NOFILE, in System.Runtime.CompilerServices.Unsafe.NullRef<rlimit>(), ref prNofile));
        Assert.AreEqual(nofile.rlim_cur, prNofile.rlim_cur);
        Assert.AreEqual(nofile.rlim_max, prNofile.rlim_max);

        rlimit stackLimit = default;
        Assert.AreEqual(0, getrlimit(RLIMIT_STACK, ref stackLimit));
        Assert.IsTrue(stackLimit.rlim_cur.Value > 0);

        rusage usageSelf = default;
        Assert.AreEqual(0, getrusage(RUSAGE_SELF, ref usageSelf));
        Assert.IsTrue(usageSelf.ru_utime.tv_sec.Value >= 0);
        Assert.IsTrue(usageSelf.ru_stime.tv_sec.Value >= 0);
        Assert.IsTrue(usageSelf.ru_maxrss > 0);

        rusage usageThread = default;
        Assert.AreEqual(0, getrusage(RUSAGE_THREAD, ref usageThread));
        Assert.IsTrue(usageThread.ru_utime.tv_sec.Value >= 0);
    }

    [TestMethod]
    public void TestPrctlThreadNameAndDumpable()
    {
        TestPlatform.RequireMusl();

        var dumpable = prctl(PR_GET_DUMPABLE, 0);
        Assert.IsTrue(dumpable >= 0, $"prctl(PR_GET_DUMPABLE) failed with errno={errno}");

        // Test PR_SET_NAME / PR_GET_NAME on a dedicated worker thread so we don't mutate the test runner thread's name.
        string? readBackName = null;
        int setResult = -1;
        int getResult = -1;
        Exception? threadEx = null;

        var thread = new Thread(() =>
        {
            try
            {
                const string targetName = "xa-musl-test";
                byte* setBuf = stackalloc byte[16];
                var bytes = Encoding.ASCII.GetBytes(targetName);
                new Span<byte>(setBuf, 16).Clear();
                bytes.CopyTo(new Span<byte>(setBuf, 16));

                setResult = prctl(PR_SET_NAME, (nuint)setBuf);

                byte* getBuf = stackalloc byte[16];
                new Span<byte>(getBuf, 16).Clear();
                getResult = prctl(PR_GET_NAME, (nuint)getBuf);
                readBackName = ReadFixedNullTerminatedAscii(getBuf, 16);
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
        });
        thread.Start();
        thread.Join();

        Assert.IsNull(threadEx);
        Assert.AreEqual(0, setResult);
        Assert.AreEqual(0, getResult);
        Assert.AreEqual("xa-musl-test", readBackName);
    }

    [TestMethod]
    public void TestClocksGettimeofdayAndNanosleep()
    {
        TestPlatform.RequireMusl();

        timespec realRes = default;
        Assert.AreEqual(0, clock_getres(CLOCK_REALTIME, ref realRes));
        Assert.IsTrue(realRes.tv_sec.Value >= 0 && realRes.tv_nsec > 0);

        timespec monoRes = default;
        Assert.AreEqual(0, clock_getres(CLOCK_MONOTONIC, ref monoRes));
        Assert.IsTrue(monoRes.tv_sec.Value >= 0 && monoRes.tv_nsec > 0);

        timespec realNow = default;
        Assert.AreEqual(0, clock_gettime(CLOCK_REALTIME, ref realNow));
        var managedUnixSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Assert.IsTrue(Math.Abs(realNow.tv_sec.Value - managedUnixSec) <= 5,
            $"CLOCK_REALTIME={realNow.tv_sec.Value} diverged from DateTimeOffset.UtcNow={managedUnixSec}");

        timeval tv = default;
        Assert.AreEqual(0, gettimeofday(ref tv, null));
        Assert.IsTrue(Math.Abs(tv.tv_sec.Value - realNow.tv_sec.Value) <= 2);
        Assert.IsTrue(tv.tv_usec.Value >= 0 && tv.tv_usec.Value < 1_000_000);

        timespec monoStart = default;
        Assert.AreEqual(0, clock_gettime(CLOCK_MONOTONIC, ref monoStart));

        // Sleep 20ms using nanosleep (retrying on EINTR if a signal interrupts it)
        timespec req = new() { tv_sec = 0, tv_nsec = 20_000_000 };
        timespec rem = default;
        int rc;
        while ((rc = nanosleep(in req, ref rem)) == -1 && errno == EINTR)
        {
            req = rem;
        }
        Assert.AreEqual(0, rc);

        timespec monoEnd = default;
        Assert.AreEqual(0, clock_gettime(CLOCK_MONOTONIC, ref monoEnd));

        long elapsedNs = (monoEnd.tv_sec.Value - monoStart.tv_sec.Value) * 1_000_000_000L + (monoEnd.tv_nsec - monoStart.tv_nsec);
        Assert.IsTrue(elapsedNs >= 15_000_000L, $"Expected nanosleep to elapse >= 15ms, got {elapsedNs / 1_000_000.0:F2}ms");

        // Also test clock_nanosleep (relative sleep of 5ms)
        timespec cReq = new() { tv_sec = 0, tv_nsec = 5_000_000 };
        timespec cRem = default;
        while ((rc = clock_nanosleep(CLOCK_MONOTONIC, 0, in cReq, ref cRem)) == EINTR)
        {
            cReq = cRem;
        }
        Assert.AreEqual(0, rc);
    }

    [TestMethod]
    public void TestGetrandomAndGetentropy()
    {
        TestPlatform.RequireMusl();

        byte* buf1 = stackalloc byte[32];
        byte* buf2 = stackalloc byte[32];
        new Span<byte>(buf1, 32).Clear();
        new Span<byte>(buf2, 32).Clear();

        var n = getrandom(buf1, 32, 0);
        Assert.AreEqual((nint)32, n);
        Assert.AreEqual(0, getentropy(buf2, 32));

        // Probability of 32 random bytes being all zeros or equal is 2^-256.
        Assert.IsFalse(new ReadOnlySpan<byte>(buf1, 32).SequenceEqual(new byte[32]));
        Assert.IsFalse(new ReadOnlySpan<byte>(buf1, 32).SequenceEqual(new ReadOnlySpan<byte>(buf2, 32)));
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.musl;

[TestClass]
public unsafe class ProcessAndErrnoTests
{
    private static readonly Lazy<nint> MuslHandle = new(LoadMuslLibrary);

    private static nint LoadMuslLibrary()
    {
        var soname = TestPlatform.IsX64 ? "ld-musl-x86_64.so.1" : "ld-musl-aarch64.so.1";
        Assert.IsTrue(NativeLibrary.TryLoad(soname, out var handle), $"Failed to load {soname}");
        return handle;
    }

    private static int SpawnShCommand(string command, out pid_t pid)
    {
        // Call musl's posix_spawn directly (spawn.h is outside XenoAtom.Interop.musl's man(2) scope)
        // so the child is NOT tracked by System.Diagnostics.Process's internal reaper, allowing us to
        // safely test musl.waitpid / musl.wait4 / musl.waitid without fork() in a multithreaded .NET host.
        var export = NativeLibrary.GetExport(MuslHandle.Value, "posix_spawn");
        var posixSpawn = (delegate* unmanaged[Cdecl]<pid_t*, byte*, void*, void*, byte**, byte**, int>)export;

        var pathBytes = Encoding.UTF8.GetBytes("/bin/sh\0");
        var arg0Bytes = Encoding.UTF8.GetBytes("sh\0");
        var arg1Bytes = Encoding.UTF8.GetBytes("-c\0");
        var arg2Bytes = Encoding.UTF8.GetBytes(command + "\0");
        var env0Bytes = Encoding.UTF8.GetBytes("PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin\0");

        fixed (byte* pPath = pathBytes)
        fixed (byte* pArg0 = arg0Bytes)
        fixed (byte* pArg1 = arg1Bytes)
        fixed (byte* pArg2 = arg2Bytes)
        fixed (byte* pEnv0 = env0Bytes)
        {
            byte** argv = stackalloc byte*[4];
            argv[0] = pArg0;
            argv[1] = pArg1;
            argv[2] = pArg2;
            argv[3] = null;

            byte** envp = stackalloc byte*[2];
            envp[0] = pEnv0;
            envp[1] = null;

            pid_t childPid = default;
            var rc = posixSpawn(&childPid, pPath, null, null, argv, envp);
            pid = childPid;
            return rc;
        }
    }

    private static bool WIfExited(int status) => (status & 0x7F) == 0;
    private static int WExitStatus(int status) => (status >> 8) & 0xFF;

    [TestMethod]
    public void TestPosixSpawnAndWaitpidExitStatus()
    {
        TestPlatform.RequireMusl();

        Assert.AreEqual(0, SpawnShCommand("exit 42", out var childPid));
        Assert.IsTrue(childPid.Value > 0);

        int status = 0;
        pid_t waited;
        while ((waited = waitpid(childPid, ref status, 0)).Value == -1 && errno == EINTR)
        {
        }

        Assert.AreEqual(childPid, waited, $"waitpid failed: errno={errno}");
        Assert.IsTrue(WIfExited(status), $"Expected normal exit, raw status=0x{status:X}");
        Assert.AreEqual(42, WExitStatus(status));

        // Reaping the same PID again must fail with ECHILD
        Assert.AreEqual(-1, waitpid(childPid, ref status, WNOHANG).Value);
        Assert.AreEqual(ECHILD, errno);
    }

    [TestMethod]
    public void TestPosixSpawnWait4AndWaitid()
    {
        TestPlatform.RequireMusl();

        // 1. Test wait4 with rusage
        Assert.AreEqual(0, SpawnShCommand("exit 7", out var childPid1));
        int status = 0;
        rusage usage = default;
        pid_t waited;
        while ((waited = wait4(childPid1, ref status, 0, ref usage)).Value == -1 && errno == EINTR)
        {
        }
        Assert.AreEqual(childPid1, waited);
        Assert.IsTrue(WIfExited(status));
        Assert.AreEqual(7, WExitStatus(status));
        Assert.IsTrue(usage.ru_utime.tv_sec.Value >= 0);

        // 2. Test waitid with P_PID and WEXITED
        Assert.AreEqual(0, SpawnShCommand("exit 19", out var childPid2));
        siginfo_t info = default;
        int rc;
        while ((rc = waitid(P_PID, (uint)childPid2.Value, ref info, WEXITED)) == -1 && errno == EINTR)
        {
        }
        Assert.AreEqual(0, rc, $"waitid failed: errno={errno}");
        Assert.AreEqual(SIGCHLD, info.si_signo);
        Assert.AreEqual(childPid2, info.__si_fields.__si_common.__first.__piduid.si_pid);
        Assert.AreEqual(19, info.__si_fields.__si_common.__second.__sigchld.si_status);
    }

    [TestMethod]
    public void TestErrnoAndStrerrorAcrossRealErrors()
    {
        TestPlatform.RequireMusl();

        var tempDir = TestPlatform.CreateTempDirectory("musl-errno");
        try
        {
            // ENOENT: opening a non-existent file without O_CREAT
            var missingPath = Path.Combine(tempDir, "does-not-exist.txt");
            Assert.AreEqual(-1, open(missingPath, O_RDONLY));
            Assert.AreEqual(ENOENT, errno);

            // EEXIST: creating an existing file with O_CREAT | O_EXCL
            var existingFile = Path.Combine(tempDir, "exists.txt");
            File.WriteAllText(existingFile, "data");
            Assert.AreEqual(-1, open(existingFile, O_CREAT | O_EXCL | O_RDWR, S_IRUSR | S_IWUSR));
            Assert.AreEqual(EEXIST, errno);

            // EBADF: closing an invalid file descriptor
            Assert.AreEqual(-1, close(999_999));
            Assert.AreEqual(EBADF, errno);

            // EINVAL: invalid clockid in clock_gettime
            timespec ts = default;
            Assert.AreEqual(-1, clock_gettime(-12345, ref ts));
            Assert.AreEqual(EINVAL, errno);

            // ENOTDIR: traversing through a regular file as if it were a directory
            var notDirChild = Path.Combine(existingFile, "child");
            Assert.AreEqual(-1, open(notDirChild, O_RDONLY));
            Assert.AreEqual(ENOTDIR, errno);

            // EISDIR: opening a directory with O_WRONLY
            Assert.AreEqual(-1, open(tempDir, O_WRONLY));
            Assert.AreEqual(EISDIR, errno);

            // Verify strerror (managed) and strerror_ (raw byte*) for every tested errno
            int[] errorCodes = [ENOENT, EEXIST, EBADF, EINVAL, ENOTDIR, EISDIR, EAGAIN, EPIPE];
            foreach (var code in errorCodes)
            {
                var managed = strerror(code);
                var rawPtr = strerror_(code);
                Assert.IsFalse(string.IsNullOrWhiteSpace(managed), $"strerror({code}) returned empty");
                Assert.IsTrue(rawPtr != null, $"strerror_({code}) returned null");

                var fromRaw = Marshal.PtrToStringUTF8((nint)rawPtr);
                Assert.AreEqual(managed, fromRaw);
            }

            // Spot-check exact musl strerror wording for ENOENT
            Assert.Contains("No such file", strerror(ENOENT));
        }
        finally
        {
            TestPlatform.TryDeleteDirectory(tempDir);
        }
    }
}

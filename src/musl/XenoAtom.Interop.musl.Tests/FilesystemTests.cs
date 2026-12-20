// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.musl;

[TestClass]
public unsafe class FilesystemTests
{
    private static int ArchODirectory => TestPlatform.IsX64 ? musl.x86_64.O_DIRECTORY : musl.aarch64.O_DIRECTORY;

    private static void SafeClose(ref int fd)
    {
        if (fd >= 0)
        {
            _ = close(fd);
            fd = -1;
        }
    }

    [TestMethod]
    public void TestOpenReadWritePreadPwriteLseekFsyncFtruncateAndDup()
    {
        TestPlatform.RequireMusl();

        var tempDir = TestPlatform.CreateTempDirectory("musl-fs-io");
        int fd = -1;
        int dupFd = -1;
        int dup2Fd = -1;
        int dup3Fd = -1;
        try
        {
            var filePath = Path.Combine(tempDir, "io_test.bin");
            fd = open(filePath, O_CREAT | O_EXCL | O_RDWR | O_CLOEXEC, S_IRUSR | S_IWUSR);
            Assert.IsTrue(fd >= 0, $"open failed: errno={errno}");

            // Write initial payload
            var payload = Encoding.UTF8.GetBytes("Hello, Alpine musl!");
            fixed (byte* p = payload)
            {
                Assert.AreEqual((nint)payload.Length, write(fd, p, (nuint)payload.Length));
            }

            // lseek SEEK_CUR / SEEK_END / SEEK_SET
            Assert.AreEqual((long)payload.Length, lseek(fd, 0, SEEK_CUR).Value);
            Assert.AreEqual((long)payload.Length, lseek(fd, 0, SEEK_END).Value);
            Assert.AreEqual(0L, lseek(fd, 0, SEEK_SET).Value);

            // Read back
            byte[] readBuf = new byte[payload.Length];
            fixed (byte* r = readBuf)
            {
                Assert.AreEqual((nint)payload.Length, read(fd, r, (nuint)readBuf.Length));
            }
            CollectionAssert.AreEqual(payload, readBuf);

            // pwrite / pread at offset without changing file offset
            var offsetBefore = lseek(fd, 0, SEEK_CUR).Value;
            var patch = Encoding.UTF8.GetBytes("MUSL");
            fixed (byte* pp = patch)
            {
                Assert.AreEqual((nint)patch.Length, pwrite(fd, pp, (nuint)patch.Length, 14));
            }
            Assert.AreEqual(offsetBefore, lseek(fd, 0, SEEK_CUR).Value);

            byte[] patchRead = new byte[4];
            fixed (byte* pr = patchRead)
            {
                Assert.AreEqual((nint)4, pread(fd, pr, 4, 14));
            }
            Assert.AreEqual("MUSL", Encoding.UTF8.GetString(patchRead));

            // fsync & fdatasync
            Assert.AreEqual(0, fsync(fd));
            Assert.AreEqual(0, fdatasync(fd));

            // ftruncate & verify new size
            Assert.AreEqual(0, ftruncate(fd, 5));
            Assert.AreEqual(5L, lseek(fd, 0, SEEK_END).Value);

            // dup / dup2 / dup3
            dupFd = dup(fd);
            Assert.IsTrue(dupFd >= 0 && dupFd != fd);
            Assert.AreEqual(0, fcntl(dupFd, F_GETFD) & FD_CLOEXEC);

            // Allocate a fresh slot via dup so we don't clobber an unrelated fd, then overwrite it with dup2/dup3.
            dup2Fd = dup(fd);
            Assert.IsTrue(dup2Fd >= 0);
            Assert.AreEqual(dup2Fd, dup2(fd, dup2Fd));
            Assert.AreEqual(0, fcntl(dup2Fd, F_GETFD) & FD_CLOEXEC);

            dup3Fd = dup(fd);
            Assert.IsTrue(dup3Fd >= 0);
            Assert.AreEqual(dup3Fd, dup3(fd, dup3Fd, O_CLOEXEC));
            Assert.AreEqual(FD_CLOEXEC, fcntl(dup3Fd, F_GETFD) & FD_CLOEXEC);

            // Read through dup3Fd from offset 0
            Assert.AreEqual(0L, lseek(dup3Fd, 0, SEEK_SET).Value);
            byte[] fiveBytes = new byte[5];
            fixed (byte* fb = fiveBytes)
            {
                Assert.AreEqual((nint)5, read(dup3Fd, fb, 5));
            }
            Assert.AreEqual("Hello", Encoding.UTF8.GetString(fiveBytes));

            // Close all fds and test path-based truncate
            SafeClose(ref dup3Fd);
            SafeClose(ref dup2Fd);
            SafeClose(ref dupFd);
            SafeClose(ref fd);

            Assert.AreEqual(0, truncate(filePath, 2));
            stat_t st = default;
            Assert.AreEqual(0, stat(filePath, ref st));
            Assert.AreEqual(2L, st.st_size.Value);
        }
        finally
        {
            SafeClose(ref dup3Fd);
            SafeClose(ref dup2Fd);
            SafeClose(ref dupFd);
            SafeClose(ref fd);
            TestPlatform.TryDeleteDirectory(tempDir);
        }
    }

    [TestMethod]
    public void TestFcntlFlagsAndDupfdCloexec()
    {
        TestPlatform.RequireMusl();

        var tempDir = TestPlatform.CreateTempDirectory("musl-fcntl");
        int fd = -1;
        int dupCloexecFd = -1;
        try
        {
            var path = Path.Combine(tempDir, "flags.txt");
            fd = open(path, O_CREAT | O_RDWR, S_IRUSR | S_IWUSR);
            Assert.IsTrue(fd >= 0);

            // Initially FD_CLOEXEC is off
            var fdFlags = fcntl(fd, F_GETFD);
            Assert.AreEqual(0, fdFlags & FD_CLOEXEC);

            // Enable FD_CLOEXEC
            Assert.AreEqual(0, fcntl(fd, F_SETFD, FD_CLOEXEC));
            Assert.AreEqual(FD_CLOEXEC, fcntl(fd, F_GETFD) & FD_CLOEXEC);

            // Check F_GETFL / F_SETFL with O_NONBLOCK
            var fl = fcntl(fd, F_GETFL);
            Assert.IsTrue(fl >= 0);
            Assert.AreEqual(O_RDWR, fl & O_ACCMODE);
            Assert.AreEqual(0, fl & O_NONBLOCK);

            Assert.AreEqual(0, fcntl(fd, F_SETFL, fl | O_NONBLOCK));
            Assert.AreEqual(O_NONBLOCK, fcntl(fd, F_GETFL) & O_NONBLOCK);

            // F_DUPFD_CLOEXEC
            dupCloexecFd = fcntl(fd, F_DUPFD_CLOEXEC, 10);
            Assert.IsTrue(dupCloexecFd >= 10);
            Assert.AreEqual(FD_CLOEXEC, fcntl(dupCloexecFd, F_GETFD) & FD_CLOEXEC);
        }
        finally
        {
            SafeClose(ref dupCloexecFd);
            SafeClose(ref fd);
            TestPlatform.TryDeleteDirectory(tempDir);
        }
    }

    [TestMethod]
    public void TestDirectoryLinksPermissionsAccessAndGetcwd()
    {
        TestPlatform.RequireMusl();

        var tempDir = TestPlatform.CreateTempDirectory("musl-fs-ops");
        int dirFd = -1;
        int fileFd = -1;
        try
        {
            // getcwd
            byte* cwdBuf = stackalloc byte[4096];
            var cwd = getcwd(cwdBuf, 4096);
            Assert.IsFalse(string.IsNullOrEmpty(cwd));
            Assert.AreEqual(Environment.CurrentDirectory, cwd);

            // mkdir & openat with O_DIRECTORY (arch-specific!)
            var subDir = Path.Combine(tempDir, "sub");
            Assert.AreEqual(0, mkdir(subDir, S_IRWXU));

            dirFd = open(subDir, O_RDONLY | ArchODirectory | O_CLOEXEC);
            Assert.IsTrue(dirFd >= 0, $"open(O_DIRECTORY) failed: errno={errno}");

            // mkdirat
            Assert.AreEqual(0, mkdirat(dirFd, "child_dir", S_IRWXU));
            Assert.AreEqual(0, faccessat(dirFd, "child_dir", F_OK, 0));

            // openat with ReadOnlySpan<char> + mode
            fileFd = openat(dirFd, "target.txt", O_CREAT | O_RDWR | O_CLOEXEC, S_IRUSR | S_IWUSR);
            Assert.IsTrue(fileFd >= 0);
            var data = Encoding.UTF8.GetBytes("link-data");
            fixed (byte* p = data)
            {
                Assert.AreEqual((nint)data.Length, write(fileFd, p, (nuint)data.Length));
            }

            // fchmod & chmod & access
            var targetPath = Path.Combine(subDir, "target.txt");
            Assert.AreEqual(0, fchmod(fileFd, S_IRUSR | S_IWUSR | S_IRGRP));
            stat_t st = default;
            Assert.AreEqual(0, fstat(fileFd, ref st));
            Assert.AreEqual((uint)(S_IRUSR | S_IWUSR | S_IRGRP), st.st_mode.Value & 0x1FFu);

            Assert.AreEqual(0, chmod(targetPath, S_IRUSR | S_IWUSR | S_IXUSR));
            Assert.AreEqual(0, access(targetPath, R_OK | W_OK | X_OK));
            SafeClose(ref fileFd);

            // Hard link (link + linkat) & verify st_nlink increments
            var hardLinkPath = Path.Combine(subDir, "hardlink.txt");
            Assert.AreEqual(0, link(targetPath, hardLinkPath));
            Assert.AreEqual(0, stat(targetPath, ref st));
            Assert.AreEqual((nuint)2, st.st_nlink.Value);

            stat_t hardSt = default;
            Assert.AreEqual(0, stat(hardLinkPath, ref hardSt));
            Assert.AreEqual(st.st_ino, hardSt.st_ino);

            // Symlink & readlink & readlinkat & lstat vs stat
            var symLinkPath = Path.Combine(subDir, "symlink.txt");
            Assert.AreEqual(0, symlink("target.txt", symLinkPath));

            byte* rlBuf = stackalloc byte[256];
            var rlLen = readlink(symLinkPath, rlBuf, 256);
            Assert.AreEqual((nint)"target.txt".Length, rlLen);
            Assert.AreEqual("target.txt", Encoding.UTF8.GetString(rlBuf, (int)rlLen));

            var rlAtLen = readlinkat(dirFd, "symlink.txt", rlBuf, 256);
            Assert.AreEqual(rlLen, rlAtLen);

            stat_t lstatInfo = default;
            Assert.AreEqual(0, lstat(symLinkPath, ref lstatInfo));
            Assert.AreEqual((uint)S_IFLNK, lstatInfo.st_mode.Value & (uint)S_IFMT);

            stat_t followInfo = default;
            Assert.AreEqual(0, stat(symLinkPath, ref followInfo));
            Assert.AreEqual((uint)S_IFREG, followInfo.st_mode.Value & (uint)S_IFMT);
            Assert.AreEqual(st.st_ino, followInfo.st_ino);

            // Rename via arch-specific SYS_renameat2 syscall
            var sysRenameAt2 = TestPlatform.IsX64 ? (nint)musl.x86_64.SYS_renameat2 : (nint)musl.aarch64.SYS_renameat2;
            var oldName = Encoding.UTF8.GetBytes("hardlink.txt\0");
            var newName = Encoding.UTF8.GetBytes("renamed.txt\0");
            fixed (byte* pOld = oldName)
            fixed (byte* pNew = newName)
            {
                Assert.AreEqual((nint)0, syscall(sysRenameAt2, dirFd, (nint)pOld, dirFd, (nint)pNew, 0));
            }
            Assert.AreEqual(0, faccessat(dirFd, "renamed.txt", F_OK, 0));
            Assert.AreEqual(-1, faccessat(dirFd, "hardlink.txt", F_OK, 0));
            Assert.AreEqual(ENOENT, errno);

            // Enumerate directory entries via SYS_getdents64 syscall
            var sysGetdents64 = TestPlatform.IsX64 ? (nint)musl.x86_64.SYS_getdents64 : (nint)musl.aarch64.SYS_getdents64;
            Assert.AreEqual(0L, lseek(dirFd, 0, SEEK_SET).Value);
            byte[] dentsBuf = new byte[4096];
            var foundNames = new HashSet<string>(StringComparer.Ordinal);
            fixed (byte* pDents = dentsBuf)
            {
                while (true)
                {
                    var nread = syscall(sysGetdents64, dirFd, (nint)pDents, dentsBuf.Length);
                    Assert.IsTrue(nread >= 0, $"getdents64 failed: errno={errno}");
                    if (nread == 0) break;

                    int pos = 0;
                    while (pos < nread)
                    {
                        // struct linux_dirent64: u64 d_ino (0), s64 d_off (8), u16 d_reclen (16), u8 d_type (18), char d_name[] (19)
                        ushort reclen = *(ushort*)(pDents + pos + 16);
                        var namePtr = pDents + pos + 19;
                        var maxNameLen = reclen - 19;
                        var nameSpan = new ReadOnlySpan<byte>(namePtr, maxNameLen);
                        var nul = nameSpan.IndexOf((byte)0);
                        if (nul >= 0) nameSpan = nameSpan[..nul];
                        foundNames.Add(Encoding.UTF8.GetString(nameSpan));
                        pos += reclen;
                    }
                }
            }
            Assert.IsTrue(foundNames.Contains("target.txt"));
            Assert.IsTrue(foundNames.Contains("renamed.txt"));
            Assert.IsTrue(foundNames.Contains("symlink.txt"));
            Assert.IsTrue(foundNames.Contains("child_dir"));

            // unlink, unlinkat, rmdir
            Assert.AreEqual(0, unlink(symLinkPath));
            Assert.AreEqual(0, unlinkat(dirFd, "renamed.txt", 0));
            Assert.AreEqual(0, unlinkat(dirFd, "child_dir", AT_REMOVEDIR));
            Assert.AreEqual(0, unlink(targetPath));
            SafeClose(ref dirFd);
            Assert.AreEqual(0, rmdir(subDir));
        }
        finally
        {
            SafeClose(ref fileFd);
            SafeClose(ref dirFd);
            TestPlatform.TryDeleteDirectory(tempDir);
        }
    }

    [TestMethod]
    [DoNotParallelize]
    public void TestUmask()
    {
        TestPlatform.RequireMusl();

        var tempDir = TestPlatform.CreateTempDirectory("musl-umask");
        // Set umask to 0077 (strip group & other bits) in a single atomic call, capturing the previous mask.
        mode_t originalMask = umask(S_IRWXG | S_IRWXO);
        int fd = -1;
        try
        {
            var filePath = Path.Combine(tempDir, "masked.txt");
            fd = open(filePath, O_CREAT | O_RDWR, S_IRWXU | S_IRWXG | S_IRWXO);
            Assert.IsTrue(fd >= 0);

            stat_t st = default;
            Assert.AreEqual(0, fstat(fd, ref st));
            Assert.AreEqual((uint)S_IRWXU, st.st_mode.Value & 0x1FFu);
        }
        finally
        {
            SafeClose(ref fd);
            _ = umask(originalMask);
            TestPlatform.TryDeleteDirectory(tempDir);
        }
    }

    [TestMethod]
    public void TestStatArchSpecificSharedStatxStatfsStatvfsAndMakedev()
    {
        TestPlatform.RequireMusl();

        var tempDir = TestPlatform.CreateTempDirectory("musl-stat");
        int fd = -1;
        int dirFd = -1;
        try
        {
            var filePath = Path.Combine(tempDir, "info.dat");
            var content = Encoding.UTF8.GetBytes("0123456789ABCDEF");
            File.WriteAllBytes(filePath, content);

            // Cross-platform musl.stat / fstat / lstat / fstatat
            stat_t sharedStat = default;
            Assert.AreEqual(0, stat(filePath, ref sharedStat));
            Assert.AreEqual((long)content.Length, sharedStat.st_size.Value);
            Assert.AreEqual((uint)S_IFREG, sharedStat.st_mode.Value & (uint)S_IFMT);
            Assert.IsTrue(sharedStat.st_ino.Value > 0);
            Assert.AreEqual((nuint)1, sharedStat.st_nlink.Value);
            Assert.IsTrue(sharedStat.st_mtim.tv_sec.Value > 0);

            fd = open(filePath, O_RDONLY | O_CLOEXEC);
            Assert.IsTrue(fd >= 0);
            stat_t sharedFstat = default;
            Assert.AreEqual(0, fstat(fd, ref sharedFstat));
            Assert.AreEqual(sharedStat.st_ino, sharedFstat.st_ino);
            Assert.AreEqual(sharedStat.st_size, sharedFstat.st_size);
            Assert.AreEqual(sharedStat.st_dev, sharedFstat.st_dev);

            dirFd = open(tempDir, O_RDONLY | ArchODirectory | O_CLOEXEC);
            Assert.IsTrue(dirFd >= 0);
            stat_t sharedFstatat = default;
            Assert.AreEqual(0, fstatat(dirFd, "info.dat", ref sharedFstatat, 0));
            Assert.AreEqual(sharedStat.st_ino, sharedFstatat.st_ino);

            // Direct arch-specific stat / fstat / lstat / fstatat
            if (TestPlatform.IsX64)
            {
                musl.x86_64.stat_t archStat = default;
                Assert.AreEqual(0, musl.x86_64.stat(filePath, ref archStat));
                Assert.AreEqual(sharedStat.st_size, archStat.st_size);
                Assert.AreEqual(sharedStat.st_ino, archStat.st_ino);
                Assert.AreEqual(sharedStat.st_mode, archStat.st_mode);
                Assert.AreEqual(sharedStat.st_nlink, archStat.st_nlink);
                Assert.AreEqual(sharedStat.st_mtim.tv_sec, archStat.st_mtim.tv_sec);

                musl.x86_64.stat_t archFstat = default;
                Assert.AreEqual(0, musl.x86_64.fstat(fd, ref archFstat));
                Assert.AreEqual(archStat.st_ino, archFstat.st_ino);

                musl.x86_64.stat_t archLstat = default;
                Assert.AreEqual(0, musl.x86_64.lstat(filePath, ref archLstat));
                Assert.AreEqual(archStat.st_ino, archLstat.st_ino);

                musl.x86_64.stat_t archFstatat = default;
                Assert.AreEqual(0, musl.x86_64.fstatat(dirFd, "info.dat", ref archFstatat, 0));
                Assert.AreEqual(archStat.st_ino, archFstatat.st_ino);
            }
            else if (TestPlatform.IsArm64)
            {
                musl.aarch64.stat_t archStat = default;
                Assert.AreEqual(0, musl.aarch64.stat(filePath, ref archStat));
                Assert.AreEqual(sharedStat.st_size, archStat.st_size);
                Assert.AreEqual(sharedStat.st_ino, archStat.st_ino);
                Assert.AreEqual(sharedStat.st_mode, archStat.st_mode);
                Assert.AreEqual(sharedStat.st_nlink.Value, (nuint)archStat.st_nlink.Value);
                Assert.AreEqual(sharedStat.st_mtim.tv_sec, archStat.st_mtim.tv_sec);

                musl.aarch64.stat_t archFstat = default;
                Assert.AreEqual(0, musl.aarch64.fstat(fd, ref archFstat));
                Assert.AreEqual(archStat.st_ino, archFstat.st_ino);

                musl.aarch64.stat_t archLstat = default;
                Assert.AreEqual(0, musl.aarch64.lstat(filePath, ref archLstat));
                Assert.AreEqual(archStat.st_ino, archLstat.st_ino);

                musl.aarch64.stat_t archFstatat = default;
                Assert.AreEqual(0, musl.aarch64.fstatat(dirFd, "info.dat", ref archFstatat, 0));
                Assert.AreEqual(archStat.st_ino, archFstatat.st_ino);
            }

            // statx + makedev cross-check (/dev/null is char device major=1, minor=3)
            stat_t nullStat = default;
            Assert.AreEqual(0, stat("/dev/null", ref nullStat));
            Assert.AreEqual((uint)S_IFCHR, nullStat.st_mode.Value & (uint)S_IFMT);
            Assert.AreEqual(makedev(1UL, 3UL), nullStat.st_rdev);
            Assert.AreEqual(makedev(1L, 3L), nullStat.st_rdev);

            statx_t sx = default;
            const uint STATX_BASIC_STATS = 0x000007ffu;
            Assert.AreEqual(0, statx(AT_FDCWD, filePath, 0, STATX_BASIC_STATS, ref sx));
            Assert.AreEqual((ulong)content.Length, sx.stx_size);
            Assert.AreEqual(sharedStat.st_ino.Value, sx.stx_ino);
            Assert.AreEqual(sharedStat.st_dev, makedev((ulong)sx.stx_dev_major, (ulong)sx.stx_dev_minor));

            // statfs & fstatfs
            statfs_t sfs = default;
            Assert.AreEqual(0, statfs(tempDir, ref sfs));
            Assert.IsTrue(sfs.f_bsize > 0);
            Assert.IsTrue(sfs.f_namelen > 0);

            statfs_t fsfs = default;
            Assert.AreEqual(0, fstatfs(fd, ref fsfs));
            Assert.AreEqual(sfs.f_type, fsfs.f_type);
            Assert.AreEqual(sfs.f_bsize, fsfs.f_bsize);

            // statvfs & fstatvfs
            statvfs_t svfs = default;
            Assert.AreEqual(0, statvfs(tempDir, ref svfs));
            Assert.IsTrue(svfs.f_bsize > 0);
            Assert.IsTrue(svfs.f_namemax > 0);

            statvfs_t fsvfs = default;
            Assert.AreEqual(0, fstatvfs(fd, ref fsvfs));
            Assert.AreEqual(svfs.f_bsize, fsvfs.f_bsize);
        }
        finally
        {
            SafeClose(ref dirFd);
            SafeClose(ref fd);
            TestPlatform.TryDeleteDirectory(tempDir);
        }
    }

    [TestMethod]
    public void TestUtimensatAndFutimens()
    {
        TestPlatform.RequireMusl();

        var tempDir = TestPlatform.CreateTempDirectory("musl-utimens");
        int fd = -1;
        try
        {
            var filePath = Path.Combine(tempDir, "times.txt");
            File.WriteAllText(filePath, "timestamps");

            // Set specific atime & mtime via utimensat (validates fixed `in FixedArray2<timespec>` ABI!)
            FixedArray2<timespec> times = default;
            times[0] = new timespec { tv_sec = 1_700_000_100, tv_nsec = 123_000_000 };
            times[1] = new timespec { tv_sec = 1_700_000_200, tv_nsec = 456_000_000 };

            Assert.AreEqual(0, utimensat(AT_FDCWD, filePath, in times, 0));

            stat_t st = default;
            Assert.AreEqual(0, stat(filePath, ref st));
            Assert.AreEqual(1_700_000_100L, st.st_atim.tv_sec.Value);
            Assert.AreEqual(1_700_000_200L, st.st_mtim.tv_sec.Value);

            // Update only mtime via futimens using UTIME_OMIT for atime
            fd = open(filePath, O_RDWR | O_CLOEXEC);
            Assert.IsTrue(fd >= 0);

            FixedArray2<timespec> ftimes = default;
            ftimes[0] = new timespec { tv_sec = 0, tv_nsec = UTIME_OMIT };
            ftimes[1] = new timespec { tv_sec = 1_700_000_500, tv_nsec = 0 };

            Assert.AreEqual(0, futimens(fd, in ftimes));
            Assert.AreEqual(0, fstat(fd, ref st));
            Assert.AreEqual(1_700_000_100L, st.st_atim.tv_sec.Value);
            Assert.AreEqual(1_700_000_500L, st.st_mtim.tv_sec.Value);
        }
        finally
        {
            SafeClose(ref fd);
            TestPlatform.TryDeleteDirectory(tempDir);
        }
    }

    [TestMethod]
    public void TestPipePipe2AndScatterGatherReadvWritev()
    {
        TestPlatform.RequireMusl();

        FixedArray2<int> fds1 = default;
        fds1[0] = -1;
        fds1[1] = -1;
        FixedArray2<int> fds2 = default;
        fds2[0] = -1;
        fds2[1] = -1;

        try
        {
            // pipe (validates fixed `ref FixedArray2<int>` ABI!)
            Assert.AreEqual(0, pipe(ref fds1));
            Assert.IsTrue(fds1[0] >= 0 && fds1[1] >= 0 && fds1[0] != fds1[1]);

            var part1 = Encoding.UTF8.GetBytes("XenoAtom.");
            var part2 = Encoding.UTF8.GetBytes("musl");
            fixed (byte* p1 = part1)
            fixed (byte* p2 = part2)
            {
                iovec* writeIovs = stackalloc iovec[2];
                writeIovs[0] = new iovec { iov_base = p1, iov_len = (nuint)part1.Length };
                writeIovs[1] = new iovec { iov_base = p2, iov_len = (nuint)part2.Length };

                Assert.AreEqual((nint)(part1.Length + part2.Length), writev(fds1[1], in writeIovs[0], 2));
            }

            byte[] out1 = new byte[4];
            byte[] out2 = new byte[part1.Length + part2.Length - 4];
            fixed (byte* o1 = out1)
            fixed (byte* o2 = out2)
            {
                iovec* readIovs = stackalloc iovec[2];
                readIovs[0] = new iovec { iov_base = o1, iov_len = (nuint)out1.Length };
                readIovs[1] = new iovec { iov_base = o2, iov_len = (nuint)out2.Length };

                Assert.AreEqual((nint)(part1.Length + part2.Length), readv(fds1[0], in readIovs[0], 2));
            }
            Assert.AreEqual("Xeno", Encoding.UTF8.GetString(out1));
            Assert.AreEqual("Atom.musl", Encoding.UTF8.GetString(out2));

            // pipe2 with O_CLOEXEC | O_NONBLOCK
            Assert.AreEqual(0, pipe2(ref fds2, O_CLOEXEC | O_NONBLOCK));
            Assert.AreEqual(FD_CLOEXEC, fcntl(fds2[0], F_GETFD) & FD_CLOEXEC);
            Assert.AreEqual(O_NONBLOCK, fcntl(fds2[0], F_GETFL) & O_NONBLOCK);

            // Empty non-blocking read must return -1 with EAGAIN
            byte b = 0;
            Assert.AreEqual((nint)(-1), read(fds2[0], &b, 1));
            Assert.AreEqual(EAGAIN, errno);
        }
        finally
        {
            if (fds1[0] >= 0) _ = close(fds1[0]);
            if (fds1[1] >= 0) _ = close(fds1[1]);
            if (fds2[0] >= 0) _ = close(fds2[0]);
            if (fds2[1] >= 0) _ = close(fds2[1]);
        }
    }

    [TestMethod]
    public void TestInotifyFileCreationWatch()
    {
        TestPlatform.RequireMusl();

        var tempDir = TestPlatform.CreateTempDirectory("musl-inotify");
        int ifd = -1;
        int wd = -1;
        try
        {
            ifd = inotify_init1(IN_CLOEXEC | IN_NONBLOCK);
            Assert.IsTrue(ifd >= 0, $"inotify_init1 failed: errno={errno}");

            wd = inotify_add_watch(ifd, tempDir, (uint)(IN_CREATE | IN_DELETE));
            Assert.IsTrue(wd >= 0, $"inotify_add_watch failed: errno={errno}");

            var watchedFile = Path.Combine(tempDir, "watched.txt");
            File.WriteAllText(watchedFile, "hi");

            byte[] buf = new byte[4096];
            nint nread;
            fixed (byte* p = buf)
            {
                nread = read(ifd, p, (nuint)buf.Length);
                Assert.IsTrue(nread >= sizeof(inotify_event), $"Expected inotify event, got {nread} (errno={errno})");

                var ev = (inotify_event*)p;
                Assert.AreEqual(16, sizeof(inotify_event));
                Assert.AreEqual(wd, ev->wd);
                Assert.AreNotEqual(0u, ev->mask & (uint)IN_CREATE);
                Assert.IsTrue(ev->len > 0);

                var nameSpan = MemoryMarshal.CreateReadOnlySpan(ref ev->name, (int)ev->len);
                var nul = nameSpan.IndexOf((byte)0);
                if (nul >= 0) nameSpan = nameSpan[..nul];
                Assert.AreEqual("watched.txt", Encoding.UTF8.GetString(nameSpan));
            }

            Assert.AreEqual(0, inotify_rm_watch(ifd, wd));
            wd = -1;
        }
        finally
        {
            if (ifd >= 0 && wd >= 0) _ = inotify_rm_watch(ifd, wd);
            SafeClose(ref ifd);
            TestPlatform.TryDeleteDirectory(tempDir);
        }
    }
}

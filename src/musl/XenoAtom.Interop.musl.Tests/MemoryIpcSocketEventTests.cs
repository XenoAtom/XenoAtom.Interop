// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.musl;

[TestClass]
public unsafe class MemoryIpcSocketEventTests
{
    private static void SafeClose(ref int fd)
    {
        if (fd >= 0)
        {
            _ = close(fd);
            fd = -1;
        }
    }

    [TestMethod]
    public void TestMmapMprotectMadviseAndMunmap()
    {
        TestPlatform.RequireMusl();

        var pageSize = (nuint)getpagesize();
        var mapLen = pageSize * 2;
        void* map = mmap(null, mapLen, PROT_READ | PROT_WRITE, MAP_PRIVATE | MAP_ANONYMOUS, -1, 0);
        Assert.AreNotEqual((nint)MAP_FAILED, (nint)map, $"mmap failed: errno={errno}");

        try
        {
            // Anonymous mappings start zero-initialized.
            var bytes = new Span<byte>(map, (int)mapLen);
            Assert.AreEqual((byte)0, bytes[0]);
            Assert.AreEqual((byte)0, bytes[(int)pageSize]);

            // Write recognizable pattern
            bytes[0] = 0xAA;
            bytes[(int)pageSize] = 0x55;

            // Change protection to read-only, verify readable, then restore read-write
            Assert.AreEqual(0, mprotect(map, mapLen, PROT_READ));
            Assert.AreEqual((byte)0xAA, bytes[0]);
            Assert.AreEqual((byte)0x55, bytes[(int)pageSize]);
            Assert.AreEqual(0, mprotect(map, mapLen, PROT_READ | PROT_WRITE));

            // MADV_DONTNEED on anonymous private memory discards pages so next read returns zero
            Assert.AreEqual(0, madvise(map, mapLen, MADV_DONTNEED));
            Assert.AreEqual((byte)0, bytes[0]);
            Assert.AreEqual((byte)0, bytes[(int)pageSize]);
        }
        finally
        {
            Assert.AreEqual(0, munmap(map, mapLen));
        }
    }

    [TestMethod]
    public void TestMemfdCreateAndSharedMmap()
    {
        TestPlatform.RequireMusl();

        var pageSize = (nuint)getpagesize();
        int mfd = memfd_create("xenoatom-musl-test", (uint)MFD_CLOEXEC);
        Assert.IsTrue(mfd >= 0, $"memfd_create failed: errno={errno}");

        void* map = (void*)MAP_FAILED;
        try
        {
            Assert.AreEqual(FD_CLOEXEC, fcntl(mfd, F_GETFD) & FD_CLOEXEC);
            Assert.AreEqual(0, ftruncate(mfd, (long)pageSize));

            map = mmap(null, pageSize, PROT_READ | PROT_WRITE, MAP_SHARED, mfd, 0);
            Assert.AreNotEqual((nint)MAP_FAILED, (nint)map, $"mmap(memfd) failed: errno={errno}");

            var msg = Encoding.UTF8.GetBytes("memfd-shared-payload");
            msg.CopyTo(new Span<byte>(map, (int)pageSize));

            // Read back through pread on the memfd descriptor
            byte[] readBuf = new byte[msg.Length];
            fixed (byte* p = readBuf)
            {
                Assert.AreEqual((nint)msg.Length, pread(mfd, p, (nuint)readBuf.Length, 0));
            }
            CollectionAssert.AreEqual(msg, readBuf);
        }
        finally
        {
            if ((nint)map != MAP_FAILED)
            {
                Assert.AreEqual(0, munmap(map, pageSize));
            }
            SafeClose(ref mfd);
        }
    }

    [TestMethod]
    public void TestUnixSocketpairSendRecvSendmsgRecvmsgAndFdPassing()
    {
        TestPlatform.RequireMusl();

        FixedArray2<int> sv = default;
        sv[0] = -1;
        sv[1] = -1;
        int passedPipeRead = -1;
        int passedPipeWrite = -1;
        int receivedFd = -1;

        try
        {
            // SOCK_STREAM socketpair (validates fixed `ref FixedArray2<int>` ABI!)
            Assert.AreEqual(0, socketpair(AF_UNIX, SOCK_STREAM | SOCK_CLOEXEC, 0, ref sv));
            Assert.IsTrue(sv[0] >= 0 && sv[1] >= 0);

            var hello = Encoding.UTF8.GetBytes("ping-stream");
            fixed (byte* p = hello)
            {
                Assert.AreEqual((nint)hello.Length, send(sv[0], p, (nuint)hello.Length, 0));
            }

            byte[] recvBuf = new byte[64];
            fixed (byte* r = recvBuf)
            {
                var n = recv(sv[1], r, (nuint)recvBuf.Length, 0);
                Assert.AreEqual((nint)hello.Length, n);
                Assert.AreEqual("ping-stream", Encoding.UTF8.GetString(recvBuf, 0, (int)n));
            }

            // Send scatter-gather data + pass a file descriptor via SCM_RIGHTS using sendmsg/recvmsg
            FixedArray2<int> pipeFds = default;
            Assert.AreEqual(0, pipe2(ref pipeFds, O_CLOEXEC));
            passedPipeRead = pipeFds[0];
            passedPipeWrite = pipeFds[1];

            var pipePayload = Encoding.UTF8.GetBytes("through-scm-rights");
            fixed (byte* pp = pipePayload)
            {
                Assert.AreEqual((nint)pipePayload.Length, write(passedPipeWrite, pp, (nuint)pipePayload.Length));
            }

            // Build CMSG_SPACE(sizeof(int)): align sizeof(cmsghdr) + sizeof(int) to sizeof(nuint)
            int cmsgHdrSize = sizeof(cmsghdr);
            int align = sizeof(nuint);
            int cmsgDataLen = cmsgHdrSize + sizeof(int);
            int cmsgSpace = (cmsgDataLen + align - 1) & ~(align - 1);

            byte* sendCtrl = stackalloc byte[cmsgSpace];
            new Span<byte>(sendCtrl, cmsgSpace).Clear();
            var sendCmsg = (cmsghdr*)sendCtrl;
            sendCmsg->cmsg_len = (uint)cmsgDataLen;
            sendCmsg->cmsg_level = SOL_SOCKET;
            sendCmsg->cmsg_type = SCM_RIGHTS;
            *(int*)(sendCtrl + cmsgHdrSize) = passedPipeRead;

            var s1 = Encoding.UTF8.GetBytes("partA-");
            var s2 = Encoding.UTF8.GetBytes("partB");
            fixed (byte* ps1 = s1)
            fixed (byte* ps2 = s2)
            {
                iovec* sendIovs = stackalloc iovec[2];
                sendIovs[0] = new iovec { iov_base = ps1, iov_len = (nuint)s1.Length };
                sendIovs[1] = new iovec { iov_base = ps2, iov_len = (nuint)s2.Length };

                msghdr sendHdr = new()
                {
                    msg_iov = sendIovs,
                    msg_iovlen = 2,
                    msg_control = sendCtrl,
                    msg_controllen = (uint)cmsgSpace,
                };

                Assert.AreEqual((nint)(s1.Length + s2.Length), sendmsg(sv[0], in sendHdr, 0));
            }

            byte* recvCtrl = stackalloc byte[cmsgSpace];
            new Span<byte>(recvCtrl, cmsgSpace).Clear();
            byte[] msgData = new byte[64];
            fixed (byte* pMsg = msgData)
            {
                iovec recvIov = new() { iov_base = pMsg, iov_len = (nuint)msgData.Length };
                msghdr recvHdr = new()
                {
                    msg_iov = &recvIov,
                    msg_iovlen = 1,
                    msg_control = recvCtrl,
                    msg_controllen = (uint)cmsgSpace,
                };

                var n = recvmsg(sv[1], ref recvHdr, 0);
                Assert.IsTrue(n >= 0, $"recvmsg failed: errno={errno}");

                // Capture receivedFd immediately so `finally` owns and closes it even if a later assertion fails.
                if (recvHdr.msg_controllen.Value >= (uint)cmsgDataLen)
                {
                    var recvCmsg = (cmsghdr*)recvCtrl;
                    if (recvCmsg->cmsg_level == SOL_SOCKET && recvCmsg->cmsg_type == SCM_RIGHTS)
                    {
                        receivedFd = *(int*)(recvCtrl + cmsgHdrSize);
                    }
                }

                Assert.AreEqual((nint)(s1.Length + s2.Length), n);
                Assert.AreEqual("partA-partB", Encoding.UTF8.GetString(msgData, 0, (int)n));
                Assert.IsTrue(recvHdr.msg_controllen.Value >= (uint)cmsgDataLen);
                Assert.IsTrue(receivedFd >= 0 && receivedFd != passedPipeRead);
            }

            // Read the original pipe payload from the received fd!
            byte[] pipeOut = new byte[pipePayload.Length];
            fixed (byte* po = pipeOut)
            {
                Assert.AreEqual((nint)pipePayload.Length, read(receivedFd, po, (nuint)pipeOut.Length));
            }
            Assert.AreEqual("through-scm-rights", Encoding.UTF8.GetString(pipeOut));

            // shutdown write end & verify EOF on peer
            Assert.AreEqual(0, shutdown(sv[0], SHUT_WR));
            byte eofByte = 0;
            Assert.AreEqual((nint)0, recv(sv[1], &eofByte, 1, 0));
        }
        finally
        {
            SafeClose(ref receivedFd);
            SafeClose(ref passedPipeRead);
            SafeClose(ref passedPipeWrite);
            if (sv[0] >= 0) _ = close(sv[0]);
            if (sv[1] >= 0) _ = close(sv[1]);
        }
    }

    [TestMethod]
    public void TestUnixDomainSocketBindListenAcceptConnectAndSockopts()
    {
        TestPlatform.RequireMusl();

        var tempDir = TestPlatform.CreateTempDirectory("musl-unix-sock");
        int serverFd = -1;
        int clientFd = -1;
        int acceptedFd = -1;
        try
        {
            var sockPath = Path.Combine(tempDir, "echo.sock");
            var sockPathBytes = Encoding.UTF8.GetBytes(sockPath);
            Assert.IsTrue(sockPathBytes.Length < 107, $"Socket path too long: {sockPath}");

            serverFd = socket(AF_UNIX, SOCK_STREAM | SOCK_CLOEXEC, 0);
            Assert.IsTrue(serverFd >= 0);

            // setsockopt & getsockopt (SO_RCVBUF, SO_TYPE)
            int rcvBufReq = 65536;
            Assert.AreEqual(0, setsockopt(serverFd, SOL_SOCKET, SO_RCVBUF, &rcvBufReq, (uint)sizeof(int)));

            int sockType = 0;
            socklen_t sockTypeLen = (uint)sizeof(int);
            Assert.AreEqual(0, getsockopt(serverFd, SOL_SOCKET, SO_TYPE, &sockType, ref sockTypeLen));
            Assert.AreEqual(SOCK_STREAM, sockType);

            sockaddr_un addr = default;
            addr.sun_family = (ushort)AF_UNIX;
            sockPathBytes.CopyTo(new Span<byte>(addr.sun_path, 108));
            var addrLen = (socklen_t)(uint)(sizeof(sa_family_t) + sockPathBytes.Length + 1);

            Assert.AreEqual(0, bind(serverFd, in Unsafe.As<sockaddr_un, sockaddr>(ref addr), addrLen));
            Assert.AreEqual(0, listen(serverFd, 4));

            // getsockname
            sockaddr_un boundAddr = default;
            socklen_t boundLen = (uint)sizeof(sockaddr_un);
            Assert.AreEqual(0, getsockname(serverFd, ref Unsafe.As<sockaddr_un, sockaddr>(ref boundAddr), ref boundLen));
            Assert.AreEqual((ushort)AF_UNIX, boundAddr.sun_family.Value);
            var boundPath = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(boundAddr.sun_path, 108).Slice(0, sockPathBytes.Length));
            Assert.AreEqual(sockPath, boundPath);

            // Connect from client & accept4 on server
            clientFd = socket(AF_UNIX, SOCK_STREAM | SOCK_CLOEXEC, 0);
            Assert.IsTrue(clientFd >= 0);
            Assert.AreEqual(0, connect(clientFd, in Unsafe.As<sockaddr_un, sockaddr>(ref addr), addrLen));

            sockaddr_un peerAddr = default;
            socklen_t peerLen = (uint)sizeof(sockaddr_un);
            acceptedFd = accept4(serverFd, ref Unsafe.As<sockaddr_un, sockaddr>(ref peerAddr), ref peerLen, SOCK_CLOEXEC);
            Assert.IsTrue(acceptedFd >= 0);
            Assert.AreEqual(FD_CLOEXEC, fcntl(acceptedFd, F_GETFD) & FD_CLOEXEC);

            // SO_PEERCRED -> struct ucred
            ucred cred = default;
            socklen_t credLen = (uint)sizeof(ucred);
            Assert.AreEqual(0, getsockopt(acceptedFd, SOL_SOCKET, SO_PEERCRED, &cred, ref credLen));
            Assert.AreEqual(getpid(), cred.pid);
            Assert.AreEqual(geteuid(), cred.uid);
            Assert.AreEqual(getegid(), cred.gid);

            // Round-trip message
            var request = Encoding.UTF8.GetBytes("hello-server");
            fixed (byte* reqPtr = request)
            {
                Assert.AreEqual((nint)request.Length, send(clientFd, reqPtr, (nuint)request.Length, 0));
            }
            byte[] srvBuf = new byte[64];
            fixed (byte* srvPtr = srvBuf)
            {
                var n = recv(acceptedFd, srvPtr, (nuint)srvBuf.Length, 0);
                Assert.AreEqual((nint)request.Length, n);
                Assert.AreEqual("hello-server", Encoding.UTF8.GetString(srvBuf, 0, (int)n));
            }
        }
        finally
        {
            SafeClose(ref acceptedFd);
            SafeClose(ref clientFd);
            SafeClose(ref serverFd);
            TestPlatform.TryDeleteDirectory(tempDir);
        }
    }

    [TestMethod]
    public void TestUnixDgramSocketpair()
    {
        TestPlatform.RequireMusl();

        FixedArray2<int> sv = default;
        sv[0] = -1;
        sv[1] = -1;
        try
        {
            Assert.AreEqual(0, socketpair(AF_UNIX, SOCK_DGRAM | SOCK_CLOEXEC, 0, ref sv));

            var dgram1 = Encoding.UTF8.GetBytes("packet-one");
            var dgram2 = Encoding.UTF8.GetBytes("packet-two-longer");
            fixed (byte* p1 = dgram1)
            fixed (byte* p2 = dgram2)
            {
                Assert.AreEqual((nint)dgram1.Length, send(sv[0], p1, (nuint)dgram1.Length, 0));
                Assert.AreEqual((nint)dgram2.Length, send(sv[0], p2, (nuint)dgram2.Length, 0));
            }

            // Datagram boundaries must be preserved
            byte[] buf = new byte[64];
            fixed (byte* r = buf)
            {
                var n1 = recv(sv[1], r, (nuint)buf.Length, 0);
                Assert.AreEqual((nint)dgram1.Length, n1);
                Assert.AreEqual("packet-one", Encoding.UTF8.GetString(buf, 0, (int)n1));

                var n2 = recv(sv[1], r, (nuint)buf.Length, 0);
                Assert.AreEqual((nint)dgram2.Length, n2);
                Assert.AreEqual("packet-two-longer", Encoding.UTF8.GetString(buf, 0, (int)n2));
            }
        }
        finally
        {
            if (sv[0] >= 0) _ = close(sv[0]);
            if (sv[1] >= 0) _ = close(sv[1]);
        }
    }

    [TestMethod]
    public void TestPollAndPpoll()
    {
        TestPlatform.RequireMusl();

        FixedArray2<int> fds = default;
        fds[0] = -1;
        fds[1] = -1;
        try
        {
            Assert.AreEqual(0, pipe2(ref fds, O_CLOEXEC | O_NONBLOCK));

            pollfd pfd = new() { fd = fds[0], events = (short)POLLIN };
            Assert.AreEqual(0, poll(ref pfd, 1, 0));
            Assert.AreEqual(0, pfd.revents);

            byte marker = 0x42;
            Assert.AreEqual((nint)1, write(fds[1], &marker, 1));

            pfd.revents = 0;
            Assert.AreEqual(1, poll(ref pfd, 1, 100));
            Assert.AreNotEqual(0, pfd.revents & POLLIN);

            // Test ppoll with explicit timeout and null sigmask
            pfd.revents = 0;
            timespec tmo = new() { tv_sec = 0, tv_nsec = 50_000_000 };
            Assert.AreEqual(1, ppoll(ref pfd, 1, in tmo, ref Unsafe.NullRef<sigset_t>()));
            Assert.AreNotEqual(0, pfd.revents & POLLIN);
        }
        finally
        {
            if (fds[0] >= 0) _ = close(fds[0]);
            if (fds[1] >= 0) _ = close(fds[1]);
        }
    }

    [TestMethod]
    public void TestEpollMultiFdCrossPlatformAndArchSpecific()
    {
        TestPlatform.RequireMusl();

        int epfd = -1;
        int efd1 = -1;
        int efd2 = -1;
        try
        {
            epfd = epoll_create1(EPOLL_CLOEXEC);
            Assert.IsTrue(epfd >= 0, $"epoll_create1 failed: errno={errno}");
            Assert.AreEqual(FD_CLOEXEC, fcntl(epfd, F_GETFD) & FD_CLOEXEC);

            efd1 = eventfd(0, EFD_CLOEXEC | EFD_NONBLOCK);
            efd2 = eventfd(0, EFD_CLOEXEC | EFD_NONBLOCK);
            Assert.IsTrue(efd1 >= 0 && efd2 >= 0);

            // Use distinctive 64-bit u64 tags so any struct packing/offset corruption on x86_64 vs aarch64 fails immediately!
            const ulong Tag1 = 0x11223344_55667788UL;
            const ulong Tag2 = 0xAABBCCDD_EEFF0011UL;

            epoll_event ev1 = new() { events = (uint)EPOLLIN, data = new epoll_data { u64 = Tag1 } };
            epoll_event ev2 = new() { events = (uint)EPOLLIN, data = new epoll_data { u64 = Tag2 } };

            Assert.AreEqual(0, epoll_ctl(epfd, EPOLL_CTL_ADD, efd1, ref ev1));
            Assert.AreEqual(0, epoll_ctl(epfd, EPOLL_CTL_ADD, efd2, ref ev2));

            // Nothing ready yet
            epoll_event[] outEvents = new epoll_event[4];
            Assert.AreEqual(0, epoll_wait(epfd, ref outEvents[0], outEvents.Length, 0));

            // Trigger BOTH eventfds so epoll_wait returns 2 events (tests array stride on x64 12-byte vs arm64 16-byte!)
            Assert.AreEqual(0, eventfd_write(efd1, 1));
            Assert.AreEqual(0, eventfd_write(efd2, 1));

            var ready = epoll_wait(epfd, ref outEvents[0], outEvents.Length, 100);
            Assert.AreEqual(2, ready);

            var observedTags = new HashSet<ulong>();
            for (int i = 0; i < ready; i++)
            {
                Assert.AreNotEqual(0u, outEvents[i].events & (uint)EPOLLIN);
                observedTags.Add(outEvents[i].data.Value.u64);
            }
            Assert.IsTrue(observedTags.Contains(Tag1), $"Missing Tag1 (got: {string.Join(", ", observedTags.Select(x => $"0x{x:X16}"))})");
            Assert.IsTrue(observedTags.Contains(Tag2), $"Missing Tag2 (got: {string.Join(", ", observedTags.Select(x => $"0x{x:X16}"))})");

            // Test epoll_pwait with null sigmask
            var pwaitReady = epoll_pwait(epfd, ref outEvents[0], outEvents.Length, 100, ref Unsafe.NullRef<sigset_t>());
            Assert.AreEqual(2, pwaitReady);

            // Test heap-allocated buffer path (maxevents > 64) on x64 and normal path on arm64
            epoll_event[] largeEvents = new epoll_event[65];
            var heapReady = epoll_wait(epfd, ref largeEvents[0], largeEvents.Length, 100);
            Assert.AreEqual(2, heapReady);

            // Test invalid maxevents (0, -1, and oversized int.MaxValue must fail with EINVAL without OOM)
            Assert.AreEqual(-1, epoll_wait(epfd, ref outEvents[0], 0, 0));
            Assert.AreEqual(EINVAL, errno);
            Assert.AreEqual(-1, epoll_wait(epfd, ref outEvents[0], -1, 0));
            Assert.AreEqual(EINVAL, errno);
            Assert.AreEqual(-1, epoll_wait(epfd, ref outEvents[0], int.MaxValue, 0));
            Assert.AreEqual(EINVAL, errno);
            Assert.AreEqual(-1, epoll_pwait(epfd, ref outEvents[0], int.MaxValue, 0, ref Unsafe.NullRef<sigset_t>()));
            Assert.AreEqual(EINVAL, errno);

            // Test EPOLL_CTL_MOD and EPOLL_CTL_DEL (including NULL event pointer on DEL)
            ev1.events = unchecked((uint)(EPOLLIN | EPOLLET));
            Assert.AreEqual(0, epoll_ctl(epfd, EPOLL_CTL_MOD, efd1, ref ev1));
            Assert.AreEqual(0, epoll_ctl(epfd, EPOLL_CTL_DEL, efd1, ref Unsafe.NullRef<epoll_event>()));

            // Also verify direct arch-specific epoll_wait returns exact tag for remaining efd2
            if (TestPlatform.IsX64)
            {
                musl.x86_64.epoll_event archEv = default;
                Assert.AreEqual(1, musl.x86_64.epoll_wait(epfd, ref archEv, 1, 100));
                Assert.AreEqual(Tag2, archEv.data.Value.u64);
            }
            else if (TestPlatform.IsArm64)
            {
                musl.aarch64.epoll_event archEv = default;
                Assert.AreEqual(1, musl.aarch64.epoll_wait(epfd, ref archEv, 1, 100));
                Assert.AreEqual(Tag2, archEv.data.Value.u64);
            }
        }
        finally
        {
            SafeClose(ref efd2);
            SafeClose(ref efd1);
            SafeClose(ref epfd);
        }
    }

    [TestMethod]
    public void TestEventfdCounterAndSemaphoreModes()
    {
        TestPlatform.RequireMusl();

        int efd = -1;
        int semEfd = -1;
        try
        {
            // Counter mode
            efd = eventfd(5, EFD_CLOEXEC | EFD_NONBLOCK);
            Assert.IsTrue(efd >= 0);

            Assert.AreEqual(0, eventfd_write(efd, 7));

            eventfd_t val = default;
            Assert.AreEqual(0, eventfd_read(efd, ref val));
            Assert.AreEqual(12UL, val.Value);

            // Subsequent non-blocking read fails with EAGAIN
            Assert.AreEqual(-1, eventfd_read(efd, ref val));
            Assert.AreEqual(EAGAIN, errno);

            // Semaphore mode: decrements by 1 each read
            semEfd = eventfd(2, EFD_CLOEXEC | EFD_NONBLOCK | EFD_SEMAPHORE);
            Assert.IsTrue(semEfd >= 0);

            Assert.AreEqual(0, eventfd_read(semEfd, ref val));
            Assert.AreEqual(1UL, val.Value);
            Assert.AreEqual(0, eventfd_read(semEfd, ref val));
            Assert.AreEqual(1UL, val.Value);
            Assert.AreEqual(-1, eventfd_read(semEfd, ref val));
            Assert.AreEqual(EAGAIN, errno);
        }
        finally
        {
            SafeClose(ref semEfd);
            SafeClose(ref efd);
        }
    }

    [TestMethod]
    public void TestTimerfdCreateSettimeGettimeAndExpiration()
    {
        TestPlatform.RequireMusl();

        int tfd = -1;
        try
        {
            tfd = timerfd_create(CLOCK_MONOTONIC, TFD_CLOEXEC | TFD_NONBLOCK);
            Assert.IsTrue(tfd >= 0, $"timerfd_create failed: errno={errno}");

            itimerspec newVal = new()
            {
                it_interval = new timespec { tv_sec = 0, tv_nsec = 0 },
                it_value = new timespec { tv_sec = 0, tv_nsec = 25_000_000 }, // 25ms one-shot
            };
            itimerspec oldVal = default;
            Assert.AreEqual(0, timerfd_settime(tfd, 0, in newVal, ref oldVal));
            Assert.AreEqual(0L, oldVal.it_value.tv_sec.Value);
            Assert.AreEqual(0, oldVal.it_value.tv_nsec);

            // Check timerfd_gettime while armed
            itimerspec currVal = default;
            Assert.AreEqual(0, timerfd_gettime(tfd, ref currVal));
            Assert.IsTrue(currVal.it_value.tv_sec.Value >= 0);

            // Wait for expiration with poll (generous timeout for QEMU arm64 emulation)
            pollfd pfd = new() { fd = tfd, events = (short)POLLIN };
            int prc;
            while ((prc = poll(ref pfd, 1, 2000)) == -1 && errno == EINTR)
            {
            }
            Assert.AreEqual(1, prc, $"timerfd did not expire within timeout (errno={errno})");
            Assert.AreNotEqual(0, pfd.revents & POLLIN);

            ulong expirations = 0;
            Assert.AreEqual((nint)sizeof(ulong), read(tfd, &expirations, (nuint)sizeof(ulong)));
            Assert.IsTrue(expirations >= 1);
        }
        finally
        {
            SafeClose(ref tfd);
        }
    }

    [TestMethod]
    public void TestSigsetOpsAndSignalfdDelivery()
    {
        TestPlatform.RequireMusl();

        // 1. Test sigset manipulation functions directly
        sigset_t set = default;
        Assert.AreEqual(0, sigemptyset(ref set));
        Assert.AreEqual(1, sigisemptyset(ref set));
        Assert.AreEqual(0, sigismember(ref set, SIGUSR1));

        Assert.AreEqual(0, sigaddset(ref set, SIGUSR1));
        Assert.AreEqual(0, sigaddset(ref set, SIGUSR2));
        Assert.AreEqual(0, sigisemptyset(ref set));
        Assert.AreEqual(1, sigismember(ref set, SIGUSR1));
        Assert.AreEqual(1, sigismember(ref set, SIGUSR2));
        Assert.AreEqual(0, sigismember(ref set, SIGTERM));

        Assert.AreEqual(0, sigdelset(ref set, SIGUSR2));
        Assert.AreEqual(0, sigismember(ref set, SIGUSR2));
        Assert.AreEqual(1, sigismember(ref set, SIGUSR1));

        // 2. Test signalfd with real SIGUSR1 delivery on a dedicated worker thread using tgkill
        Exception? workerEx = null;
        var worker = new Thread(() =>
        {
            sigset_t blockSet = default;
            sigset_t oldSet = default;
            bool maskChanged = false;
            int sfd = -1;
            try
            {
                Assert.AreEqual(0, sigemptyset(ref blockSet));
                Assert.AreEqual(0, sigaddset(ref blockSet, SIGUSR1));

                Assert.AreEqual(0, pthread_sigmask(SIG_BLOCK, ref blockSet, ref oldSet));
                maskChanged = true;

                sfd = signalfd(-1, ref blockSet, SFD_CLOEXEC | SFD_NONBLOCK);
                Assert.IsTrue(sfd >= 0, $"signalfd failed: errno={errno}");

                // Non-blocking read before signal must return EAGAIN
                signalfd_siginfo info = default;
                Assert.AreEqual((nint)(-1), read(sfd, &info, (nuint)sizeof(signalfd_siginfo)));
                Assert.AreEqual(EAGAIN, errno);

                // Send SIGUSR1 specifically to this worker thread via tgkill
                var sysTgkill = TestPlatform.IsX64 ? (nint)musl.x86_64.SYS_tgkill : (nint)musl.aarch64.SYS_tgkill;
                var selfPid = getpid().Value;
                var selfTid = gettid().Value;
                Assert.AreEqual((nint)0, syscall(sysTgkill, selfPid, selfTid, SIGUSR1));

                // Poll & read signalfd_siginfo (retrying EINTR)
                pollfd pfd = new() { fd = sfd, events = (short)POLLIN };
                int prc;
                while ((prc = poll(ref pfd, 1, 1000)) == -1 && errno == EINTR)
                {
                }
                Assert.AreEqual(1, prc, $"poll on signalfd failed: errno={errno}");
                Assert.AreNotEqual(0, pfd.revents & POLLIN);

                var nread = read(sfd, &info, (nuint)sizeof(signalfd_siginfo));
                Assert.AreEqual((nint)sizeof(signalfd_siginfo), nread);
                Assert.AreEqual((uint)SIGUSR1, info.ssi_signo);
                Assert.AreEqual((uint)selfPid, info.ssi_pid);
            }
            catch (Exception ex)
            {
                workerEx = ex;
            }
            finally
            {
                // Drain any pending SIGUSR1 BEFORE restoring the signal mask so a failed assertion
                // can never deliver an unhandled terminating SIGUSR1 to the test host.
                if (maskChanged)
                {
                    if (sfd >= 0)
                    {
                        signalfd_siginfo drain = default;
                        while (read(sfd, &drain, (nuint)sizeof(signalfd_siginfo)) > 0)
                        {
                        }
                    }
                    else
                    {
                        siginfo_t drainInfo = default;
                        timespec zeroTimeout = default;
                        while (sigtimedwait(ref blockSet, ref drainInfo, in zeroTimeout) > 0)
                        {
                        }
                    }
                }
                SafeClose(ref sfd);
                if (maskChanged)
                {
                    sigset_t unused = default;
                    _ = pthread_sigmask(SIG_SETMASK, ref oldSet, ref unused);
                }
            }
        });

        worker.Start();
        worker.Join();
        if (workerEx != null)
        {
            throw new AssertFailedException($"signalfd worker thread failed: {workerEx}", workerEx);
        }
    }
}

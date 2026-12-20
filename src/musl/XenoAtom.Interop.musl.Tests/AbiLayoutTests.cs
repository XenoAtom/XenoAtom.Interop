// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.musl;

[TestClass]
public unsafe class AbiLayoutTests
{
    private static readonly Lazy<Dictionary<string, long>> NativeMetrics = new(CompileAndRunNativeProbe);

    private static Dictionary<string, long> GetNativeMetrics()
    {
        TestPlatform.RequireMusl();
        return NativeMetrics.Value;
    }

    private static Dictionary<string, long> CompileAndRunNativeProbe()
    {
        var tempDir = TestPlatform.CreateTempDirectory("musl-abi");
        try
        {
            var sourcePath = Path.Combine(tempDir, "abi_probe.c");
            var binaryPath = Path.Combine(tempDir, "abi_probe");

            var cSource = """
                #define _GNU_SOURCE
                #include <errno.h>
                #include <fcntl.h>
                #include <limits.h>
                #include <poll.h>
                #include <sched.h>
                #include <signal.h>
                #include <stddef.h>
                #include <stdint.h>
                #include <stdio.h>
                #include <sys/epoll.h>
                #include <sys/eventfd.h>
                #include <sys/inotify.h>
                #include <sys/ipc.h>
                #include <sys/mman.h>
                #include <sys/prctl.h>
                #include <sys/resource.h>
                #include <sys/select.h>
                #include <sys/sem.h>
                #include <sys/shm.h>
                #include <sys/signalfd.h>
                #include <sys/socket.h>
                #include <sys/stat.h>
                #include <sys/statfs.h>
                #include <sys/statvfs.h>
                #include <sys/syscall.h>
                #include <sys/sysinfo.h>
                #include <sys/time.h>
                #include <sys/timerfd.h>
                #include <sys/times.h>
                #include <sys/uio.h>
                #include <sys/un.h>
                #include <sys/utsname.h>
                #include <sys/wait.h>
                #include <termios.h>
                #include <time.h>
                #include <ucontext.h>
                #include <unistd.h>

                #define PRINT_SIZE(name, type) printf("size:" name "=%zu\n", sizeof(type))
                #define PRINT_OFF(name, type, field) printf("off:" name "." #field "=%zu\n", offsetof(type, field))
                #define PRINT_CONST(name, val) printf("const:" name "=%lld\n", (long long)(val))

                int main(void) {
                    /* stat */
                    PRINT_SIZE("stat", struct stat);
                    PRINT_OFF("stat", struct stat, st_dev);
                    PRINT_OFF("stat", struct stat, st_ino);
                    PRINT_OFF("stat", struct stat, st_mode);
                    PRINT_OFF("stat", struct stat, st_nlink);
                    PRINT_OFF("stat", struct stat, st_uid);
                    PRINT_OFF("stat", struct stat, st_gid);
                    PRINT_OFF("stat", struct stat, st_rdev);
                    PRINT_OFF("stat", struct stat, st_size);
                    PRINT_OFF("stat", struct stat, st_blksize);
                    PRINT_OFF("stat", struct stat, st_blocks);
                    PRINT_OFF("stat", struct stat, st_atim);
                    PRINT_OFF("stat", struct stat, st_mtim);
                    PRINT_OFF("stat", struct stat, st_ctim);

                    /* statx */
                    PRINT_SIZE("statx_timestamp", struct statx_timestamp);
                    PRINT_OFF("statx_timestamp", struct statx_timestamp, tv_sec);
                    PRINT_OFF("statx_timestamp", struct statx_timestamp, tv_nsec);
                    PRINT_SIZE("statx", struct statx);
                    PRINT_OFF("statx", struct statx, stx_mask);
                    PRINT_OFF("statx", struct statx, stx_blksize);
                    PRINT_OFF("statx", struct statx, stx_attributes);
                    PRINT_OFF("statx", struct statx, stx_nlink);
                    PRINT_OFF("statx", struct statx, stx_uid);
                    PRINT_OFF("statx", struct statx, stx_gid);
                    PRINT_OFF("statx", struct statx, stx_mode);
                    PRINT_OFF("statx", struct statx, stx_ino);
                    PRINT_OFF("statx", struct statx, stx_size);
                    PRINT_OFF("statx", struct statx, stx_blocks);
                    PRINT_OFF("statx", struct statx, stx_atime);
                    PRINT_OFF("statx", struct statx, stx_btime);
                    PRINT_OFF("statx", struct statx, stx_ctime);
                    PRINT_OFF("statx", struct statx, stx_mtime);
                    PRINT_OFF("statx", struct statx, stx_mnt_id);

                    /* utsname */
                    PRINT_SIZE("utsname", struct utsname);
                    PRINT_OFF("utsname", struct utsname, sysname);
                    PRINT_OFF("utsname", struct utsname, nodename);
                    PRINT_OFF("utsname", struct utsname, release);
                    PRINT_OFF("utsname", struct utsname, version);
                    PRINT_OFF("utsname", struct utsname, machine);
                    PRINT_OFF("utsname", struct utsname, domainname);

                    /* time structs */
                    PRINT_SIZE("timespec", struct timespec);
                    PRINT_OFF("timespec", struct timespec, tv_sec);
                    PRINT_OFF("timespec", struct timespec, tv_nsec);

                    PRINT_SIZE("timeval", struct timeval);
                    PRINT_OFF("timeval", struct timeval, tv_sec);
                    PRINT_OFF("timeval", struct timeval, tv_usec);

                    PRINT_SIZE("itimerspec", struct itimerspec);
                    PRINT_OFF("itimerspec", struct itimerspec, it_interval);
                    PRINT_OFF("itimerspec", struct itimerspec, it_value);

                    PRINT_SIZE("itimerval", struct itimerval);
                    PRINT_OFF("itimerval", struct itimerval, it_interval);
                    PRINT_OFF("itimerval", struct itimerval, it_value);

                    PRINT_SIZE("tm", struct tm);
                    PRINT_OFF("tm", struct tm, tm_sec);
                    PRINT_OFF("tm", struct tm, tm_year);
                    PRINT_OFF("tm", struct tm, tm_gmtoff);
                    PRINT_OFF("tm", struct tm, tm_zone);

                    /* epoll */
                    PRINT_SIZE("epoll_data", union epoll_data);
                    PRINT_SIZE("epoll_event", struct epoll_event);
                    PRINT_OFF("epoll_event", struct epoll_event, events);
                    PRINT_OFF("epoll_event", struct epoll_event, data);
                    PRINT_SIZE("epoll_params", struct epoll_params);

                    /* pollfd */
                    PRINT_SIZE("pollfd", struct pollfd);
                    PRINT_OFF("pollfd", struct pollfd, fd);
                    PRINT_OFF("pollfd", struct pollfd, events);
                    PRINT_OFF("pollfd", struct pollfd, revents);

                    /* rlimit & rusage */
                    PRINT_SIZE("rlimit", struct rlimit);
                    PRINT_OFF("rlimit", struct rlimit, rlim_cur);
                    PRINT_OFF("rlimit", struct rlimit, rlim_max);

                    PRINT_SIZE("rusage", struct rusage);
                    PRINT_OFF("rusage", struct rusage, ru_utime);
                    PRINT_OFF("rusage", struct rusage, ru_stime);
                    PRINT_OFF("rusage", struct rusage, ru_maxrss);
                    PRINT_OFF("rusage", struct rusage, ru_minflt);
                    PRINT_OFF("rusage", struct rusage, ru_majflt);
                    PRINT_OFF("rusage", struct rusage, ru_nvcsw);
                    PRINT_OFF("rusage", struct rusage, ru_nivcsw);

                    /* sysinfo */
                    PRINT_SIZE("sysinfo", struct sysinfo);
                    PRINT_OFF("sysinfo", struct sysinfo, uptime);
                    PRINT_OFF("sysinfo", struct sysinfo, loads);
                    PRINT_OFF("sysinfo", struct sysinfo, totalram);
                    PRINT_OFF("sysinfo", struct sysinfo, freeram);
                    PRINT_OFF("sysinfo", struct sysinfo, sharedram);
                    PRINT_OFF("sysinfo", struct sysinfo, bufferram);
                    PRINT_OFF("sysinfo", struct sysinfo, totalswap);
                    PRINT_OFF("sysinfo", struct sysinfo, freeswap);
                    PRINT_OFF("sysinfo", struct sysinfo, procs);
                    PRINT_OFF("sysinfo", struct sysinfo, totalhigh);
                    PRINT_OFF("sysinfo", struct sysinfo, freehigh);
                    PRINT_OFF("sysinfo", struct sysinfo, mem_unit);

                    /* sockets & uio */
                    PRINT_SIZE("sockaddr", struct sockaddr);
                    PRINT_OFF("sockaddr", struct sockaddr, sa_family);
                    PRINT_OFF("sockaddr", struct sockaddr, sa_data);

                    PRINT_SIZE("sockaddr_storage", struct sockaddr_storage);
                    PRINT_OFF("sockaddr_storage", struct sockaddr_storage, ss_family);

                    PRINT_SIZE("sockaddr_un", struct sockaddr_un);
                    PRINT_OFF("sockaddr_un", struct sockaddr_un, sun_family);
                    PRINT_OFF("sockaddr_un", struct sockaddr_un, sun_path);

                    PRINT_SIZE("iovec", struct iovec);
                    PRINT_OFF("iovec", struct iovec, iov_base);
                    PRINT_OFF("iovec", struct iovec, iov_len);

                    PRINT_SIZE("msghdr", struct msghdr);
                    PRINT_OFF("msghdr", struct msghdr, msg_name);
                    PRINT_OFF("msghdr", struct msghdr, msg_namelen);
                    PRINT_OFF("msghdr", struct msghdr, msg_iov);
                    PRINT_OFF("msghdr", struct msghdr, msg_iovlen);
                    PRINT_OFF("msghdr", struct msghdr, msg_control);
                    PRINT_OFF("msghdr", struct msghdr, msg_controllen);
                    PRINT_OFF("msghdr", struct msghdr, msg_flags);

                    PRINT_SIZE("cmsghdr", struct cmsghdr);
                    PRINT_OFF("cmsghdr", struct cmsghdr, cmsg_len);
                    PRINT_OFF("cmsghdr", struct cmsghdr, cmsg_level);
                    PRINT_OFF("cmsghdr", struct cmsghdr, cmsg_type);

                    PRINT_SIZE("mmsghdr", struct mmsghdr);
                    PRINT_OFF("mmsghdr", struct mmsghdr, msg_hdr);
                    PRINT_OFF("mmsghdr", struct mmsghdr, msg_len);

                    PRINT_SIZE("ucred", struct ucred);
                    PRINT_OFF("ucred", struct ucred, pid);
                    PRINT_OFF("ucred", struct ucred, uid);
                    PRINT_OFF("ucred", struct ucred, gid);

                    PRINT_SIZE("linger", struct linger);
                    PRINT_OFF("linger", struct linger, l_onoff);
                    PRINT_OFF("linger", struct linger, l_linger);

                    /* termios & winsize */
                    PRINT_SIZE("termios", struct termios);
                    PRINT_OFF("termios", struct termios, c_iflag);
                    PRINT_OFF("termios", struct termios, c_oflag);
                    PRINT_OFF("termios", struct termios, c_cflag);
                    PRINT_OFF("termios", struct termios, c_lflag);
                    PRINT_OFF("termios", struct termios, c_line);
                    PRINT_OFF("termios", struct termios, c_cc);
                    PRINT_OFF("termios", struct termios, __c_ispeed);
                    PRINT_OFF("termios", struct termios, __c_ospeed);

                    PRINT_SIZE("winsize", struct winsize);
                    PRINT_OFF("winsize", struct winsize, ws_row);
                    PRINT_OFF("winsize", struct winsize, ws_col);
                    PRINT_OFF("winsize", struct winsize, ws_xpixel);
                    PRINT_OFF("winsize", struct winsize, ws_ypixel);

                    /* signals */
                    PRINT_SIZE("sigset_t", sigset_t);
                    PRINT_SIZE("sigaction", struct sigaction);
                    PRINT_OFF("sigaction", struct sigaction, sa_mask);
                    PRINT_OFF("sigaction", struct sigaction, sa_flags);
                    PRINT_OFF("sigaction", struct sigaction, sa_restorer);

                    PRINT_SIZE("siginfo_t", siginfo_t);
                    PRINT_OFF("siginfo_t", siginfo_t, si_signo);
                    PRINT_OFF("siginfo_t", siginfo_t, si_errno);
                    PRINT_OFF("siginfo_t", siginfo_t, si_code);

                    PRINT_SIZE("signalfd_siginfo", struct signalfd_siginfo);
                    PRINT_OFF("signalfd_siginfo", struct signalfd_siginfo, ssi_signo);
                    PRINT_OFF("signalfd_siginfo", struct signalfd_siginfo, ssi_errno);
                    PRINT_OFF("signalfd_siginfo", struct signalfd_siginfo, ssi_code);
                    PRINT_OFF("signalfd_siginfo", struct signalfd_siginfo, ssi_pid);
                    PRINT_OFF("signalfd_siginfo", struct signalfd_siginfo, ssi_uid);
                    PRINT_OFF("signalfd_siginfo", struct signalfd_siginfo, ssi_fd);
                    PRINT_OFF("signalfd_siginfo", struct signalfd_siginfo, ssi_status);
                    PRINT_OFF("signalfd_siginfo", struct signalfd_siginfo, ssi_addr);
                    PRINT_OFF("signalfd_siginfo", struct signalfd_siginfo, ssi_syscall);
                    PRINT_OFF("signalfd_siginfo", struct signalfd_siginfo, ssi_call_addr);
                    PRINT_OFF("signalfd_siginfo", struct signalfd_siginfo, ssi_arch);

                    PRINT_SIZE("sigaltstack", stack_t);
                    PRINT_OFF("sigaltstack", stack_t, ss_sp);
                    PRINT_OFF("sigaltstack", stack_t, ss_flags);
                    PRINT_OFF("sigaltstack", stack_t, ss_size);

                    /* ucontext & sigcontext */
                    PRINT_SIZE("sigcontext", struct sigcontext);
                    PRINT_SIZE("mcontext_t", mcontext_t);
                    PRINT_SIZE("ucontext_t", ucontext_t);
                    PRINT_OFF("ucontext_t", ucontext_t, uc_mcontext);
                #ifdef __aarch64__
                    PRINT_OFF("sigcontext", struct sigcontext, __reserved);
                    PRINT_SIZE("fpregset_t", fpregset_t);
                    PRINT_SIZE("fpsimd_context", struct fpsimd_context);
                    PRINT_OFF("fpsimd_context", struct fpsimd_context, vregs);
                #endif

                    /* statfs & statvfs */
                    PRINT_SIZE("statfs", struct statfs);
                    PRINT_OFF("statfs", struct statfs, f_type);
                    PRINT_OFF("statfs", struct statfs, f_bsize);
                    PRINT_OFF("statfs", struct statfs, f_blocks);
                    PRINT_OFF("statfs", struct statfs, f_bfree);
                    PRINT_OFF("statfs", struct statfs, f_bavail);
                    PRINT_OFF("statfs", struct statfs, f_files);
                    PRINT_OFF("statfs", struct statfs, f_ffree);
                    PRINT_OFF("statfs", struct statfs, f_fsid);
                    PRINT_OFF("statfs", struct statfs, f_namelen);
                    PRINT_OFF("statfs", struct statfs, f_frsize);
                    PRINT_OFF("statfs", struct statfs, f_flags);

                    PRINT_SIZE("statvfs", struct statvfs);
                    PRINT_OFF("statvfs", struct statvfs, f_bsize);
                    PRINT_OFF("statvfs", struct statvfs, f_frsize);
                    PRINT_OFF("statvfs", struct statvfs, f_blocks);
                    PRINT_OFF("statvfs", struct statvfs, f_bfree);
                    PRINT_OFF("statvfs", struct statvfs, f_bavail);
                    PRINT_OFF("statvfs", struct statvfs, f_files);
                    PRINT_OFF("statvfs", struct statvfs, f_ffree);
                    PRINT_OFF("statvfs", struct statvfs, f_favail);
                    PRINT_OFF("statvfs", struct statvfs, f_fsid);
                    PRINT_OFF("statvfs", struct statvfs, f_flag);
                    PRINT_OFF("statvfs", struct statvfs, f_namemax);
                    PRINT_OFF("statvfs", struct statvfs, f_type);

                    /* flock, fd_set, inotify_event, ipc */
                    PRINT_SIZE("flock", struct flock);
                    PRINT_OFF("flock", struct flock, l_type);
                    PRINT_OFF("flock", struct flock, l_whence);
                    PRINT_OFF("flock", struct flock, l_start);
                    PRINT_OFF("flock", struct flock, l_len);
                    PRINT_OFF("flock", struct flock, l_pid);

                    PRINT_SIZE("fd_set", fd_set);

                    PRINT_SIZE("inotify_event", struct inotify_event);
                    PRINT_OFF("inotify_event", struct inotify_event, wd);
                    PRINT_OFF("inotify_event", struct inotify_event, mask);
                    PRINT_OFF("inotify_event", struct inotify_event, cookie);
                    PRINT_OFF("inotify_event", struct inotify_event, len);
                    PRINT_OFF("inotify_event", struct inotify_event, name);

                    PRINT_SIZE("ipc_perm", struct ipc_perm);
                    PRINT_SIZE("semid_ds", struct semid_ds);
                    PRINT_OFF("semid_ds", struct semid_ds, sem_perm);
                    PRINT_OFF("semid_ds", struct semid_ds, sem_otime);
                    PRINT_OFF("semid_ds", struct semid_ds, sem_ctime);
                    PRINT_OFF("semid_ds", struct semid_ds, sem_nsems);
                    PRINT_SIZE("shmid_ds", struct shmid_ds);

                    /* arch-specific and shared constants */
                    PRINT_CONST("O_DIRECT", O_DIRECT);
                    PRINT_CONST("O_DIRECTORY", O_DIRECTORY);
                    PRINT_CONST("O_LARGEFILE", O_LARGEFILE);
                    PRINT_CONST("O_NOFOLLOW", O_NOFOLLOW);
                    PRINT_CONST("O_TMPFILE", O_TMPFILE);
                    PRINT_CONST("O_CLOEXEC", O_CLOEXEC);
                    PRINT_CONST("O_NONBLOCK", O_NONBLOCK);
                    PRINT_CONST("O_CREAT", O_CREAT);
                    PRINT_CONST("O_EXCL", O_EXCL);
                    PRINT_CONST("O_TRUNC", O_TRUNC);
                    PRINT_CONST("O_APPEND", O_APPEND);
                    PRINT_CONST("AT_FDCWD", AT_FDCWD);
                    PRINT_CONST("FD_CLOEXEC", FD_CLOEXEC);
                    PRINT_CONST("AT_SYMLINK_NOFOLLOW", AT_SYMLINK_NOFOLLOW);
                    PRINT_CONST("AT_REMOVEDIR", AT_REMOVEDIR);
                    PRINT_CONST("SYS_getpid", SYS_getpid);
                    PRINT_CONST("SYS_gettid", SYS_gettid);
                    PRINT_CONST("SYS_tgkill", SYS_tgkill);
                    PRINT_CONST("SYS_openat", SYS_openat);
                    PRINT_CONST("SYS_read", SYS_read);
                    PRINT_CONST("SYS_write", SYS_write);
                    PRINT_CONST("SYS_close", SYS_close);
                    PRINT_CONST("SYS_epoll_ctl", SYS_epoll_ctl);
                    PRINT_CONST("EPOLLIN", EPOLLIN);
                    PRINT_CONST("EPOLLOUT", EPOLLOUT);
                    PRINT_CONST("EPOLLERR", EPOLLERR);
                    PRINT_CONST("EPOLLHUP", EPOLLHUP);
                    PRINT_CONST("EPOLLET", (int)EPOLLET);
                    PRINT_CONST("EPOLL_CTL_ADD", EPOLL_CTL_ADD);
                    PRINT_CONST("EPOLL_CTL_DEL", EPOLL_CTL_DEL);
                    PRINT_CONST("EPOLL_CTL_MOD", EPOLL_CTL_MOD);
                    PRINT_CONST("EPOLL_CLOEXEC", EPOLL_CLOEXEC);
                    PRINT_CONST("EPOLL_NONBLOCK", EPOLL_NONBLOCK);
                    PRINT_CONST("POLLIN", POLLIN);
                    PRINT_CONST("POLLOUT", POLLOUT);
                    PRINT_CONST("POLLERR", POLLERR);
                    PRINT_CONST("POLLHUP", POLLHUP);
                    PRINT_CONST("CLOCK_REALTIME", CLOCK_REALTIME);
                    PRINT_CONST("CLOCK_MONOTONIC", CLOCK_MONOTONIC);
                    PRINT_CONST("CLOCK_BOOTTIME", CLOCK_BOOTTIME);
                    PRINT_CONST("TIMER_ABSTIME", TIMER_ABSTIME);
                    PRINT_CONST("_SC_PAGESIZE", _SC_PAGESIZE);
                    PRINT_CONST("_SC_NPROCESSORS_ONLN", _SC_NPROCESSORS_ONLN);
                    PRINT_CONST("_SC_OPEN_MAX", _SC_OPEN_MAX);
                    PRINT_CONST("_SC_CLK_TCK", _SC_CLK_TCK);
                    PRINT_CONST("SIGUSR1", SIGUSR1);
                    PRINT_CONST("SIGUSR2", SIGUSR2);
                    PRINT_CONST("SIGTERM", SIGTERM);
                    PRINT_CONST("SIGCHLD", SIGCHLD);
                    PRINT_CONST("SIG_BLOCK", SIG_BLOCK);
                    PRINT_CONST("SIG_UNBLOCK", SIG_UNBLOCK);
                    PRINT_CONST("SIG_SETMASK", SIG_SETMASK);
                    PRINT_CONST("SIGSTKSZ", SIGSTKSZ);
                    PRINT_CONST("PROT_READ", PROT_READ);
                    PRINT_CONST("PROT_WRITE", PROT_WRITE);
                    PRINT_CONST("MAP_PRIVATE", MAP_PRIVATE);
                    PRINT_CONST("MAP_SHARED", MAP_SHARED);
                    PRINT_CONST("MAP_ANONYMOUS", MAP_ANONYMOUS);
                    PRINT_CONST("MADV_DONTNEED", MADV_DONTNEED);
                    PRINT_CONST("MFD_CLOEXEC", MFD_CLOEXEC);
                    PRINT_CONST("AF_UNIX", AF_UNIX);
                    PRINT_CONST("SOCK_STREAM", SOCK_STREAM);
                    PRINT_CONST("SOCK_DGRAM", SOCK_DGRAM);
                    PRINT_CONST("SOCK_NONBLOCK", SOCK_NONBLOCK);
                    PRINT_CONST("SOCK_CLOEXEC", SOCK_CLOEXEC);
                    PRINT_CONST("SOL_SOCKET", SOL_SOCKET);
                    PRINT_CONST("SO_REUSEADDR", SO_REUSEADDR);
                    PRINT_CONST("SO_RCVBUF", SO_RCVBUF);
                    PRINT_CONST("EFD_CLOEXEC", EFD_CLOEXEC);
                    PRINT_CONST("EFD_NONBLOCK", EFD_NONBLOCK);
                    PRINT_CONST("EFD_SEMAPHORE", EFD_SEMAPHORE);
                    PRINT_CONST("TFD_CLOEXEC", TFD_CLOEXEC);
                    PRINT_CONST("TFD_NONBLOCK", TFD_NONBLOCK);
                    PRINT_CONST("SFD_CLOEXEC", SFD_CLOEXEC);
                    PRINT_CONST("SFD_NONBLOCK", SFD_NONBLOCK);
                    PRINT_CONST("ENOENT", ENOENT);
                    PRINT_CONST("EEXIST", EEXIST);
                    PRINT_CONST("EBADF", EBADF);
                    PRINT_CONST("EINVAL", EINVAL);
                    PRINT_CONST("ENOTDIR", ENOTDIR);
                    PRINT_CONST("EAGAIN", EAGAIN);
                    PRINT_CONST("EPIPE", EPIPE);
                    PRINT_CONST("PR_SET_NAME", PR_SET_NAME);
                    PRINT_CONST("PR_GET_NAME", PR_GET_NAME);
                    PRINT_CONST("PR_GET_DUMPABLE", PR_GET_DUMPABLE);
                    PRINT_CONST("RLIMIT_NOFILE", RLIMIT_NOFILE);
                    PRINT_CONST("RUSAGE_SELF", RUSAGE_SELF);
                    return 0;
                }
                """;

            File.WriteAllText(sourcePath, cSource, Encoding.UTF8);

            var compileResult = RunProcess("gcc", $"-O2 -Wall -Wextra -o \"{binaryPath}\" \"{sourcePath}\"");
            Assert.AreEqual(0, compileResult.ExitCode, $"gcc failed:\nSTDOUT:\n{compileResult.StdOut}\nSTDERR:\n{compileResult.StdErr}");

            var runResult = RunProcess(binaryPath, string.Empty);
            Assert.AreEqual(0, runResult.ExitCode, $"abi_probe failed:\nSTDOUT:\n{runResult.StdOut}\nSTDERR:\n{runResult.StdErr}");

            var metrics = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var rawLine in runResult.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var eq = rawLine.IndexOf('=');
                Assert.IsTrue(eq > 0, $"Unexpected probe output line: '{rawLine}'");
                var key = rawLine[..eq];
                var value = long.Parse(rawLine[(eq + 1)..], CultureInfo.InvariantCulture);
                metrics[key] = value;
            }

            return metrics;
        }
        finally
        {
            TestPlatform.TryDeleteDirectory(tempDir);
        }
    }

    private static (int ExitCode, string StdOut, string StdErr) RunProcess(string fileName, string arguments)
    {
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        process.Start();
        var stdOutTask = process.StandardOutput.ReadToEndAsync();
        var stdErrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return (process.ExitCode, stdOutTask.GetAwaiter().GetResult(), stdErrTask.GetAwaiter().GetResult());
    }

    private static void CheckSize(Dictionary<string, long> metrics, List<string> failures, string name, long csSize)
    {
        var key = $"size:{name}";
        var cSize = metrics[key];
        if (cSize != csSize)
        {
            failures.Add($"sizeof({name}): C={cSize}, C#={csSize}");
        }
    }

    private static void CheckOffset(Dictionary<string, long> metrics, List<string> failures, string structName, string fieldName, long csOffset)
    {
        var key = $"off:{structName}.{fieldName}";
        var cOffset = metrics[key];
        if (cOffset != csOffset)
        {
            failures.Add($"offsetof({structName}, {fieldName}): C={cOffset}, C#={csOffset}");
        }
    }

    private static void CheckMarshalOffset<TStruct>(Dictionary<string, long> metrics, List<string> failures, string structName, string fieldName)
        where TStruct : unmanaged
    {
        var key = $"off:{structName}.{fieldName}";
        var cOffset = metrics[key];
        var marshalOffset = (long)Marshal.OffsetOf<TStruct>(fieldName);
        if (cOffset != marshalOffset)
        {
            failures.Add($"Marshal.OffsetOf({structName}, {fieldName}): C={cOffset}, C#={marshalOffset}");
        }
    }

    private static void CheckConst(Dictionary<string, long> metrics, List<string> failures, string name, long csValue)
    {
        var key = $"const:{name}";
        var cValue = metrics[key];
        if (cValue != csValue)
        {
            failures.Add($"const {name}: C={cValue}, C#={csValue}");
        }
    }

    private static long FieldOffset<TStruct, TField>(ref TStruct container, ref TField field)
        where TStruct : unmanaged
        where TField : unmanaged
        => (long)Unsafe.ByteOffset(ref Unsafe.As<TStruct, byte>(ref container), ref Unsafe.As<TField, byte>(ref field));

    [TestMethod]
    public void VerifyStatAndFilesystemStructLayouts()
    {
        var m = GetNativeMetrics();
        var failures = new List<string>();

        if (TestPlatform.IsX64)
        {
            musl.x86_64.stat_t s = default;
            CheckSize(m, failures, "stat", sizeof(musl.x86_64.stat_t));
            CheckOffset(m, failures, "stat", "st_dev", FieldOffset(ref s, ref s.st_dev));
            CheckOffset(m, failures, "stat", "st_ino", FieldOffset(ref s, ref s.st_ino));
            CheckOffset(m, failures, "stat", "st_mode", FieldOffset(ref s, ref s.st_mode));
            CheckOffset(m, failures, "stat", "st_nlink", FieldOffset(ref s, ref s.st_nlink));
            CheckOffset(m, failures, "stat", "st_uid", FieldOffset(ref s, ref s.st_uid));
            CheckOffset(m, failures, "stat", "st_gid", FieldOffset(ref s, ref s.st_gid));
            CheckOffset(m, failures, "stat", "st_rdev", FieldOffset(ref s, ref s.st_rdev));
            CheckOffset(m, failures, "stat", "st_size", FieldOffset(ref s, ref s.st_size));
            CheckOffset(m, failures, "stat", "st_blksize", FieldOffset(ref s, ref s.st_blksize));
            CheckOffset(m, failures, "stat", "st_blocks", FieldOffset(ref s, ref s.st_blocks));
            CheckOffset(m, failures, "stat", "st_atim", FieldOffset(ref s, ref s.st_atim));
            CheckOffset(m, failures, "stat", "st_mtim", FieldOffset(ref s, ref s.st_mtim));
            CheckOffset(m, failures, "stat", "st_ctim", FieldOffset(ref s, ref s.st_ctim));
        }
        else if (TestPlatform.IsArm64)
        {
            musl.aarch64.stat_t s = default;
            CheckSize(m, failures, "stat", sizeof(musl.aarch64.stat_t));
            CheckOffset(m, failures, "stat", "st_dev", FieldOffset(ref s, ref s.st_dev));
            CheckOffset(m, failures, "stat", "st_ino", FieldOffset(ref s, ref s.st_ino));
            CheckOffset(m, failures, "stat", "st_mode", FieldOffset(ref s, ref s.st_mode));
            CheckOffset(m, failures, "stat", "st_nlink", FieldOffset(ref s, ref s.st_nlink));
            CheckOffset(m, failures, "stat", "st_uid", FieldOffset(ref s, ref s.st_uid));
            CheckOffset(m, failures, "stat", "st_gid", FieldOffset(ref s, ref s.st_gid));
            CheckOffset(m, failures, "stat", "st_rdev", FieldOffset(ref s, ref s.st_rdev));
            CheckOffset(m, failures, "stat", "st_size", FieldOffset(ref s, ref s.st_size));
            CheckOffset(m, failures, "stat", "st_blksize", FieldOffset(ref s, ref s.st_blksize));
            CheckOffset(m, failures, "stat", "st_blocks", FieldOffset(ref s, ref s.st_blocks));
            CheckOffset(m, failures, "stat", "st_atim", FieldOffset(ref s, ref s.st_atim));
            CheckOffset(m, failures, "stat", "st_mtim", FieldOffset(ref s, ref s.st_mtim));
            CheckOffset(m, failures, "stat", "st_ctim", FieldOffset(ref s, ref s.st_ctim));
            CheckMarshalOffset<musl.aarch64.stat_t>(m, failures, "stat", "st_size");
            CheckMarshalOffset<musl.aarch64.stat_t>(m, failures, "stat", "st_mtim");
        }
        else
        {
            Assert.Fail($"Unexpected architecture: {RuntimeInformation.OSArchitecture}");
        }

        CheckSize(m, failures, "statx_timestamp", sizeof(statx_timestamp));
        CheckMarshalOffset<statx_timestamp>(m, failures, "statx_timestamp", "tv_sec");
        CheckMarshalOffset<statx_timestamp>(m, failures, "statx_timestamp", "tv_nsec");

        statx_t sx = default;
        CheckSize(m, failures, "statx", sizeof(statx_t));
        CheckOffset(m, failures, "statx", "stx_mask", FieldOffset(ref sx, ref sx.stx_mask));
        CheckOffset(m, failures, "statx", "stx_blksize", FieldOffset(ref sx, ref sx.stx_blksize));
        CheckOffset(m, failures, "statx", "stx_attributes", FieldOffset(ref sx, ref sx.stx_attributes));
        CheckOffset(m, failures, "statx", "stx_nlink", FieldOffset(ref sx, ref sx.stx_nlink));
        CheckOffset(m, failures, "statx", "stx_uid", FieldOffset(ref sx, ref sx.stx_uid));
        CheckOffset(m, failures, "statx", "stx_gid", FieldOffset(ref sx, ref sx.stx_gid));
        CheckOffset(m, failures, "statx", "stx_mode", FieldOffset(ref sx, ref sx.stx_mode));
        CheckOffset(m, failures, "statx", "stx_ino", FieldOffset(ref sx, ref sx.stx_ino));
        CheckOffset(m, failures, "statx", "stx_size", FieldOffset(ref sx, ref sx.stx_size));
        CheckOffset(m, failures, "statx", "stx_blocks", FieldOffset(ref sx, ref sx.stx_blocks));
        CheckOffset(m, failures, "statx", "stx_atime", FieldOffset(ref sx, ref sx.stx_atime));
        CheckOffset(m, failures, "statx", "stx_btime", FieldOffset(ref sx, ref sx.stx_btime));
        CheckOffset(m, failures, "statx", "stx_ctime", FieldOffset(ref sx, ref sx.stx_ctime));
        CheckOffset(m, failures, "statx", "stx_mtime", FieldOffset(ref sx, ref sx.stx_mtime));
        CheckOffset(m, failures, "statx", "stx_mnt_id", FieldOffset(ref sx, ref sx.stx_mnt_id));

        statfs_t sfs = default;
        CheckSize(m, failures, "statfs", sizeof(statfs_t));
        CheckOffset(m, failures, "statfs", "f_type", FieldOffset(ref sfs, ref sfs.f_type));
        CheckOffset(m, failures, "statfs", "f_bsize", FieldOffset(ref sfs, ref sfs.f_bsize));
        CheckOffset(m, failures, "statfs", "f_blocks", FieldOffset(ref sfs, ref sfs.f_blocks));
        CheckOffset(m, failures, "statfs", "f_bfree", FieldOffset(ref sfs, ref sfs.f_bfree));
        CheckOffset(m, failures, "statfs", "f_bavail", FieldOffset(ref sfs, ref sfs.f_bavail));
        CheckOffset(m, failures, "statfs", "f_files", FieldOffset(ref sfs, ref sfs.f_files));
        CheckOffset(m, failures, "statfs", "f_ffree", FieldOffset(ref sfs, ref sfs.f_ffree));
        CheckOffset(m, failures, "statfs", "f_fsid", FieldOffset(ref sfs, ref sfs.f_fsid));
        CheckOffset(m, failures, "statfs", "f_namelen", FieldOffset(ref sfs, ref sfs.f_namelen));
        CheckOffset(m, failures, "statfs", "f_frsize", FieldOffset(ref sfs, ref sfs.f_frsize));
        CheckOffset(m, failures, "statfs", "f_flags", FieldOffset(ref sfs, ref sfs.f_flags));

        statvfs_t svfs = default;
        CheckSize(m, failures, "statvfs", sizeof(statvfs_t));
        CheckOffset(m, failures, "statvfs", "f_bsize", FieldOffset(ref svfs, ref svfs.f_bsize));
        CheckOffset(m, failures, "statvfs", "f_frsize", FieldOffset(ref svfs, ref svfs.f_frsize));
        CheckOffset(m, failures, "statvfs", "f_blocks", FieldOffset(ref svfs, ref svfs.f_blocks));
        CheckOffset(m, failures, "statvfs", "f_bfree", FieldOffset(ref svfs, ref svfs.f_bfree));
        CheckOffset(m, failures, "statvfs", "f_bavail", FieldOffset(ref svfs, ref svfs.f_bavail));
        CheckOffset(m, failures, "statvfs", "f_files", FieldOffset(ref svfs, ref svfs.f_files));
        CheckOffset(m, failures, "statvfs", "f_ffree", FieldOffset(ref svfs, ref svfs.f_ffree));
        CheckOffset(m, failures, "statvfs", "f_favail", FieldOffset(ref svfs, ref svfs.f_favail));
        CheckOffset(m, failures, "statvfs", "f_fsid", FieldOffset(ref svfs, ref svfs.f_fsid));
        CheckOffset(m, failures, "statvfs", "f_flag", FieldOffset(ref svfs, ref svfs.f_flag));
        CheckOffset(m, failures, "statvfs", "f_namemax", FieldOffset(ref svfs, ref svfs.f_namemax));
        CheckOffset(m, failures, "statvfs", "f_type", FieldOffset(ref svfs, ref svfs.f_type));

        flock_t fl = default;
        CheckSize(m, failures, "flock", sizeof(flock_t));
        CheckOffset(m, failures, "flock", "l_type", FieldOffset(ref fl, ref fl.l_type));
        CheckOffset(m, failures, "flock", "l_whence", FieldOffset(ref fl, ref fl.l_whence));
        CheckOffset(m, failures, "flock", "l_start", FieldOffset(ref fl, ref fl.l_start));
        CheckOffset(m, failures, "flock", "l_len", FieldOffset(ref fl, ref fl.l_len));
        CheckOffset(m, failures, "flock", "l_pid", FieldOffset(ref fl, ref fl.l_pid));
        CheckMarshalOffset<flock_t>(m, failures, "flock", "l_start");
        CheckMarshalOffset<flock_t>(m, failures, "flock", "l_pid");

        inotify_event ie = default;
        CheckSize(m, failures, "inotify_event", sizeof(inotify_event));
        CheckOffset(m, failures, "inotify_event", "wd", FieldOffset(ref ie, ref ie.wd));
        CheckOffset(m, failures, "inotify_event", "mask", FieldOffset(ref ie, ref ie.mask));
        CheckOffset(m, failures, "inotify_event", "cookie", FieldOffset(ref ie, ref ie.cookie));
        CheckOffset(m, failures, "inotify_event", "len", FieldOffset(ref ie, ref ie.len));
        CheckOffset(m, failures, "inotify_event", "name", FieldOffset(ref ie, ref ie.name));

        Assert.AreEqual(0, failures.Count, $"ABI mismatches on {RuntimeInformation.OSArchitecture}:\n{string.Join('\n', failures)}");
    }

    [TestMethod]
    public void VerifySystemTimeAndResourceStructLayouts()
    {
        var m = GetNativeMetrics();
        var failures = new List<string>();

        utsname u = default;
        CheckSize(m, failures, "utsname", sizeof(utsname));
        CheckOffset(m, failures, "utsname", "sysname", FieldOffset(ref u, ref u.sysname[0]));
        CheckOffset(m, failures, "utsname", "nodename", FieldOffset(ref u, ref u.nodename[0]));
        CheckOffset(m, failures, "utsname", "release", FieldOffset(ref u, ref u.release[0]));
        CheckOffset(m, failures, "utsname", "version", FieldOffset(ref u, ref u.version[0]));
        CheckOffset(m, failures, "utsname", "machine", FieldOffset(ref u, ref u.machine[0]));
        CheckOffset(m, failures, "utsname", "domainname", FieldOffset(ref u, ref u.domainname[0]));

        timespec ts = default;
        CheckSize(m, failures, "timespec", sizeof(timespec));
        CheckOffset(m, failures, "timespec", "tv_sec", FieldOffset(ref ts, ref ts.tv_sec));
        CheckOffset(m, failures, "timespec", "tv_nsec", FieldOffset(ref ts, ref ts.tv_nsec));
        CheckMarshalOffset<timespec>(m, failures, "timespec", "tv_sec");
        CheckMarshalOffset<timespec>(m, failures, "timespec", "tv_nsec");

        timeval tv = default;
        CheckSize(m, failures, "timeval", sizeof(timeval));
        CheckOffset(m, failures, "timeval", "tv_sec", FieldOffset(ref tv, ref tv.tv_sec));
        CheckOffset(m, failures, "timeval", "tv_usec", FieldOffset(ref tv, ref tv.tv_usec));
        CheckMarshalOffset<timeval>(m, failures, "timeval", "tv_usec");

        itimerspec its = default;
        CheckSize(m, failures, "itimerspec", sizeof(itimerspec));
        CheckOffset(m, failures, "itimerspec", "it_interval", FieldOffset(ref its, ref its.it_interval));
        CheckOffset(m, failures, "itimerspec", "it_value", FieldOffset(ref its, ref its.it_value));
        CheckMarshalOffset<itimerspec>(m, failures, "itimerspec", "it_value");

        itimerval itv = default;
        CheckSize(m, failures, "itimerval", sizeof(itimerval));
        CheckOffset(m, failures, "itimerval", "it_interval", FieldOffset(ref itv, ref itv.it_interval));
        CheckOffset(m, failures, "itimerval", "it_value", FieldOffset(ref itv, ref itv.it_value));

        tm tmVal = default;
        CheckSize(m, failures, "tm", sizeof(tm));
        CheckOffset(m, failures, "tm", "tm_sec", FieldOffset(ref tmVal, ref tmVal.tm_sec));
        CheckOffset(m, failures, "tm", "tm_year", FieldOffset(ref tmVal, ref tmVal.tm_year));
        CheckOffset(m, failures, "tm", "tm_gmtoff", FieldOffset(ref tmVal, ref tmVal.tm_gmtoff));
        CheckOffset(m, failures, "tm", "tm_zone", (long)((byte*)&tmVal.tm_zone - (byte*)&tmVal));

        rlimit rl = default;
        CheckSize(m, failures, "rlimit", sizeof(rlimit));
        CheckOffset(m, failures, "rlimit", "rlim_cur", FieldOffset(ref rl, ref rl.rlim_cur));
        CheckOffset(m, failures, "rlimit", "rlim_max", FieldOffset(ref rl, ref rl.rlim_max));
        CheckMarshalOffset<rlimit>(m, failures, "rlimit", "rlim_max");

        rusage ru = default;
        CheckSize(m, failures, "rusage", sizeof(rusage));
        CheckOffset(m, failures, "rusage", "ru_utime", FieldOffset(ref ru, ref ru.ru_utime));
        CheckOffset(m, failures, "rusage", "ru_stime", FieldOffset(ref ru, ref ru.ru_stime));
        CheckOffset(m, failures, "rusage", "ru_maxrss", FieldOffset(ref ru, ref ru.ru_maxrss));
        CheckOffset(m, failures, "rusage", "ru_minflt", FieldOffset(ref ru, ref ru.ru_minflt));
        CheckOffset(m, failures, "rusage", "ru_majflt", FieldOffset(ref ru, ref ru.ru_majflt));
        CheckOffset(m, failures, "rusage", "ru_nvcsw", FieldOffset(ref ru, ref ru.ru_nvcsw));
        CheckOffset(m, failures, "rusage", "ru_nivcsw", FieldOffset(ref ru, ref ru.ru_nivcsw));

        sysinfo_t si = default;
        CheckSize(m, failures, "sysinfo", sizeof(sysinfo_t));
        CheckOffset(m, failures, "sysinfo", "uptime", FieldOffset(ref si, ref si.uptime));
        CheckOffset(m, failures, "sysinfo", "loads", FieldOffset(ref si, ref si.loads));
        CheckOffset(m, failures, "sysinfo", "totalram", FieldOffset(ref si, ref si.totalram));
        CheckOffset(m, failures, "sysinfo", "freeram", FieldOffset(ref si, ref si.freeram));
        CheckOffset(m, failures, "sysinfo", "sharedram", FieldOffset(ref si, ref si.sharedram));
        CheckOffset(m, failures, "sysinfo", "bufferram", FieldOffset(ref si, ref si.bufferram));
        CheckOffset(m, failures, "sysinfo", "totalswap", FieldOffset(ref si, ref si.totalswap));
        CheckOffset(m, failures, "sysinfo", "freeswap", FieldOffset(ref si, ref si.freeswap));
        CheckOffset(m, failures, "sysinfo", "procs", FieldOffset(ref si, ref si.procs));
        CheckOffset(m, failures, "sysinfo", "totalhigh", FieldOffset(ref si, ref si.totalhigh));
        CheckOffset(m, failures, "sysinfo", "freehigh", FieldOffset(ref si, ref si.freehigh));
        CheckOffset(m, failures, "sysinfo", "mem_unit", FieldOffset(ref si, ref si.mem_unit));

        Assert.AreEqual(0, failures.Count, $"ABI mismatches on {RuntimeInformation.OSArchitecture}:\n{string.Join('\n', failures)}");
    }

    [TestMethod]
    public void VerifyIpcSocketEventAndSignalStructLayouts()
    {
        var m = GetNativeMetrics();
        var failures = new List<string>();

        CheckSize(m, failures, "epoll_data", sizeof(epoll_data));
        if (TestPlatform.IsX64)
        {
            musl.x86_64.epoll_event ee = default;
            CheckSize(m, failures, "epoll_event", sizeof(musl.x86_64.epoll_event));
            CheckOffset(m, failures, "epoll_event", "events", FieldOffset(ref ee, ref ee.events));
            CheckOffset(m, failures, "epoll_event", "data", FieldOffset(ref ee, ref ee.data));
            CheckMarshalOffset<musl.x86_64.epoll_event>(m, failures, "epoll_event", "events");
            CheckMarshalOffset<musl.x86_64.epoll_event>(m, failures, "epoll_event", "data");
        }
        else if (TestPlatform.IsArm64)
        {
            musl.aarch64.epoll_event ee = default;
            CheckSize(m, failures, "epoll_event", sizeof(musl.aarch64.epoll_event));
            CheckOffset(m, failures, "epoll_event", "events", FieldOffset(ref ee, ref ee.events));
            CheckOffset(m, failures, "epoll_event", "data", FieldOffset(ref ee, ref ee.data));
            CheckMarshalOffset<musl.aarch64.epoll_event>(m, failures, "epoll_event", "events");
            CheckMarshalOffset<musl.aarch64.epoll_event>(m, failures, "epoll_event", "data");
        }
        CheckSize(m, failures, "epoll_params", sizeof(epoll_params));

        pollfd pfd = default;
        CheckSize(m, failures, "pollfd", sizeof(pollfd));
        CheckOffset(m, failures, "pollfd", "fd", FieldOffset(ref pfd, ref pfd.fd));
        CheckOffset(m, failures, "pollfd", "events", FieldOffset(ref pfd, ref pfd.events));
        CheckOffset(m, failures, "pollfd", "revents", FieldOffset(ref pfd, ref pfd.revents));
        CheckMarshalOffset<pollfd>(m, failures, "pollfd", "events");
        CheckMarshalOffset<pollfd>(m, failures, "pollfd", "revents");

        sockaddr sa = default;
        CheckSize(m, failures, "sockaddr", sizeof(sockaddr));
        CheckOffset(m, failures, "sockaddr", "sa_family", FieldOffset(ref sa, ref sa.sa_family));
        CheckOffset(m, failures, "sockaddr", "sa_data", FieldOffset(ref sa, ref sa.sa_data[0]));

        sockaddr_storage ss = default;
        CheckSize(m, failures, "sockaddr_storage", sizeof(sockaddr_storage));
        CheckOffset(m, failures, "sockaddr_storage", "ss_family", FieldOffset(ref ss, ref ss.ss_family));

        sockaddr_un sun = default;
        CheckSize(m, failures, "sockaddr_un", sizeof(sockaddr_un));
        CheckOffset(m, failures, "sockaddr_un", "sun_family", FieldOffset(ref sun, ref sun.sun_family));
        CheckOffset(m, failures, "sockaddr_un", "sun_path", FieldOffset(ref sun, ref sun.sun_path[0]));

        iovec iov = default;
        CheckSize(m, failures, "iovec", sizeof(iovec));
        CheckOffset(m, failures, "iovec", "iov_base", (long)((byte*)&iov.iov_base - (byte*)&iov));
        CheckOffset(m, failures, "iovec", "iov_len", FieldOffset(ref iov, ref iov.iov_len));
        CheckMarshalOffset<iovec>(m, failures, "iovec", "iov_len");

        msghdr msg = default;
        CheckSize(m, failures, "msghdr", sizeof(msghdr));
        CheckOffset(m, failures, "msghdr", "msg_name", (long)((byte*)&msg.msg_name - (byte*)&msg));
        CheckOffset(m, failures, "msghdr", "msg_namelen", FieldOffset(ref msg, ref msg.msg_namelen));
        CheckOffset(m, failures, "msghdr", "msg_iov", (long)((byte*)&msg.msg_iov - (byte*)&msg));
        CheckOffset(m, failures, "msghdr", "msg_iovlen", FieldOffset(ref msg, ref msg.msg_iovlen));
        CheckOffset(m, failures, "msghdr", "msg_control", (long)((byte*)&msg.msg_control - (byte*)&msg));
        CheckOffset(m, failures, "msghdr", "msg_controllen", FieldOffset(ref msg, ref msg.msg_controllen));
        CheckOffset(m, failures, "msghdr", "msg_flags", FieldOffset(ref msg, ref msg.msg_flags));
        CheckMarshalOffset<msghdr>(m, failures, "msghdr", "msg_control");
        CheckMarshalOffset<msghdr>(m, failures, "msghdr", "msg_flags");

        cmsghdr cmsg = default;
        CheckSize(m, failures, "cmsghdr", sizeof(cmsghdr));
        CheckOffset(m, failures, "cmsghdr", "cmsg_len", FieldOffset(ref cmsg, ref cmsg.cmsg_len));
        CheckOffset(m, failures, "cmsghdr", "cmsg_level", FieldOffset(ref cmsg, ref cmsg.cmsg_level));
        CheckOffset(m, failures, "cmsghdr", "cmsg_type", FieldOffset(ref cmsg, ref cmsg.cmsg_type));
        CheckMarshalOffset<cmsghdr>(m, failures, "cmsghdr", "cmsg_level");
        CheckMarshalOffset<cmsghdr>(m, failures, "cmsghdr", "cmsg_type");

        mmsghdr mmsg = default;
        CheckSize(m, failures, "mmsghdr", sizeof(mmsghdr));
        CheckOffset(m, failures, "mmsghdr", "msg_hdr", FieldOffset(ref mmsg, ref mmsg.msg_hdr));
        CheckOffset(m, failures, "mmsghdr", "msg_len", FieldOffset(ref mmsg, ref mmsg.msg_len));

        ucred uc = default;
        CheckSize(m, failures, "ucred", sizeof(ucred));
        CheckOffset(m, failures, "ucred", "pid", FieldOffset(ref uc, ref uc.pid));
        CheckOffset(m, failures, "ucred", "uid", FieldOffset(ref uc, ref uc.uid));
        CheckOffset(m, failures, "ucred", "gid", FieldOffset(ref uc, ref uc.gid));
        CheckMarshalOffset<ucred>(m, failures, "ucred", "uid");
        CheckMarshalOffset<ucred>(m, failures, "ucred", "gid");

        linger lg = default;
        CheckSize(m, failures, "linger", sizeof(linger));
        CheckOffset(m, failures, "linger", "l_onoff", FieldOffset(ref lg, ref lg.l_onoff));
        CheckOffset(m, failures, "linger", "l_linger", FieldOffset(ref lg, ref lg.l_linger));

        termios tio = default;
        CheckSize(m, failures, "termios", sizeof(termios));
        CheckOffset(m, failures, "termios", "c_iflag", FieldOffset(ref tio, ref tio.c_iflag));
        CheckOffset(m, failures, "termios", "c_oflag", FieldOffset(ref tio, ref tio.c_oflag));
        CheckOffset(m, failures, "termios", "c_cflag", FieldOffset(ref tio, ref tio.c_cflag));
        CheckOffset(m, failures, "termios", "c_lflag", FieldOffset(ref tio, ref tio.c_lflag));
        CheckOffset(m, failures, "termios", "c_line", FieldOffset(ref tio, ref tio.c_line));
        CheckOffset(m, failures, "termios", "c_cc", FieldOffset(ref tio, ref tio.c_cc[0]));
        CheckOffset(m, failures, "termios", "__c_ispeed", FieldOffset(ref tio, ref tio.__c_ispeed));
        CheckOffset(m, failures, "termios", "__c_ospeed", FieldOffset(ref tio, ref tio.__c_ospeed));

        winsize ws = default;
        CheckSize(m, failures, "winsize", sizeof(winsize));
        CheckOffset(m, failures, "winsize", "ws_row", FieldOffset(ref ws, ref ws.ws_row));
        CheckOffset(m, failures, "winsize", "ws_col", FieldOffset(ref ws, ref ws.ws_col));
        CheckOffset(m, failures, "winsize", "ws_xpixel", FieldOffset(ref ws, ref ws.ws_xpixel));
        CheckOffset(m, failures, "winsize", "ws_ypixel", FieldOffset(ref ws, ref ws.ws_ypixel));
        CheckMarshalOffset<winsize>(m, failures, "winsize", "ws_col");

        CheckSize(m, failures, "sigset_t", sizeof(sigset_t));

        sigaction_t sact = default;
        CheckSize(m, failures, "sigaction", sizeof(sigaction_t));
        CheckOffset(m, failures, "sigaction", "sa_mask", FieldOffset(ref sact, ref sact.sa_mask));
        CheckOffset(m, failures, "sigaction", "sa_flags", FieldOffset(ref sact, ref sact.sa_flags));
        CheckOffset(m, failures, "sigaction", "sa_restorer", (long)((byte*)&sact.sa_restorer - (byte*)&sact));

        siginfo_t sinfo = default;
        CheckSize(m, failures, "siginfo_t", sizeof(siginfo_t));
        CheckOffset(m, failures, "siginfo_t", "si_signo", FieldOffset(ref sinfo, ref sinfo.si_signo));
        CheckOffset(m, failures, "siginfo_t", "si_errno", FieldOffset(ref sinfo, ref sinfo.si_errno));
        CheckOffset(m, failures, "siginfo_t", "si_code", FieldOffset(ref sinfo, ref sinfo.si_code));

        signalfd_siginfo sfsi = default;
        CheckSize(m, failures, "signalfd_siginfo", sizeof(signalfd_siginfo));
        CheckOffset(m, failures, "signalfd_siginfo", "ssi_signo", FieldOffset(ref sfsi, ref sfsi.ssi_signo));
        CheckOffset(m, failures, "signalfd_siginfo", "ssi_errno", FieldOffset(ref sfsi, ref sfsi.ssi_errno));
        CheckOffset(m, failures, "signalfd_siginfo", "ssi_code", FieldOffset(ref sfsi, ref sfsi.ssi_code));
        CheckOffset(m, failures, "signalfd_siginfo", "ssi_pid", FieldOffset(ref sfsi, ref sfsi.ssi_pid));
        CheckOffset(m, failures, "signalfd_siginfo", "ssi_uid", FieldOffset(ref sfsi, ref sfsi.ssi_uid));
        CheckOffset(m, failures, "signalfd_siginfo", "ssi_fd", FieldOffset(ref sfsi, ref sfsi.ssi_fd));
        CheckOffset(m, failures, "signalfd_siginfo", "ssi_status", FieldOffset(ref sfsi, ref sfsi.ssi_status));
        CheckOffset(m, failures, "signalfd_siginfo", "ssi_addr", FieldOffset(ref sfsi, ref sfsi.ssi_addr));
        CheckOffset(m, failures, "signalfd_siginfo", "ssi_syscall", FieldOffset(ref sfsi, ref sfsi.ssi_syscall));
        CheckOffset(m, failures, "signalfd_siginfo", "ssi_call_addr", FieldOffset(ref sfsi, ref sfsi.ssi_call_addr));
        CheckOffset(m, failures, "signalfd_siginfo", "ssi_arch", FieldOffset(ref sfsi, ref sfsi.ssi_arch));

        sigaltstack_t sast = default;
        CheckSize(m, failures, "sigaltstack", sizeof(sigaltstack_t));
        CheckOffset(m, failures, "sigaltstack", "ss_sp", (long)((byte*)&sast.ss_sp - (byte*)&sast));
        CheckOffset(m, failures, "sigaltstack", "ss_flags", FieldOffset(ref sast, ref sast.ss_flags));
        CheckOffset(m, failures, "sigaltstack", "ss_size", FieldOffset(ref sast, ref sast.ss_size));

        if (TestPlatform.IsX64)
        {
            CheckSize(m, failures, "sigcontext", sizeof(musl.x86_64.sigcontext));
            CheckSize(m, failures, "mcontext_t", sizeof(musl.x86_64.mcontext_t));
            musl.x86_64.ucontext uc64 = default;
            CheckSize(m, failures, "ucontext_t", sizeof(musl.x86_64.ucontext_t));
            CheckOffset(m, failures, "ucontext_t", "uc_mcontext", FieldOffset(ref uc64, ref uc64.uc_mcontext));
        }
        else if (TestPlatform.IsArm64)
        {
            musl.aarch64.sigcontext scArm = default;
            CheckSize(m, failures, "sigcontext", sizeof(musl.aarch64.sigcontext));
            CheckOffset(m, failures, "sigcontext", "__reserved", FieldOffset(ref scArm, ref scArm.__reserved[0]));
            CheckSize(m, failures, "mcontext_t", sizeof(musl.aarch64.mcontext_t));
            musl.aarch64.ucontext ucArm = default;
            CheckSize(m, failures, "ucontext_t", sizeof(musl.aarch64.ucontext_t));
            CheckOffset(m, failures, "ucontext_t", "uc_mcontext", FieldOffset(ref ucArm, ref ucArm.uc_mcontext));
            CheckSize(m, failures, "fpregset_t", sizeof(musl.aarch64.fpregset_t));
            musl.aarch64.fpsimd_context fpArm = default;
            CheckSize(m, failures, "fpsimd_context", sizeof(musl.aarch64.fpsimd_context));
            CheckOffset(m, failures, "fpsimd_context", "vregs", FieldOffset(ref fpArm, ref fpArm.vregs));
        }

        CheckSize(m, failures, "fd_set", sizeof(fd_set));
        CheckSize(m, failures, "ipc_perm", sizeof(ipc_perm));
        CheckSize(m, failures, "shmid_ds", sizeof(shmid_ds));

        if (TestPlatform.IsX64)
        {
            musl.x86_64.semid_ds sem = default;
            CheckSize(m, failures, "semid_ds", sizeof(musl.x86_64.semid_ds));
            CheckOffset(m, failures, "semid_ds", "sem_perm", FieldOffset(ref sem, ref sem.sem_perm));
            CheckOffset(m, failures, "semid_ds", "sem_otime", FieldOffset(ref sem, ref sem.sem_otime));
            CheckOffset(m, failures, "semid_ds", "sem_ctime", FieldOffset(ref sem, ref sem.sem_ctime));
            CheckOffset(m, failures, "semid_ds", "sem_nsems", FieldOffset(ref sem, ref sem.sem_nsems));
        }
        else if (TestPlatform.IsArm64)
        {
            musl.aarch64.semid_ds sem = default;
            CheckSize(m, failures, "semid_ds", sizeof(musl.aarch64.semid_ds));
            CheckOffset(m, failures, "semid_ds", "sem_perm", FieldOffset(ref sem, ref sem.sem_perm));
            CheckOffset(m, failures, "semid_ds", "sem_otime", FieldOffset(ref sem, ref sem.sem_otime));
            CheckOffset(m, failures, "semid_ds", "sem_ctime", FieldOffset(ref sem, ref sem.sem_ctime));
            CheckOffset(m, failures, "semid_ds", "sem_nsems", FieldOffset(ref sem, ref sem.sem_nsems));
        }

        Assert.AreEqual(0, failures.Count, $"ABI mismatches on {RuntimeInformation.OSArchitecture}:\n{string.Join('\n', failures)}");
    }

    [TestMethod]
    public void VerifyConstantsAgainstHeaders()
    {
        var m = GetNativeMetrics();
        var failures = new List<string>();

        if (TestPlatform.IsX64)
        {
            CheckConst(m, failures, "O_DIRECT", musl.x86_64.O_DIRECT);
            CheckConst(m, failures, "O_DIRECTORY", musl.x86_64.O_DIRECTORY);
            CheckConst(m, failures, "O_LARGEFILE", musl.x86_64.O_LARGEFILE);
            CheckConst(m, failures, "O_NOFOLLOW", musl.x86_64.O_NOFOLLOW);
            CheckConst(m, failures, "O_TMPFILE", musl.x86_64.O_TMPFILE);
            CheckConst(m, failures, "SYS_getpid", musl.x86_64.SYS_getpid);
            CheckConst(m, failures, "SYS_gettid", musl.x86_64.SYS_gettid);
            CheckConst(m, failures, "SYS_tgkill", musl.x86_64.SYS_tgkill);
            CheckConst(m, failures, "SYS_openat", musl.x86_64.SYS_openat);
            CheckConst(m, failures, "SYS_read", musl.x86_64.SYS_read);
            CheckConst(m, failures, "SYS_write", musl.x86_64.SYS_write);
            CheckConst(m, failures, "SYS_close", musl.x86_64.SYS_close);
            CheckConst(m, failures, "SYS_epoll_ctl", musl.x86_64.SYS_epoll_ctl);
            CheckConst(m, failures, "SIGSTKSZ", musl.x86_64.SIGSTKSZ);
        }
        else if (TestPlatform.IsArm64)
        {
            CheckConst(m, failures, "O_DIRECT", musl.aarch64.O_DIRECT);
            CheckConst(m, failures, "O_DIRECTORY", musl.aarch64.O_DIRECTORY);
            CheckConst(m, failures, "O_LARGEFILE", musl.aarch64.O_LARGEFILE);
            CheckConst(m, failures, "O_NOFOLLOW", musl.aarch64.O_NOFOLLOW);
            CheckConst(m, failures, "O_TMPFILE", musl.aarch64.O_TMPFILE);
            CheckConst(m, failures, "SYS_getpid", musl.aarch64.SYS_getpid);
            CheckConst(m, failures, "SYS_gettid", musl.aarch64.SYS_gettid);
            CheckConst(m, failures, "SYS_tgkill", musl.aarch64.SYS_tgkill);
            CheckConst(m, failures, "SYS_openat", musl.aarch64.SYS_openat);
            CheckConst(m, failures, "SYS_read", musl.aarch64.SYS_read);
            CheckConst(m, failures, "SYS_write", musl.aarch64.SYS_write);
            CheckConst(m, failures, "SYS_close", musl.aarch64.SYS_close);
            CheckConst(m, failures, "SYS_epoll_ctl", musl.aarch64.SYS_epoll_ctl);
            CheckConst(m, failures, "SIGSTKSZ", musl.aarch64.SIGSTKSZ);
        }

        CheckConst(m, failures, "O_CLOEXEC", O_CLOEXEC);
        CheckConst(m, failures, "O_NONBLOCK", O_NONBLOCK);
        CheckConst(m, failures, "O_CREAT", O_CREAT);
        CheckConst(m, failures, "O_EXCL", O_EXCL);
        CheckConst(m, failures, "O_TRUNC", O_TRUNC);
        CheckConst(m, failures, "O_APPEND", O_APPEND);
        CheckConst(m, failures, "AT_FDCWD", AT_FDCWD);
        CheckConst(m, failures, "FD_CLOEXEC", FD_CLOEXEC);
        CheckConst(m, failures, "AT_SYMLINK_NOFOLLOW", AT_SYMLINK_NOFOLLOW);
        CheckConst(m, failures, "AT_REMOVEDIR", AT_REMOVEDIR);
        CheckConst(m, failures, "EPOLLIN", EPOLLIN);
        CheckConst(m, failures, "EPOLLOUT", EPOLLOUT);
        CheckConst(m, failures, "EPOLLERR", EPOLLERR);
        CheckConst(m, failures, "EPOLLHUP", EPOLLHUP);
        CheckConst(m, failures, "EPOLLET", EPOLLET);
        CheckConst(m, failures, "EPOLL_CTL_ADD", EPOLL_CTL_ADD);
        CheckConst(m, failures, "EPOLL_CTL_DEL", EPOLL_CTL_DEL);
        CheckConst(m, failures, "EPOLL_CTL_MOD", EPOLL_CTL_MOD);
        CheckConst(m, failures, "EPOLL_CLOEXEC", EPOLL_CLOEXEC);
        CheckConst(m, failures, "EPOLL_NONBLOCK", EPOLL_NONBLOCK);
        CheckConst(m, failures, "POLLIN", POLLIN);
        CheckConst(m, failures, "POLLOUT", POLLOUT);
        CheckConst(m, failures, "POLLERR", POLLERR);
        CheckConst(m, failures, "POLLHUP", POLLHUP);
        CheckConst(m, failures, "CLOCK_REALTIME", CLOCK_REALTIME);
        CheckConst(m, failures, "CLOCK_MONOTONIC", CLOCK_MONOTONIC);
        CheckConst(m, failures, "CLOCK_BOOTTIME", CLOCK_BOOTTIME);
        CheckConst(m, failures, "TIMER_ABSTIME", TIMER_ABSTIME);
        CheckConst(m, failures, "_SC_PAGESIZE", _SC_PAGESIZE);
        CheckConst(m, failures, "_SC_NPROCESSORS_ONLN", _SC_NPROCESSORS_ONLN);
        CheckConst(m, failures, "_SC_OPEN_MAX", _SC_OPEN_MAX);
        CheckConst(m, failures, "_SC_CLK_TCK", _SC_CLK_TCK);
        CheckConst(m, failures, "SIGUSR1", SIGUSR1);
        CheckConst(m, failures, "SIGUSR2", SIGUSR2);
        CheckConst(m, failures, "SIGTERM", SIGTERM);
        CheckConst(m, failures, "SIGCHLD", SIGCHLD);
        CheckConst(m, failures, "SIG_BLOCK", SIG_BLOCK);
        CheckConst(m, failures, "SIG_UNBLOCK", SIG_UNBLOCK);
        CheckConst(m, failures, "SIG_SETMASK", SIG_SETMASK);
        CheckConst(m, failures, "PROT_READ", PROT_READ);
        CheckConst(m, failures, "PROT_WRITE", PROT_WRITE);
        CheckConst(m, failures, "MAP_PRIVATE", MAP_PRIVATE);
        CheckConst(m, failures, "MAP_SHARED", MAP_SHARED);
        CheckConst(m, failures, "MAP_ANONYMOUS", MAP_ANONYMOUS);
        CheckConst(m, failures, "MADV_DONTNEED", MADV_DONTNEED);
        CheckConst(m, failures, "MFD_CLOEXEC", MFD_CLOEXEC);
        CheckConst(m, failures, "AF_UNIX", AF_UNIX);
        CheckConst(m, failures, "SOCK_STREAM", SOCK_STREAM);
        CheckConst(m, failures, "SOCK_DGRAM", SOCK_DGRAM);
        CheckConst(m, failures, "SOCK_NONBLOCK", SOCK_NONBLOCK);
        CheckConst(m, failures, "SOCK_CLOEXEC", SOCK_CLOEXEC);
        CheckConst(m, failures, "SOL_SOCKET", SOL_SOCKET);
        CheckConst(m, failures, "SO_REUSEADDR", SO_REUSEADDR);
        CheckConst(m, failures, "SO_RCVBUF", SO_RCVBUF);
        CheckConst(m, failures, "EFD_CLOEXEC", EFD_CLOEXEC);
        CheckConst(m, failures, "EFD_NONBLOCK", EFD_NONBLOCK);
        CheckConst(m, failures, "EFD_SEMAPHORE", EFD_SEMAPHORE);
        CheckConst(m, failures, "TFD_CLOEXEC", TFD_CLOEXEC);
        CheckConst(m, failures, "TFD_NONBLOCK", TFD_NONBLOCK);
        CheckConst(m, failures, "SFD_CLOEXEC", SFD_CLOEXEC);
        CheckConst(m, failures, "SFD_NONBLOCK", SFD_NONBLOCK);
        CheckConst(m, failures, "ENOENT", ENOENT);
        CheckConst(m, failures, "EEXIST", EEXIST);
        CheckConst(m, failures, "EBADF", EBADF);
        CheckConst(m, failures, "EINVAL", EINVAL);
        CheckConst(m, failures, "ENOTDIR", ENOTDIR);
        CheckConst(m, failures, "EAGAIN", EAGAIN);
        CheckConst(m, failures, "EPIPE", EPIPE);
        CheckConst(m, failures, "PR_SET_NAME", PR_SET_NAME);
        CheckConst(m, failures, "PR_GET_NAME", PR_GET_NAME);
        CheckConst(m, failures, "PR_GET_DUMPABLE", PR_GET_DUMPABLE);
        CheckConst(m, failures, "RLIMIT_NOFILE", RLIMIT_NOFILE);
        CheckConst(m, failures, "RUSAGE_SELF", RUSAGE_SELF);

        Assert.AreEqual(0, failures.Count, $"Constant mismatches on {RuntimeInformation.OSArchitecture}:\n{string.Join('\n', failures)}");
    }

    [TestMethod]
    public void VerifyCriticalPInvokeSignatures()
    {
        TestPlatform.RequireMusl();

        var muslType = typeof(musl);

        // 1. signal / bsd_signal / sigset must take (int, delegate*unmanaged[Cdecl]<int, void>) and return that handler pointer type.
        foreach (var name in new[] { "signal", "bsd_signal", "sigset" })
        {
            var method = muslType.GetMethod(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            Assert.IsNotNull(method, $"Missing method musl.{name}");
            var parameters = method.GetParameters();
            Assert.AreEqual(2, parameters.Length, $"musl.{name} should have 2 parameters");
            Assert.AreEqual(typeof(int), parameters[0].ParameterType, $"musl.{name} param 0 must be int");
            Assert.IsTrue(parameters[1].ParameterType.IsUnmanagedFunctionPointer, $"musl.{name} param 1 must be an unmanaged function pointer");
            Assert.AreEqual(1, parameters[1].ParameterType.GetFunctionPointerParameterTypes().Length, $"musl.{name} handler must take 1 arg");
            Assert.IsTrue(method.ReturnType.IsUnmanagedFunctionPointer, $"musl.{name} return type must be an unmanaged function pointer");
            Assert.AreEqual(1, method.ReturnType.GetFunctionPointerParameterTypes().Length, $"musl.{name} return handler must take 1 arg");
        }

        // 2. Unsized C array parameters (e.g., getgroups's gid_t list[], execve's char *const argv[]) must be plain pointers, NOT byref pointers.
        var getgroupsMethod = muslType.GetMethod("getgroups", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        Assert.IsNotNull(getgroupsMethod);
        var getgroupsParams = getgroupsMethod.GetParameters();
        Assert.AreEqual(2, getgroupsParams.Length);
        Assert.IsFalse(getgroupsParams[1].ParameterType.IsByRef, "getgroups list parameter must not be byref");
        Assert.AreEqual(typeof(gid_t*), getgroupsParams[1].ParameterType);

        var execveMethods = muslType.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(m => m.Name == "execve").ToArray();
        Assert.IsTrue(execveMethods.Length >= 1);
        foreach (var m in execveMethods)
        {
            var ps = m.GetParameters();
            Assert.AreEqual(3, ps.Length);
            Assert.IsFalse(ps[1].ParameterType.IsByRef, "execve argv must not be byref");
            Assert.IsFalse(ps[2].ParameterType.IsByRef, "execve envp must not be byref");
            Assert.AreEqual(typeof(byte**), ps[1].ParameterType);
            Assert.AreEqual(typeof(byte**), ps[2].ParameterType);
        }

        // 3. Fixed-size C array parameters (pipe, pipe2, socketpair, futimens) must be passed by ref/in (pointer in C ABI), NOT by value.
        var pipeMethod = muslType.GetMethod("pipe", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        Assert.IsNotNull(pipeMethod);
        Assert.IsTrue(pipeMethod.GetParameters()[0].ParameterType.IsByRef, "pipe must take FixedArray2<int> by ref");

        var pipe2Method = muslType.GetMethod("pipe2", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        Assert.IsNotNull(pipe2Method);
        Assert.IsTrue(pipe2Method.GetParameters()[0].ParameterType.IsByRef, "pipe2 must take FixedArray2<int> by ref");

        var socketpairMethod = muslType.GetMethod("socketpair", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        Assert.IsNotNull(socketpairMethod);
        Assert.IsTrue(socketpairMethod.GetParameters()[3].ParameterType.IsByRef, "socketpair must take FixedArray2<int> by ref");

        var futimensMethod = muslType.GetMethod("futimens", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        Assert.IsNotNull(futimensMethod);
        Assert.IsTrue(futimensMethod.GetParameters()[1].ParameterType.IsByRef, "futimens must take FixedArray2<timespec> by in/ref");
    }
}

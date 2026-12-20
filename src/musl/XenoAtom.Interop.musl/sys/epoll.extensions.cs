// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop;

[SuppressMessage("ReSharper", "InconsistentNaming")]
static unsafe partial class musl
{
    /// <summary>
    /// Cross-platform epoll_event structure.
    /// </summary>
    /// <remarks>
    /// On x86_64 Linux, the native <see cref="x86_64.epoll_event"/> is packed (12 bytes),
    /// whereas on aarch64 Linux, <see cref="aarch64.epoll_event"/> is naturally aligned (16 bytes).
    /// The cross-platform <see cref="epoll_ctl"/>, <see cref="epoll_wait"/>, and <see cref="epoll_pwait"/>
    /// methods dispatch to the architecture-specific native bindings.
    /// </remarks>
    public partial struct epoll_event
    {
        public uint events;

        public musl.epoll_data_t data;
    }

    /// <summary>
    /// Control interface for an epoll file descriptor.
    /// </summary>
    public static int epoll_ctl(int epfd, int op, int fd, ref musl.epoll_event @event)
    {
        switch (RuntimeInformation.OSArchitecture)
        {
            case Architecture.X64:
            {
                if (Unsafe.IsNullRef(ref @event))
                {
                    return musl.x86_64.epoll_ctl(epfd, op, fd, ref Unsafe.NullRef<musl.x86_64.epoll_event>());
                }

                musl.x86_64.epoll_event localEvent = new()
                {
                    events = @event.events,
                    data = @event.data,
                };
                return musl.x86_64.epoll_ctl(epfd, op, fd, ref localEvent);
            }
            case Architecture.Arm64:
            {
                return musl.aarch64.epoll_ctl(epfd, op, fd, ref Unsafe.As<musl.epoll_event, musl.aarch64.epoll_event>(ref @event));
            }
            default:
                throw new PlatformNotSupportedException();
        }
    }

    /// <summary>
    /// Wait for an I/O event on an epoll file descriptor.
    /// </summary>
    public static int epoll_wait(int epfd, ref musl.epoll_event events, int maxevents, int timeout)
    {
        switch (RuntimeInformation.OSArchitecture)
        {
            case Architecture.X64:
            {
                const int MaxEpollEventsX64 = int.MaxValue / 12; // sizeof(musl.x86_64.epoll_event) == 12
                if (maxevents <= 0 || maxevents > MaxEpollEventsX64 || Unsafe.IsNullRef(ref events))
                {
                    return musl.x86_64.epoll_wait(epfd, ref Unsafe.NullRef<musl.x86_64.epoll_event>(), maxevents, timeout);
                }

                const int StackAllocThreshold = 64;
                if (maxevents <= StackAllocThreshold)
                {
                    musl.x86_64.epoll_event* stackBuf = stackalloc musl.x86_64.epoll_event[maxevents];
                    var count = musl.x86_64.epoll_wait(epfd, ref stackBuf[0], maxevents, timeout);
                    CopyEpollEvents(stackBuf, ref events, count);
                    return count;
                }

                var heapBuf = (musl.x86_64.epoll_event*)NativeMemory.Alloc((nuint)maxevents, (nuint)sizeof(musl.x86_64.epoll_event));
                try
                {
                    var count = musl.x86_64.epoll_wait(epfd, ref heapBuf[0], maxevents, timeout);
                    CopyEpollEvents(heapBuf, ref events, count);
                    return count;
                }
                finally
                {
                    NativeMemory.Free(heapBuf);
                }
            }
            case Architecture.Arm64:
            {
                return musl.aarch64.epoll_wait(epfd, ref Unsafe.As<musl.epoll_event, musl.aarch64.epoll_event>(ref events), maxevents, timeout);
            }
            default:
                throw new PlatformNotSupportedException();
        }
    }

    /// <summary>
    /// Wait for an I/O event on an epoll file descriptor with an optional signal mask.
    /// </summary>
    public static int epoll_pwait(int epfd, ref musl.epoll_event events, int maxevents, int timeout, ref musl.sigset_t sigmask)
    {
        switch (RuntimeInformation.OSArchitecture)
        {
            case Architecture.X64:
            {
                const int MaxEpollEventsX64 = int.MaxValue / 12; // sizeof(musl.x86_64.epoll_event) == 12
                if (maxevents <= 0 || maxevents > MaxEpollEventsX64 || Unsafe.IsNullRef(ref events))
                {
                    return musl.x86_64.epoll_pwait(epfd, ref Unsafe.NullRef<musl.x86_64.epoll_event>(), maxevents, timeout, ref sigmask);
                }

                const int StackAllocThreshold = 64;
                if (maxevents <= StackAllocThreshold)
                {
                    musl.x86_64.epoll_event* stackBuf = stackalloc musl.x86_64.epoll_event[maxevents];
                    var count = musl.x86_64.epoll_pwait(epfd, ref stackBuf[0], maxevents, timeout, ref sigmask);
                    CopyEpollEvents(stackBuf, ref events, count);
                    return count;
                }

                var heapBuf = (musl.x86_64.epoll_event*)NativeMemory.Alloc((nuint)maxevents, (nuint)sizeof(musl.x86_64.epoll_event));
                try
                {
                    var count = musl.x86_64.epoll_pwait(epfd, ref heapBuf[0], maxevents, timeout, ref sigmask);
                    CopyEpollEvents(heapBuf, ref events, count);
                    return count;
                }
                finally
                {
                    NativeMemory.Free(heapBuf);
                }
            }
            case Architecture.Arm64:
            {
                return musl.aarch64.epoll_pwait(epfd, ref Unsafe.As<musl.epoll_event, musl.aarch64.epoll_event>(ref events), maxevents, timeout, ref sigmask);
            }
            default:
                throw new PlatformNotSupportedException();
        }
    }

    private static void CopyEpollEvents(musl.x86_64.epoll_event* src, ref musl.epoll_event dst, int count)
    {
        for (int i = 0; i < count; i++)
        {
            ref var target = ref Unsafe.Add(ref dst, i);
            target.events = src[i].events;
            target.data = src[i].data;
        }
    }
}

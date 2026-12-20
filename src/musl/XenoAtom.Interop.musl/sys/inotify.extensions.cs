// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace XenoAtom.Interop;

[SuppressMessage("ReSharper", "InconsistentNaming")]
static unsafe partial class musl
{
    partial struct inotify_event
    {
        /// <summary>
        /// Gets a reference to the first byte of the optional null-terminated filename
        /// trailing this <see cref="inotify_event"/> header.
        /// </summary>
        [UnscopedRef]
        public ref byte name => ref Unsafe.As<inotify_event, byte>(ref Unsafe.Add(ref this, 1));
    }
}

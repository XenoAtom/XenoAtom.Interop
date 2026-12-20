// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop;

/// <summary>
/// This class is a C# representation of the libgbm library.
/// </summary>
[SuppressMessage("ReSharper", "InconsistentNaming")]
public static unsafe partial class libgbm
{
    private const DllImportSearchPath DefaultDllImportSearchPath = DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.UserDirectories | DllImportSearchPath.UseDllDirectoryForDependencies;

    /// <summary>
    /// Set the resolver for the libgbm native library.
    /// </summary>
    static libgbm()
    {
        NativeLibrary.SetDllImportResolver(typeof(libgbm).Assembly, (libraryName, methodName, searchPath) =>
        {
            if (libraryName == LibraryName)
            {
                var ptr = IntPtr.Zero;
                var resolver = LibgbmDllImporterResolver;
                if (resolver != null)
                {
                    ptr = resolver(libraryName, methodName, searchPath);
                }

                if (ptr != IntPtr.Zero)
                {
                    return ptr;
                }

                {
                    if (NativeLibrary.TryLoad(LibraryNameUnix, typeof(libgbm).Assembly, DefaultDllImportSearchPath, out ptr) ||
                        NativeLibrary.TryLoad(LibraryNameUnixAlternative, typeof(libgbm).Assembly, DefaultDllImportSearchPath, out ptr))
                    {
                        return ptr;
                    }
                }
            }
            return IntPtr.Zero;
        });
    }

    /// <summary>
    /// Gets or sets a custom <see cref="DllImportResolver"/> for loading the native libgbm library.
    /// </summary>
    public static System.Runtime.InteropServices.DllImportResolver? LibgbmDllImporterResolver { get; set; }

    /// <summary>
    /// Backwards-compatible alias for <see cref="LibgbmDllImporterResolver"/>.
    /// </summary>
    [Obsolete("Use LibgbmDllImporterResolver instead.")]
    public static System.Runtime.InteropServices.DllImportResolver? LibdrmDllImporterResolver
    {
        get => LibgbmDllImporterResolver;
        set => LibgbmDllImporterResolver = value;
    }

    private const string LibraryName = "libgbm";
    private const string LibraryNameUnix = "libgbm.so.1";
    private const string LibraryNameUnixAlternative = "libgbm.so";
}
// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace XenoAtom.Interop;

/// <summary>
/// This class is a C# representation of the libdrm library.
/// </summary>
[SuppressMessage("ReSharper", "InconsistentNaming")]
unsafe partial class libdrm
{
    private static string? ConvertToManagedAndFree(byte* ptr)
    {
        if (ptr == null)
        {
            return null;
        }

        try
        {
            return Utf8CustomMarshaller.ConvertToManaged(ptr);
        }
        finally
        {
            drmFree(ptr);
        }
    }

    public static string? drmGetFormatModifierVendor(ulong modifier)
        => ConvertToManagedAndFree(drmGetFormatModifierVendor_(modifier));

    public static string? drmGetFormatModifierName(ulong modifier)
        => ConvertToManagedAndFree(drmGetFormatModifierName_(modifier));

    public static string? drmGetFormatName(uint format)
        => ConvertToManagedAndFree(drmGetFormatName_(format));

    public static string? drmGetDeviceNameFromFd(int fd)
        => ConvertToManagedAndFree(drmGetDeviceNameFromFd_(fd));

    /// <summary>
    /// Improved version of drmGetDeviceNameFromFd which attributes for any type of
    /// device/node - card or renderD.
    /// </summary>
    public static string? drmGetDeviceNameFromFd2(int fd)
        => ConvertToManagedAndFree(drmGetDeviceNameFromFd2_(fd));

    public static string? drmGetPrimaryDeviceNameFromFd(int fd)
        => ConvertToManagedAndFree(drmGetPrimaryDeviceNameFromFd_(fd));

    public static string? drmGetRenderDeviceNameFromFd(int fd)
        => ConvertToManagedAndFree(drmGetRenderDeviceNameFromFd_(fd));

    public partial struct drmServerInfo
    {
        public delegate* unmanaged[Cdecl]<byte*, nint> debug_print; // void (*debug_print)(const char *format, ...);

        public delegate* unmanaged[Cdecl]<byte*, int> load_module;

        public delegate* unmanaged[Cdecl]<uint*, uint*, void> get_perms;
    }

    [global::System.Runtime.InteropServices.LibraryImport(LibraryName, EntryPoint = "drmSetServerInfo")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    public static partial void drmSetServerInfo(drmServerInfo* info);


    partial struct drmVersion
    {
        public string Name
        {
            get
            {
                fixed (drmVersion* pThis = &this)
                {
                    return pThis->name == null || name_len <= 0
                        ? string.Empty
                        : Utf8CustomMarshaller.ConvertToManaged(pThis->name, name_len) ?? string.Empty;
                }
            }
        }

        public string Date
        {
            get
            {
                fixed (drmVersion* pThis = &this)
                {
                    return pThis->date == null || date_len <= 0
                        ? string.Empty
                        : Utf8CustomMarshaller.ConvertToManaged(pThis->date, date_len) ?? string.Empty;
                }
            }
        }

        public string Desc
        {
            get
            {
                fixed (drmVersion* pThis = &this)
                {
                    return pThis->desc == null || desc_len <= 0
                        ? string.Empty
                        : Utf8CustomMarshaller.ConvertToManaged(pThis->desc, desc_len) ?? string.Empty;
                }
            }
        }
    }
}
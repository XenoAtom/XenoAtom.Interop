// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;

namespace XenoAtom.Interop;

/// <summary>
/// Custom marshaller used for marshalling a borrowed native-endian UTF-16 string returned from SQLite without freeing it.
/// </summary>
[CustomMarshaller(typeof(string), MarshalMode.ManagedToUnmanagedOut, typeof(Utf16CustomMarshaller))]
internal static unsafe class Utf16CustomMarshaller
{
    /// <summary>Converts an unmanaged null-terminated native-endian UTF-16 string to a managed string.</summary>
    /// <param name="unmanaged">The unmanaged UTF-16 string to convert.</param>
    /// <returns>A managed string, or <see langword="null"/> if <paramref name="unmanaged"/> is null.</returns>
    public static string? ConvertToManaged(ushort* unmanaged)
    {
        if (unmanaged == null)
        {
            return null;
        }

        return Marshal.PtrToStringUni((nint)unmanaged);
    }
}

/// <summary>
/// Custom marshaller used for marshalling a borrowed UTF-16LE string returned from SQLite without freeing it.
/// </summary>
[CustomMarshaller(typeof(string), MarshalMode.ManagedToUnmanagedOut, typeof(Utf16LeCustomMarshaller))]
internal static unsafe class Utf16LeCustomMarshaller
{
    /// <summary>Converts an unmanaged null-terminated UTF-16LE string to a managed string.</summary>
    /// <param name="unmanaged">The unmanaged UTF-16LE string to convert.</param>
    /// <returns>A managed string, or <see langword="null"/> if <paramref name="unmanaged"/> is null.</returns>
    public static string? ConvertToManaged(ushort* unmanaged)
    {
        if (unmanaged == null)
        {
            return null;
        }

        if (BitConverter.IsLittleEndian)
        {
            return Marshal.PtrToStringUni((nint)unmanaged);
        }

        var span = MemoryMarshal.CreateReadOnlySpanFromNullTerminated((char*)unmanaged);
        return Encoding.Unicode.GetString(MemoryMarshal.AsBytes(span));
    }
}

/// <summary>
/// Custom marshaller used for marshalling a borrowed UTF-16BE string returned from SQLite without freeing it.
/// </summary>
[CustomMarshaller(typeof(string), MarshalMode.ManagedToUnmanagedOut, typeof(Utf16BeCustomMarshaller))]
internal static unsafe class Utf16BeCustomMarshaller
{
    /// <summary>Converts an unmanaged null-terminated UTF-16BE string to a managed string.</summary>
    /// <param name="unmanaged">The unmanaged UTF-16BE string to convert.</param>
    /// <returns>A managed string, or <see langword="null"/> if <paramref name="unmanaged"/> is null.</returns>
    public static string? ConvertToManaged(ushort* unmanaged)
    {
        if (unmanaged == null)
        {
            return null;
        }

        if (!BitConverter.IsLittleEndian)
        {
            return Marshal.PtrToStringUni((nint)unmanaged);
        }

        var span = MemoryMarshal.CreateReadOnlySpanFromNullTerminated((char*)unmanaged);
        return Encoding.BigEndianUnicode.GetString(MemoryMarshal.AsBytes(span));
    }
}

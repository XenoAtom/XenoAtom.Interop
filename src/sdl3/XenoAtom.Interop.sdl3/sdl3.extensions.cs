// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace XenoAtom.Interop;

// An unused function must cost nothing in a NativeAOT program: this class has no static constructor and no static field.
static unsafe partial class sdl3
{
    /// <summary>
    /// The name of the native library. .NET finds the file of the system from it: SDL3.dll, libSDL3.dylib or libSDL3.so.
    /// </summary>
    private const string LibraryName = "SDL3";

    /// <summary>
    /// Creates a process with its standard input and output in pipes, or without.
    /// </summary>
    /// <param name="args">The path of the program, and its arguments.</param>
    /// <param name="pipe_stdio">true to create pipes to the standard input of the process and from its standard output.</param>
    /// <returns>The process, or a null handle on failure; call <see cref="SDL_GetError"/> for more information.</returns>
    public static SDL_Process SDL_CreateProcess(ReadOnlySpan<string> args, bool pipe_stdio)
    {
        // SDL needs a null pointer after the last argument
        var pointers = (byte**)NativeMemory.AllocZeroed((nuint)args.Length + 1, (nuint)sizeof(byte*));
        try
        {
            for (var i = 0; i < args.Length; i++)
            {
                pointers[i] = Utf8CustomMarshaller.ConvertToUnmanaged(args[i]);
            }
            return SDL_CreateProcess(pointers, pipe_stdio);
        }
        finally
        {
            for (var i = 0; i < args.Length; i++)
            {
                Utf8CustomMarshaller.UserFree(pointers[i]);
            }
            NativeMemory.Free(pointers);
        }
    }

    /// <summary>
    /// Creates a thread, as the macro of C does.
    /// </summary>
    /// <param name="fn">The function of the thread.</param>
    /// <param name="name">The name of the thread.</param>
    /// <param name="data">A pointer for <paramref name="fn"/>.</param>
    /// <returns>The thread, or a null handle on failure; call <see cref="SDL_GetError"/> for more information.</returns>
    public static SDL_Thread SDL_CreateThread(SDL_ThreadFunction fn, byte* name, void* data) => SDL_CreateThreadRuntime(fn, name, data, default, default);

    /// <inheritdoc cref="SDL_CreateThread(SDL_ThreadFunction, byte*, void*)" />
    public static SDL_Thread SDL_CreateThread(SDL_ThreadFunction fn, ReadOnlyMemoryUtf8 name, void* data) => SDL_CreateThreadRuntime(fn, name, data, default, default);

    /// <inheritdoc cref="SDL_CreateThread(SDL_ThreadFunction, byte*, void*)" />
    public static SDL_Thread SDL_CreateThread(SDL_ThreadFunction fn, ReadOnlySpan<char> name, void* data) => SDL_CreateThreadRuntime(fn, name, data, default, default);

    /// <summary>
    /// Creates a thread with the properties <c>SDL_PROP_THREAD_CREATE_*</c>, as the macro of C does.
    /// </summary>
    /// <param name="props">The properties.</param>
    /// <returns>The thread, or a null handle on failure; call <see cref="SDL_GetError"/> for more information.</returns>
    public static SDL_Thread SDL_CreateThreadWithProperties(SDL_PropertiesID props) => SDL_CreateThreadWithPropertiesRuntime(props, default, default);

    /// <summary>
    /// Copies an array that SDL allocated for the caller, and frees it.
    /// </summary>
    private static T[]? ToArrayAndFree<T>(T* items, int count) where T : unmanaged
    {
        var array = items == null ? null : new ReadOnlySpan<T>(items, count).ToArray();
        SDL_free(items);
        return array;
    }

    /// <summary>
    /// Copies an array of pointers that SDL allocated for the caller, and frees it, but not what the pointers are for.
    /// </summary>
    private static T*[]? ToArrayAndFree<T>(T** items, int count) where T : unmanaged
    {
        if (items == null)
        {
            return null;
        }

        var array = new T*[count];
        for (var i = 0; i < array.Length; i++)
        {
            array[i] = items[i];
        }
        SDL_free(items);
        return array;
    }

    /// <summary>
    /// Copies the values of an array of pointers that SDL allocated for the caller together with the values, and frees it.
    /// </summary>
    private static T[]? ToValuesAndFree<T>(T** items, int count) where T : unmanaged
    {
        if (items == null)
        {
            return null;
        }

        var array = new T[count];
        for (var i = 0; i < array.Length; i++)
        {
            array[i] = *items[i];
        }
        SDL_free(items);
        return array;
    }

    /// <summary>
    /// Converts an array of texts that SDL allocated for the caller together with the texts, and frees it.
    /// </summary>
    private static string[]? ToStringsAndFree(byte** items, int count)
    {
        if (items == null)
        {
            return null;
        }

        var array = new string[count];
        for (var i = 0; i < array.Length; i++)
        {
            array[i] = Utf8CustomMarshaller.ConvertToManaged(items[i])!;
        }
        SDL_free(items);
        return array;
    }
}

/// <summary>
/// Passes the pointer of a text in UTF-8, without a copy.
/// </summary>
[CustomMarshaller(typeof(ReadOnlyMemoryUtf8), MarshalMode.ManagedToUnmanagedIn, typeof(ReadOnlyMemoryUtf8Marshaller))]
internal static unsafe class ReadOnlyMemoryUtf8Marshaller
{
    public static byte* ConvertToUnmanaged(ReadOnlyMemoryUtf8 managed) => managed.Buffer;
}

/// <summary>
/// Converts a text that SDL allocated for the caller, and frees it.
/// </summary>
[CustomMarshaller(typeof(string), MarshalMode.ManagedToUnmanagedOut, typeof(OwnedUtf8Marshaller))]
internal static unsafe class OwnedUtf8Marshaller
{
    public static string? ConvertToManaged(byte* unmanaged) => Utf8CustomMarshaller.ConvertToManaged(unmanaged);

    public static void Free(byte* unmanaged) => sdl3.SDL_free(unmanaged);
}

/// <summary>
/// 64 bits with the alignment of a pointer: on Windows x86, SDL aligns its structures to 4 bytes.
/// </summary>
[StructLayout(LayoutKind.Explicit)]
internal struct PackedInt64
{
    [FieldOffset(0)]
    private nint _alignment;

    [FieldOffset(0)]
    private uint _low;

    [FieldOffset(4)]
    private uint _high;
}

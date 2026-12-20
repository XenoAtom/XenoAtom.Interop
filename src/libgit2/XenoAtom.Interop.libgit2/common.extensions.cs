// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop;

[SuppressMessage("ReSharper", "InconsistentNaming")]
static unsafe partial class libgit2
{
    /// <summary>
    /// Query a global libgit2 option taking a <c>size_t*</c> output parameter
    /// (<see cref="GIT_OPT_GET_MWINDOW_SIZE"/>, <see cref="GIT_OPT_GET_MWINDOW_MAPPED_LIMIT"/>,
    /// <see cref="GIT_OPT_GET_PACK_MAX_OBJECTS"/>, <see cref="GIT_OPT_GET_MWINDOW_FILE_LIMIT"/>,
    /// or <see cref="GIT_OPT_GET_PACK_MAX_OBJECT_SIZE"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, out nuint value)
    {
        switch (option)
        {
            case GIT_OPT_GET_MWINDOW_SIZE:
            case GIT_OPT_GET_MWINDOW_MAPPED_LIMIT:
            case GIT_OPT_GET_PACK_MAX_OBJECTS:
            case GIT_OPT_GET_MWINDOW_FILE_LIMIT:
            case GIT_OPT_GET_PACK_MAX_OBJECT_SIZE:
                return git_libgit2_opts_out_nuint(option, out value);
            default:
                throw new ArgumentException($"Option {option} does not accept an out nuint (size_t*) parameter.", nameof(option));
        }
    }

    /// <summary>
    /// Set a global libgit2 option taking a <c>size_t</c> value
    /// (<see cref="GIT_OPT_SET_MWINDOW_SIZE"/>, <see cref="GIT_OPT_SET_MWINDOW_MAPPED_LIMIT"/>,
    /// <see cref="GIT_OPT_SET_PACK_MAX_OBJECTS"/>, <see cref="GIT_OPT_SET_MWINDOW_FILE_LIMIT"/>,
    /// or <see cref="GIT_OPT_SET_PACK_MAX_OBJECT_SIZE"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, nuint value)
    {
        switch (option)
        {
            case GIT_OPT_SET_MWINDOW_SIZE:
            case GIT_OPT_SET_MWINDOW_MAPPED_LIMIT:
            case GIT_OPT_SET_PACK_MAX_OBJECTS:
            case GIT_OPT_SET_MWINDOW_FILE_LIMIT:
            case GIT_OPT_SET_PACK_MAX_OBJECT_SIZE:
                return git_libgit2_opts_nuint(option, value);
            default:
                throw new ArgumentException($"Option {option} does not accept a nuint (size_t) parameter.", nameof(option));
        }
    }

    /// <summary>
    /// Query a global libgit2 option taking an <c>int*</c> output parameter
    /// (<see cref="GIT_OPT_GET_OWNER_VALIDATION"/>,
    /// <see cref="GIT_OPT_GET_SERVER_CONNECT_TIMEOUT"/>, or <see cref="GIT_OPT_GET_SERVER_TIMEOUT"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, out int value)
    {
        switch (option)
        {
            case GIT_OPT_GET_OWNER_VALIDATION:
            case GIT_OPT_GET_SERVER_CONNECT_TIMEOUT:
            case GIT_OPT_GET_SERVER_TIMEOUT:
                return git_libgit2_opts_out_int(option, out value);
            default:
                throw new ArgumentException($"Option {option} does not accept an out int (int*) parameter.", nameof(option));
        }
    }

    /// <summary>
    /// Set a global libgit2 option taking an <c>int</c> value
    /// (for example <see cref="GIT_OPT_ENABLE_CACHING"/>, <see cref="GIT_OPT_SET_OWNER_VALIDATION"/>,
    /// <see cref="GIT_OPT_SET_SERVER_CONNECT_TIMEOUT"/>, or <see cref="GIT_OPT_SET_SERVER_TIMEOUT"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, int value)
    {
        switch (option)
        {
            case GIT_OPT_ENABLE_CACHING:
            case GIT_OPT_ENABLE_STRICT_OBJECT_CREATION:
            case GIT_OPT_ENABLE_STRICT_SYMBOLIC_REF_CREATION:
            case GIT_OPT_ENABLE_OFS_DELTA:
            case GIT_OPT_ENABLE_FSYNC_GITDIR:
            case GIT_OPT_ENABLE_STRICT_HASH_VERIFICATION:
            case GIT_OPT_ENABLE_UNSAVED_INDEX_SAFETY:
            case GIT_OPT_DISABLE_PACK_KEEP_FILE_CHECKS:
            case GIT_OPT_ENABLE_HTTP_EXPECT_CONTINUE:
            case GIT_OPT_SET_ODB_PACKED_PRIORITY:
            case GIT_OPT_SET_ODB_LOOSE_PRIORITY:
            case GIT_OPT_SET_OWNER_VALIDATION:
            case GIT_OPT_SET_SERVER_CONNECT_TIMEOUT:
            case GIT_OPT_SET_SERVER_TIMEOUT:
                return git_libgit2_opts_int(option, value);
            default:
                throw new ArgumentException($"Option {option} does not accept an int parameter.", nameof(option));
        }
    }

    /// <summary>
    /// Set a global libgit2 option taking a signed <c>ssize_t</c> value
    /// (<see cref="GIT_OPT_SET_CACHE_MAX_SIZE"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, nint value)
    {
        if (option != GIT_OPT_SET_CACHE_MAX_SIZE)
        {
            throw new ArgumentException($"Option {option} does not accept a nint (ssize_t) parameter.", nameof(option));
        }

        return git_libgit2_opts_nint(option, value);
    }

    /// <summary>
    /// Query a global libgit2 option taking two <c>ssize_t*</c> output parameters
    /// (<see cref="GIT_OPT_GET_CACHED_MEMORY"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, out nint current, out nint allowed)
    {
        if (option != GIT_OPT_GET_CACHED_MEMORY)
        {
            throw new ArgumentException($"Option {option} does not accept (out nint, out nint) parameters.", nameof(option));
        }

        return git_libgit2_opts_out_nint_nint(option, out current, out allowed);
    }

    /// <summary>
    /// Set a global libgit2 option taking a UTF-8 string pointer
    /// (<see cref="GIT_OPT_SET_USER_AGENT"/>, <see cref="GIT_OPT_SET_TEMPLATE_PATH"/>,
    /// <see cref="GIT_OPT_SET_SSL_CIPHERS"/>, <see cref="GIT_OPT_SET_HOMEDIR"/>,
    /// or <see cref="GIT_OPT_SET_USER_AGENT_PRODUCT"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, byte* value)
    {
        ValidateStringSetOption(option);
        return git_libgit2_opts_ptr(option, value);
    }

    /// <summary>
    /// Set a global libgit2 option taking a UTF-8 string
    /// (<see cref="GIT_OPT_SET_USER_AGENT"/>, <see cref="GIT_OPT_SET_TEMPLATE_PATH"/>,
    /// <see cref="GIT_OPT_SET_SSL_CIPHERS"/>, <see cref="GIT_OPT_SET_HOMEDIR"/>,
    /// or <see cref="GIT_OPT_SET_USER_AGENT_PRODUCT"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, ReadOnlySpan<char> value)
    {
        ValidateStringSetOption(option);
        return git_libgit2_opts_span(option, value);
    }

    /// <summary>
    /// Set a global libgit2 option taking two UTF-8 string pointers
    /// (<see cref="GIT_OPT_SET_SSL_CERT_LOCATIONS"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, byte* first, byte* second)
    {
        if (option != GIT_OPT_SET_SSL_CERT_LOCATIONS)
        {
            throw new ArgumentException($"Option {option} does not accept two string parameters.", nameof(option));
        }

        return git_libgit2_opts_ptr_ptr(option, first, second);
    }

    /// <summary>
    /// Set a global libgit2 option taking two UTF-8 strings
    /// (<see cref="GIT_OPT_SET_SSL_CERT_LOCATIONS"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, ReadOnlySpan<char> first, ReadOnlySpan<char> second)
    {
        if (option != GIT_OPT_SET_SSL_CERT_LOCATIONS)
        {
            throw new ArgumentException($"Option {option} does not accept two string parameters.", nameof(option));
        }

        return git_libgit2_opts_span_span(option, first, second);
    }

    /// <summary>
    /// Set a global libgit2 option taking a <see cref="git_object_t"/> and a <c>size_t</c>
    /// (<see cref="GIT_OPT_SET_CACHE_OBJECT_LIMIT"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, git_object_t type, nuint size)
    {
        if (option != GIT_OPT_SET_CACHE_OBJECT_LIMIT)
        {
            throw new ArgumentException($"Option {option} does not accept (git_object_t, nuint) parameters.", nameof(option));
        }

        return git_libgit2_opts_obj_nuint(option, type, size);
    }

    /// <summary>
    /// Set a global libgit2 option taking a config level and a UTF-8 path pointer
    /// (<see cref="GIT_OPT_SET_SEARCH_PATH"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, int level, byte* path)
    {
        if (option != GIT_OPT_SET_SEARCH_PATH)
        {
            throw new ArgumentException($"Option {option} does not accept (int, byte*) parameters.", nameof(option));
        }

        return git_libgit2_opts_level_ptr(option, level, path);
    }

    /// <summary>
    /// Set a global libgit2 option taking a config level and a UTF-8 path
    /// (<see cref="GIT_OPT_SET_SEARCH_PATH"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, int level, ReadOnlySpan<char> path)
    {
        if (option != GIT_OPT_SET_SEARCH_PATH)
        {
            throw new ArgumentException($"Option {option} does not accept (int, ReadOnlySpan<char>) parameters.", nameof(option));
        }

        return git_libgit2_opts_level_span(option, level, path);
    }

    /// <summary>
    /// Set a global libgit2 option taking a <see cref="git_config_level_t"/> and a UTF-8 path
    /// (<see cref="GIT_OPT_SET_SEARCH_PATH"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, git_config_level_t level, ReadOnlySpan<char> path)
        => git_libgit2_opts(option, (int)level, path);

    /// <summary>
    /// Query a global libgit2 option returning a <see cref="git_buf"/>
    /// (<see cref="GIT_OPT_GET_USER_AGENT"/>, <see cref="GIT_OPT_GET_TEMPLATE_PATH"/>,
    /// <see cref="GIT_OPT_GET_HOMEDIR"/>, or <see cref="GIT_OPT_GET_USER_AGENT_PRODUCT"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, out git_buf @out)
    {
        switch (option)
        {
            case GIT_OPT_GET_TEMPLATE_PATH:
            case GIT_OPT_GET_USER_AGENT:
            case GIT_OPT_GET_HOMEDIR:
            case GIT_OPT_GET_USER_AGENT_PRODUCT:
                @out = default;
                return git_libgit2_opts_buf(option, ref @out);
            default:
                throw new ArgumentException($"Option {option} does not accept an out git_buf parameter.", nameof(option));
        }
    }

    /// <summary>
    /// Query a global libgit2 option taking a config level and returning a <see cref="git_buf"/>
    /// (<see cref="GIT_OPT_GET_SEARCH_PATH"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, int level, out git_buf @out)
    {
        if (option != GIT_OPT_GET_SEARCH_PATH)
        {
            throw new ArgumentException($"Option {option} does not accept (int, out git_buf) parameters.", nameof(option));
        }

        @out = default;
        return git_libgit2_opts_level_buf(option, level, ref @out);
    }

    /// <summary>
    /// Query a global libgit2 option taking a <see cref="git_config_level_t"/> and returning a <see cref="git_buf"/>
    /// (<see cref="GIT_OPT_GET_SEARCH_PATH"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, git_config_level_t level, out git_buf @out)
        => git_libgit2_opts(option, (int)level, out @out);

    /// <summary>
    /// Query a global libgit2 option returning a <see cref="git_strarray"/>
    /// (<see cref="GIT_OPT_GET_EXTENSIONS"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, out git_strarray @out)
    {
        if (option != GIT_OPT_GET_EXTENSIONS)
        {
            throw new ArgumentException($"Option {option} does not accept an out git_strarray parameter.", nameof(option));
        }

        @out = default;
        return git_libgit2_opts_strarray(option, ref @out);
    }

    /// <summary>
    /// Set a global libgit2 option taking an array of UTF-8 strings and its length
    /// (<see cref="GIT_OPT_SET_EXTENSIONS"/>).
    /// </summary>
    public static git_result git_libgit2_opts(git_libgit2_opt_t option, byte** extensions, nuint len)
    {
        if (option != GIT_OPT_SET_EXTENSIONS)
        {
            throw new ArgumentException($"Option {option} does not accept (byte**, nuint) parameters.", nameof(option));
        }

        return git_libgit2_opts_strarray_set(option, extensions, len);
    }

    private static void ValidateStringSetOption(git_libgit2_opt_t option)
    {
        switch (option)
        {
            case GIT_OPT_SET_TEMPLATE_PATH:
            case GIT_OPT_SET_USER_AGENT:
            case GIT_OPT_SET_SSL_CIPHERS:
            case GIT_OPT_SET_HOMEDIR:
            case GIT_OPT_SET_USER_AGENT_PRODUCT:
                return;
            default:
                throw new ArgumentException($"Option {option} does not accept a single string parameter.", nameof(option));
        }
    }

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_out_nuint(git_libgit2_opt_t option, out nuint value);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_nuint(git_libgit2_opt_t option, nuint value);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_out_int(git_libgit2_opt_t option, out int value);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_int(git_libgit2_opt_t option, int value);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_nint(git_libgit2_opt_t option, nint value);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_out_nint_nint(git_libgit2_opt_t option, out nint current, out nint allowed);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_ptr(git_libgit2_opt_t option, byte* value);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_span(
        git_libgit2_opt_t option,
        [global::System.Runtime.InteropServices.Marshalling.MarshalUsing(typeof(Utf8CustomMarshaller))] ReadOnlySpan<char> value);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_ptr_ptr(git_libgit2_opt_t option, byte* first, byte* second);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_span_span(
        git_libgit2_opt_t option,
        [global::System.Runtime.InteropServices.Marshalling.MarshalUsing(typeof(Utf8CustomMarshaller))] ReadOnlySpan<char> first,
        [global::System.Runtime.InteropServices.Marshalling.MarshalUsing(typeof(Utf8CustomMarshaller))] ReadOnlySpan<char> second);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_obj_nuint(git_libgit2_opt_t option, git_object_t type, nuint size);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_level_ptr(git_libgit2_opt_t option, int level, byte* path);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_level_span(
        git_libgit2_opt_t option,
        int level,
        [global::System.Runtime.InteropServices.Marshalling.MarshalUsing(typeof(Utf8CustomMarshaller))] ReadOnlySpan<char> path);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_strarray_set(git_libgit2_opt_t option, byte** extensions, nuint len);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_buf(git_libgit2_opt_t option, ref git_buf @out);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_level_buf(git_libgit2_opt_t option, int level, ref git_buf @out);

    [LibraryImport(LibraryName, EntryPoint = "git_libgit2_opts")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial git_result git_libgit2_opts_strarray(git_libgit2_opt_t option, ref git_strarray @out);
}

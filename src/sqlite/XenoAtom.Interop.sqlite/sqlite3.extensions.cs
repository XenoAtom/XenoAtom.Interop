// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop;

/// <summary>
/// This class is a C# representation of the sqlite library.
/// </summary>
[SuppressMessage("ReSharper", "InconsistentNaming")]
public static unsafe partial class sqlite
{
    /// <summary>
    /// Special destructor behavior value indicating that the content pointer is constant and will never change.
    /// </summary>
    public static sqlite3_destructor_type SQLITE_STATIC => new((delegate*unmanaged[Cdecl]<void*, void>)0);

    /// <summary>
    /// Special destructor behavior value indicating that SQLite should make its own private copy of the data immediately.
    /// </summary>
    public static sqlite3_destructor_type SQLITE_TRANSIENT => new((delegate*unmanaged[Cdecl]<void*, void>)(nint)(-1));

    /// <summary>
    /// * CAPI3REF: One-Step Query Execution Interface
    /// * METHOD: sqlite3
    /// *
    /// * The sqlite3_exec() interface is a convenience wrapper around
    /// * [sqlite3_prepare_v2()], [sqlite3_step()], and [sqlite3_finalize()],
    /// * that allows an application to run multiple statements of SQL
    /// * without having to use a lot of C code.
    /// *
    /// * ^The sqlite3_exec() interface runs zero or more UTF-8 encoded,
    /// * semicolon-separate SQL statements passed into its 2nd argument,
    /// * in the context of the [database connection] passed in as its 1st
    /// * argument.  ^If the callback function of the 3rd argument to
    /// * sqlite3_exec() is not NULL, then it is invoked for each result row
    /// * coming out of the evaluated SQL statements.  ^The 4th argument to
    /// * sqlite3_exec() is relayed through to the 1st argument of each
    /// * callback invocation.  ^If the callback pointer to sqlite3_exec()
    /// * is NULL, then no callback is ever invoked and result rows are
    /// * ignored.
    /// *
    /// * ^If an error occurs while evaluating the SQL statements passed into
    /// * sqlite3_exec(), then execution of the current statement stops and
    /// * subsequent statements are skipped.  ^If the 5th parameter to sqlite3_exec()
    /// * is not NULL then any error message is written into memory obtained
    /// * from [sqlite3_malloc()] and passed back through the 5th parameter.
    /// * To avoid memory leaks, the application should invoke [sqlite3_free()]
    /// * on error message strings returned through the 5th parameter of
    /// * sqlite3_exec() after the error message string is no longer needed.
    /// * ^If the 5th parameter to sqlite3_exec() is not NULL and no errors
    /// * occur, then sqlite3_exec() sets the pointer in its 5th parameter to
    /// * NULL before returning.
    /// *
    /// * ^If an sqlite3_exec() callback returns non-zero, the sqlite3_exec()
    /// * routine returns SQLITE_ABORT without invoking the callback again and
    /// * without running any subsequent SQL statements.
    /// *
    /// * ^The 2nd argument to the sqlite3_exec() callback function is the
    /// * number of columns in the result.  ^The 3rd argument to the sqlite3_exec()
    /// * callback is an array of pointers to strings obtained as if from
    /// * [sqlite3_column_text()], one for each column.  ^If an element of a
    /// * result row is NULL then the corresponding string pointer for the
    /// * sqlite3_exec() callback is a NULL pointer.  ^The 4th argument to the
    /// * sqlite3_exec() callback is an array of pointers to strings where each
    /// * entry represents the name of corresponding result column as obtained
    /// * from [sqlite3_column_name()].
    /// *
    /// * ^If the 2nd parameter to sqlite3_exec() is a NULL pointer, a pointer
    /// * to an empty string, or a pointer that contains only whitespace and/or
    /// * SQL comments, then no SQL statements are evaluated and the database
    /// * is not changed.
    /// *
    /// * Restrictions:
    /// *
    /// * &lt;ul&gt;* &lt;li&gt;The application must ensure that the 1st parameter to sqlite3_exec()
    /// *      is a valid and open [database connection].
    /// * &lt;li&gt;The application must not close the [database connection] specified by
    /// *      the 1st parameter to sqlite3_exec() while sqlite3_exec() is running.
    /// * &lt;li&gt;The application must not modify the SQL statement text passed into
    /// *      the 2nd parameter of sqlite3_exec() while sqlite3_exec() is running.
    /// * &lt;/ul&gt;
    /// </summary>
    public static int sqlite3_exec(sqlite.sqlite3 arg0, ReadOnlySpan<char> sql, sqlite3_exec_callback? callback)
        => sqlite3_exec_core(arg0, sql, callback, captureErrMsg: false, out _);

    /// <summary>
    /// * CAPI3REF: One-Step Query Execution Interface
    /// * METHOD: sqlite3
    /// *
    /// * The sqlite3_exec() interface is a convenience wrapper around
    /// * [sqlite3_prepare_v2()], [sqlite3_step()], and [sqlite3_finalize()],
    /// * that allows an application to run multiple statements of SQL
    /// * without having to use a lot of C code.
    /// *
    /// * ^The sqlite3_exec() interface runs zero or more UTF-8 encoded,
    /// * semicolon-separate SQL statements passed into its 2nd argument,
    /// * in the context of the [database connection] passed in as its 1st
    /// * argument.  ^If the callback function of the 3rd argument to
    /// * sqlite3_exec() is not NULL, then it is invoked for each result row
    /// * coming out of the evaluated SQL statements.  ^The 4th argument to
    /// * sqlite3_exec() is relayed through to the 1st argument of each
    /// * callback invocation.  ^If the callback pointer to sqlite3_exec()
    /// * is NULL, then no callback is ever invoked and result rows are
    /// * ignored.
    /// *
    /// * ^If an error occurs while evaluating the SQL statements passed into
    /// * sqlite3_exec(), then execution of the current statement stops and
    /// * subsequent statements are skipped.  ^If the 5th parameter to sqlite3_exec()
    /// * is not NULL then any error message is written into memory obtained
    /// * from [sqlite3_malloc()] and passed back through the 5th parameter.
    /// * To avoid memory leaks, the application should invoke [sqlite3_free()]
    /// * on error message strings returned through the 5th parameter of
    /// * sqlite3_exec() after the error message string is no longer needed.
    /// * ^If the 5th parameter to sqlite3_exec() is not NULL and no errors
    /// * occur, then sqlite3_exec() sets the pointer in its 5th parameter to
    /// * NULL before returning.
    /// *
    /// * ^If an sqlite3_exec() callback returns non-zero, the sqlite3_exec()
    /// * routine returns SQLITE_ABORT without invoking the callback again and
    /// * without running any subsequent SQL statements.
    /// *
    /// * ^The 2nd argument to the sqlite3_exec() callback function is the
    /// * number of columns in the result.  ^The 3rd argument to the sqlite3_exec()
    /// * callback is an array of pointers to strings obtained as if from
    /// * [sqlite3_column_text()], one for each column.  ^If an element of a
    /// * result row is NULL then the corresponding string pointer for the
    /// * sqlite3_exec() callback is a NULL pointer.  ^The 4th argument to the
    /// * sqlite3_exec() callback is an array of pointers to strings where each
    /// * entry represents the name of corresponding result column as obtained
    /// * from [sqlite3_column_name()].
    /// *
    /// * ^If the 2nd parameter to sqlite3_exec() is a NULL pointer, a pointer
    /// * to an empty string, or a pointer that contains only whitespace and/or
    /// * SQL comments, then no SQL statements are evaluated and the database
    /// * is not changed.
    /// *
    /// * Restrictions:
    /// *
    /// * &lt;ul&gt;* &lt;li&gt;The application must ensure that the 1st parameter to sqlite3_exec()
    /// *      is a valid and open [database connection].
    /// * &lt;li&gt;The application must not close the [database connection] specified by
    /// *      the 1st parameter to sqlite3_exec() while sqlite3_exec() is running.
    /// * &lt;li&gt;The application must not modify the SQL statement text passed into
    /// *      the 2nd parameter of sqlite3_exec() while sqlite3_exec() is running.
    /// * &lt;/ul&gt;
    /// </summary>
    public static int sqlite3_exec(sqlite.sqlite3 arg0, ReadOnlySpan<char> sql, sqlite3_exec_callback? callback, out string? errMsg)
        => sqlite3_exec_core(arg0, sql, callback, captureErrMsg: true, out errMsg);

    private static int sqlite3_exec_core(sqlite.sqlite3 arg0, ReadOnlySpan<char> sql, sqlite3_exec_callback? callback, bool captureErrMsg, out string? errMsg)
    {
        errMsg = null;

        byte* nativeErrMsg = null;
        sqlite3_exec_callback_state? state = null;
        GCHandle handle = default;
        int rc;

        try
        {
            if (callback is null)
            {
                rc = sqlite3_exec(arg0, sql, null, null, out nativeErrMsg);
            }
            else
            {
                state = new sqlite3_exec_callback_state(callback);
                handle = GCHandle.Alloc(state);
                rc = sqlite3_exec(arg0, sql, &sqlite3_exec_default_callback, (void*)GCHandle.ToIntPtr(handle), out nativeErrMsg);
            }

            if (captureErrMsg && nativeErrMsg != null)
            {
                errMsg = Marshal.PtrToStringUTF8((nint)nativeErrMsg);
            }
        }
        finally
        {
            if (nativeErrMsg != null)
            {
                sqlite3_free(nativeErrMsg);
            }

            if (handle.IsAllocated)
            {
                handle.Free();
            }
        }

        state?.Exception?.Throw();
        return rc;
    }

    private sealed class sqlite3_exec_callback_state(sqlite3_exec_callback callback)
    {
        public readonly sqlite3_exec_callback Callback = callback;
        public ExceptionDispatchInfo? Exception;
    }

    /// <summary>
    /// Callback used by sqlite3_exec, called for each row returned.
    /// </summary>
    /// <param name="columns">The columns returned for the current row.</param>
    /// <returns>Value different from zero if processing the row failed.</returns>
    public delegate int sqlite3_exec_callback(sqlite3_exec_callback_columns columns);

    /// <summary>
    /// Columns returned for the current row in the sqlite3_exec_callback.
    /// </summary>
    public ref struct sqlite3_exec_callback_columns
    {
        /// <summary>
        /// Creates a new instance of <see cref="sqlite3_exec_callback_columns"/>.
        /// </summary>
        /// <param name="count">The number of columns</param>  
        /// <param name="columnTexts">The pointer to an array of string</param>
        /// <param name="columnNames">The pointer to an array of string</param>
        public sqlite3_exec_callback_columns(int count, byte** columnTexts, byte** columnNames)
        {
            this.Count = count;
            this.ColumnTexts = columnTexts;
            this.ColumnNames = columnNames;
        }

        /// <summary>
        /// Number of columns.
        /// </summary>
        public int Count;

        /// <summary>
        /// The pointer to an array of string for column texts.
        /// </summary>
        public byte** ColumnTexts;

        /// <summary>
        /// The pointer to an array of string for column names.
        /// </summary>
        public byte** ColumnNames;

        /// <summary>
        /// Gets the text of the column at the specified index.
        /// </summary>
        /// <param name="index">The index of the column</param>
        /// <returns>The string of the column text</returns>
        /// <exception cref="ArgumentOutOfRangeException">If index is out of range.</exception>
        public string? GetColumnText(int index)
        {
            if ((uint)index >= (uint)Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return Marshal.PtrToStringUTF8((nint)ColumnTexts[index]);
        }
        
        /// <summary>
        /// Gets the name of the column at the specified index.
        /// </summary>
        /// <param name="index">The index of the column</param>
        /// <returns>The string of the column name</returns>
        /// <exception cref="ArgumentOutOfRangeException">If index is out of range.</exception>
        public string? GetColumnName(int index)
        {
            if ((uint)index >= (uint)Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return Marshal.PtrToStringUTF8((nint)ColumnNames[index]);
        }
    }

    /// <summary>
    /// Internal callback
    /// </summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int sqlite3_exec_default_callback(void* arg0, int arg1, byte** arg2, byte** arg3)
    {
        var handle = GCHandle.FromIntPtr((IntPtr)arg0);
        var state = (sqlite3_exec_callback_state)handle.Target!;
        try
        {
            return state.Callback(new sqlite3_exec_callback_columns(arg1, arg2, arg3));
        }
        catch (Exception ex)
        {
            state.Exception = ExceptionDispatchInfo.Capture(ex);
            return 1;
        }
    }

    /// <summary>
    /// * CAPI3REF: Compiling An SQL Statement
    /// * KEYWORDS: {SQL statement compiler}
    /// * METHOD: sqlite3
    /// * CONSTRUCTOR: sqlite3_stmt
    /// *
    /// * To execute an SQL statement, it must first be compiled into a byte-code
    /// * program using one of these routines.  Or, in other words, these routines
    /// * are constructors for the [prepared statement] object.
    /// *
    /// * The preferred routine to use is [sqlite3_prepare_v2()].  The
    /// * [sqlite3_prepare()] interface is legacy and should be avoided.
    /// * [sqlite3_prepare_v3()] has an extra "prepFlags" option that is used
    /// * for special purposes.
    /// *
    /// * The use of the UTF-8 interfaces is preferred, as SQLite currently
    /// * does all parsing using UTF-8.  The UTF-16 interfaces are provided
    /// * as a convenience.  The UTF-16 interfaces work by converting the
    /// * input text into UTF-8, then invoking the corresponding UTF-8 interface.
    /// *
    /// * The first argument, "db", is a [database connection] obtained from a
    /// * prior successful call to [sqlite3_open()], [sqlite3_open_v2()] or
    /// * [sqlite3_open16()].  The database connection must not have been closed.
    /// *
    /// * The second argument, "zSql", is the statement to be compiled, encoded
    /// * as either UTF-8 or UTF-16.  The sqlite3_prepare(), sqlite3_prepare_v2(),
    /// * and sqlite3_prepare_v3()
    /// * interfaces use UTF-8, and sqlite3_prepare16(), sqlite3_prepare16_v2(),
    /// * and sqlite3_prepare16_v3() use UTF-16.
    /// *
    /// * ^If pzTail is not NULL then *pzTail is made to point to the first byte
    /// * past the end of the first SQL statement in zSql.  These routines only
    /// * compile the first statement in zSql, so *pzTail is left pointing to
    /// * what remains uncompiled.
    /// *
    /// * ^*ppStmt is left pointing to a compiled [prepared statement] that can be
    /// * executed using [sqlite3_step()].  ^If there is an error, *ppStmt is set
    /// * to NULL.  ^If the input text contains no SQL (if the input is an empty
    /// * string or a comment) then *ppStmt is set to NULL.
    /// * The calling procedure is responsible for deleting the compiled
    /// * SQL statement using [sqlite3_finalize()] after it has finished with it.
    /// * ppStmt may not be NULL.
    /// *
    /// * ^On success, the sqlite3_prepare() family of routines return [SQLITE_OK];
    /// * otherwise an [error code] is returned.
    /// *
    /// * The sqlite3_prepare_v2(), sqlite3_prepare_v3(), sqlite3_prepare16_v2(),
    /// * and sqlite3_prepare16_v3() interfaces are recommended for all new programs.
    /// * The older interfaces (sqlite3_prepare() and sqlite3_prepare16())
    /// * are retained for backwards compatibility, but their use is discouraged.
    /// * ^In the "vX" interfaces, the prepared statement
    /// * that is returned (the [sqlite3_stmt] object) contains a copy of the
    /// * original SQL text. This causes the [sqlite3_step()] interface to
    /// * behave differently in three ways:
    /// *
    /// * &lt;ol&gt;* &lt;li&gt;* ^If the database schema changes, instead of returning [SQLITE_SCHEMA] as it
    /// * always used to do, [sqlite3_step()] will automatically recompile the SQL
    /// * statement and try to run it again. As many as [SQLITE_MAX_SCHEMA_RETRY]
    /// * retries will occur before sqlite3_step() gives up and returns an error.
    /// * &lt;/li&gt;*
    /// * &lt;li&gt;* ^When an error occurs, [sqlite3_step()] will return one of the detailed
    /// * [error codes] or [extended error codes].  ^The legacy behavior was that
    /// * [sqlite3_step()] would only return a generic [SQLITE_ERROR] result code
    /// * and the application would have to make a second call to [sqlite3_reset()]
    /// * in order to find the underlying cause of the problem. With the "v2" prepare
    /// * interfaces, the underlying reason for the error is returned immediately.
    /// * &lt;/li&gt;*
    /// * &lt;li&gt;* ^If the specific value bound to a [parameter | host parameter] in the
    /// * WHERE clause might influence the choice of query plan for a statement,
    /// * then the statement will be automatically recompiled, as if there had been
    /// * a schema change, on the first [sqlite3_step()] call following any change
    /// * to the [sqlite3_bind_text | bindings] of that [parameter].
    /// * ^The specific value of a WHERE-clause [parameter] might influence the
    /// * choice of query plan if the parameter is the left-hand side of a [LIKE]
    /// * or [GLOB] operator or if the parameter is compared to an indexed column
    /// * and the [SQLITE_ENABLE_STAT4] compile-time option is enabled.
    /// * &lt;/li&gt;* &lt;/ol&gt;*
    /// * &lt;p&gt;^sqlite3_prepare_v3() differs from sqlite3_prepare_v2() only in having
    /// * the extra prepFlags parameter, which is a bit array consisting of zero or
    /// * more of the [SQLITE_PREPARE_PERSISTENT|SQLITE_PREPARE_*] flags.  ^The
    /// * sqlite3_prepare_v2() interface works exactly the same as
    /// * sqlite3_prepare_v3() with a zero prepFlags parameter.
    /// </summary>
    public static int sqlite3_prepare(sqlite.sqlite3 db, ReadOnlySpan<byte> zSql, out sqlite.sqlite3_stmt ppStmt)
    {
        fixed (byte* zSqlPtr = zSql)
        {
            return sqlite3_prepare(db, zSqlPtr, zSql.Length, out ppStmt, out _);
        }
    }

    public static int sqlite3_prepare_v2(sqlite.sqlite3 db, ReadOnlySpan<byte> zSql, out sqlite.sqlite3_stmt ppStmt)
    {
        fixed (byte* zSqlPtr = zSql)
        {
            return sqlite3_prepare_v2(db, zSqlPtr, zSql.Length, out ppStmt, out _);
        }
    }

    public static int sqlite3_prepare_v3(sqlite.sqlite3 db, ReadOnlySpan<byte> zSql, uint prepFlags, out sqlite.sqlite3_stmt ppStmt)
    {
        fixed (byte* zSqlPtr = zSql)
        {
            return sqlite3_prepare_v3(db, zSqlPtr, zSql.Length, prepFlags, out ppStmt, out _);
        }
    }

    public static int sqlite3_prepare16(sqlite.sqlite3 db, ReadOnlySpan<char> zSql, out sqlite.sqlite3_stmt ppStmt)
    {
        fixed (char* zSqlPtr = zSql)
        {
            return sqlite3_prepare16(db, zSqlPtr, zSql.Length * sizeof(char), out ppStmt, out _);
        }
    }

    public static int sqlite3_prepare16_v2(sqlite.sqlite3 db, ReadOnlySpan<char> zSql, out sqlite.sqlite3_stmt ppStmt)
    {
        fixed (char* zSqlPtr = zSql)
        {
            return sqlite3_prepare16_v2(db, zSqlPtr, zSql.Length * sizeof(char), out ppStmt, out _);
        }
    }

    public static int sqlite3_prepare16_v3(sqlite.sqlite3 db, ReadOnlySpan<char> zSql, uint prepFlags, out sqlite.sqlite3_stmt ppStmt)
    {
        fixed (char* zSqlPtr = zSql)
        {
            return sqlite3_prepare16_v3(db, zSqlPtr, zSql.Length * sizeof(char), prepFlags, out ppStmt, out _);
        }
    }

    /// <summary>
    /// Changes or reads a setting of a connection, for the options from <see cref="SQLITE_DBCONFIG_ENABLE_FKEY"/> to <see cref="SQLITE_DBCONFIG_FP_DIGITS"/>.
    /// </summary>
    /// <param name="db">The database connection.</param>
    /// <param name="op">The option.</param>
    /// <param name="value">1 to enable the option, 0 to disable it, or -1 to only read it. For <see cref="SQLITE_DBCONFIG_FP_DIGITS"/>, the number of digits, from 3 to 23, or 0 to only read it.</param>
    /// <param name="result">The setting after the call: 0 or 1, or the number of digits. It is 0 if the call fails.</param>
    /// <returns><see cref="SQLITE_OK"/>, or an error code, for example if the native library is too old for the option.</returns>
    /// <exception cref="ArgumentException">If the option has other arguments.</exception>
    public static int sqlite3_db_config(sqlite.sqlite3 db, int op, int value, out int result)
    {
        if (op is < SQLITE_DBCONFIG_ENABLE_FKEY or > SQLITE_DBCONFIG_FP_DIGITS)
        {
            throw new ArgumentException($"Option {op} does not accept (int, out int) parameters.", nameof(op));
        }

        result = 0;
        fixed (int* resultPtr = &result)
        {
            return sqlite3_db_config_variadic(db, op, value, (nint)resultPtr);
        }
    }

    /// <summary>
    /// Changes the name of the schema "main" of a connection (<see cref="SQLITE_DBCONFIG_MAINDBNAME"/>).
    /// </summary>
    /// <param name="db">The database connection.</param>
    /// <param name="op">The option: <see cref="SQLITE_DBCONFIG_MAINDBNAME"/>.</param>
    /// <param name="name">
    /// The name, in UTF-8 with a null terminator. SQLite does not copy it: it must be in native or pinned memory that does not change until the connection is closed.
    /// </param>
    /// <returns><see cref="SQLITE_OK"/>, or an error code.</returns>
    /// <exception cref="ArgumentException">If the option has other arguments.</exception>
    public static int sqlite3_db_config(sqlite.sqlite3 db, int op, byte* name)
    {
        if (op != SQLITE_DBCONFIG_MAINDBNAME)
        {
            throw new ArgumentException($"Option {op} does not accept a string parameter.", nameof(op));
        }

        return sqlite3_db_config_variadic(db, op, (nint)name);
    }

    /// <summary>
    /// Changes the lookaside memory of a connection (<see cref="SQLITE_DBCONFIG_LOOKASIDE"/>).
    /// </summary>
    /// <param name="db">The database connection.</param>
    /// <param name="op">The option: <see cref="SQLITE_DBCONFIG_LOOKASIDE"/>.</param>
    /// <param name="buffer">
    /// The memory for all the slots, aligned to 8 bytes, or null to let SQLite allocate it. SQLite uses it until the connection is closed: it must be native or pinned memory.
    /// </param>
    /// <param name="slotSize">The size of a slot in bytes, a multiple of 8 below 65536. A size below 8 disables the lookaside memory.</param>
    /// <param name="slotCount">The number of slots. 0 disables the lookaside memory.</param>
    /// <returns><see cref="SQLITE_OK"/>, <see cref="SQLITE_BUSY"/> if the connection is using its lookaside memory, or another error code.</returns>
    /// <exception cref="ArgumentException">If the option has other arguments.</exception>
    public static int sqlite3_db_config(sqlite.sqlite3 db, int op, void* buffer, int slotSize, int slotCount)
    {
        if (op != SQLITE_DBCONFIG_LOOKASIDE)
        {
            throw new ArgumentException($"Option {op} does not accept (void*, int, int) parameters.", nameof(op));
        }

        return sqlite3_db_config_variadic(db, op, (nint)buffer, slotSize, slotCount);
    }

    /// <summary>
    /// Changes a global setting that is an integer or a boolean, before SQLite is initialized or after <see cref="sqlite3_shutdown"/>
    /// (<see cref="SQLITE_CONFIG_MEMSTATUS"/>, <see cref="SQLITE_CONFIG_URI"/>, <see cref="SQLITE_CONFIG_COVERING_INDEX_SCAN"/>,
    /// <see cref="SQLITE_CONFIG_WIN32_HEAPSIZE"/>, <see cref="SQLITE_CONFIG_PMASZ"/>, <see cref="SQLITE_CONFIG_STMTJRNL_SPILL"/>,
    /// <see cref="SQLITE_CONFIG_SMALL_MALLOC"/>, or <see cref="SQLITE_CONFIG_SORTERREF_SIZE"/>).
    /// </summary>
    /// <param name="op">The option.</param>
    /// <param name="value">The value of the setting.</param>
    /// <returns><see cref="SQLITE_OK"/>, <see cref="SQLITE_MISUSE"/> if SQLite is initialized, or another error code.</returns>
    /// <exception cref="ArgumentException">If the option has other arguments.</exception>
    public static int sqlite3_config(int op, int value)
    {
        switch (op)
        {
            case SQLITE_CONFIG_MEMSTATUS:
            case SQLITE_CONFIG_URI:
            case SQLITE_CONFIG_COVERING_INDEX_SCAN:
            case SQLITE_CONFIG_WIN32_HEAPSIZE:
            case SQLITE_CONFIG_PMASZ:
            case SQLITE_CONFIG_STMTJRNL_SPILL:
            case SQLITE_CONFIG_SMALL_MALLOC:
            case SQLITE_CONFIG_SORTERREF_SIZE:
                return sqlite3_config_variadic(op, value);
            default:
                throw new ArgumentException($"Option {op} does not accept an int parameter.", nameof(op));
        }
    }

    /// <summary>
    /// Sets the function that receives the messages of the error log (<see cref="SQLITE_CONFIG_LOG"/>).
    /// </summary>
    /// <param name="op">The option: <see cref="SQLITE_CONFIG_LOG"/>.</param>
    /// <param name="callback">
    /// The function, or null to stop the log. It receives <paramref name="userData"/>, a result code and a message in UTF-8 that is only valid during the call.
    /// It can run on any thread that uses SQLite, and it must neither call SQLite nor throw an exception.
    /// </param>
    /// <param name="userData">A value for the callback.</param>
    /// <returns><see cref="SQLITE_OK"/>, or an error code. SQLite before 3.42 returns <see cref="SQLITE_MISUSE"/> if it is initialized.</returns>
    /// <exception cref="ArgumentException">If the option has other arguments.</exception>
    public static int sqlite3_config(int op, delegate*unmanaged[Cdecl]<void*, int, byte*, void> callback, void* userData)
    {
        if (op != SQLITE_CONFIG_LOG)
        {
            throw new ArgumentException($"Option {op} does not accept the callback of a log.", nameof(op));
        }

        return sqlite3_config_variadic(op, (nint)callback, (nint)userData);
    }

    /// <summary>
    /// Tells if a virtual table supports constraints (<see cref="SQLITE_VTAB_CONSTRAINT_SUPPORT"/>). Only its methods xCreate and xConnect can call this function.
    /// </summary>
    /// <param name="db">The database connection that the method received.</param>
    /// <param name="op">The option: <see cref="SQLITE_VTAB_CONSTRAINT_SUPPORT"/>.</param>
    /// <param name="value">1 if xUpdate returns <see cref="SQLITE_CONSTRAINT"/> only before it changes anything, otherwise 0.</param>
    /// <returns><see cref="SQLITE_OK"/>, or an error code.</returns>
    /// <exception cref="ArgumentException">If the option has no argument.</exception>
    public static int sqlite3_vtab_config(sqlite.sqlite3 db, int op, int value)
    {
        if (op != SQLITE_VTAB_CONSTRAINT_SUPPORT)
        {
            throw new ArgumentException($"Option {op} does not accept an int parameter.", nameof(op));
        }

        return sqlite3_vtab_config_native(db, op, value, 0, 0, 0, 0, 0, value);
    }

    // These C functions are variadic. Most ABIs read variadic arguments like the named ones, from the next registers, but Apple ARM64 reads them
    // from the stack, in slots of 8 bytes. So they are passed twice: after the named arguments, and after the 8 registers for arguments of ARM64.

    private static int sqlite3_db_config_variadic(sqlite.sqlite3 db, int op, nint arg0, nint arg1 = 0, nint arg2 = 0)
        => sqlite3_db_config_native(db, op, arg0, arg1, arg2, 0, 0, 0, arg0, arg1, arg2);

    private static int sqlite3_config_variadic(int op, nint arg0, nint arg1 = 0)
        => sqlite3_config_native(op, arg0, arg1, 0, 0, 0, 0, 0, arg0, arg1);

    [LibraryImport(LibraryName, EntryPoint = "sqlite3_db_config")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial int sqlite3_db_config_native(
        sqlite.sqlite3 db, int op, nint arg0, nint arg1, nint arg2, nint unused5, nint unused6, nint unused7, nint stackArg0, nint stackArg1, nint stackArg2);

    [LibraryImport(LibraryName, EntryPoint = "sqlite3_config")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial int sqlite3_config_native(
        int op, nint arg0, nint arg1, nint unused3, nint unused4, nint unused5, nint unused6, nint unused7, nint stackArg0, nint stackArg1);

    [LibraryImport(LibraryName, EntryPoint = "sqlite3_vtab_config")]
    [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]
    private static partial int sqlite3_vtab_config_native(
        sqlite.sqlite3 db, int op, nint arg0, nint unused3, nint unused4, nint unused5, nint unused6, nint unused7, nint stackArg0);
}

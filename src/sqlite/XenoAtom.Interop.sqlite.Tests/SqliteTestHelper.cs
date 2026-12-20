// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static sqlite;

internal static unsafe class SqliteTestHelper
{
    public const int Sqlite354VersionNumber = 3054000;

    /// <summary>
    /// Returns true if the loaded SQLite library is version 3.54.0 or newer.
    /// In the Alpine 3.25 test harness this asserts that SQLite is indeed &gt;= 3.54.0.
    /// </summary>
    public static bool HasSqlite354()
    {
        var version = sqlite3_libversion_number();
        if (TestPlatform.IsAlpineTestEnvironment)
        {
            Assert.IsGreaterThanOrEqualTo(
                Sqlite354VersionNumber,
                version,
                $"Expected Alpine 3.25 system libsqlite3 >= 3.54.0 ({Sqlite354VersionNumber}), got {sqlite3_libversion()} ({version}).");
        }

        return version >= Sqlite354VersionNumber;
    }

    public static TempDirScope CreateTempDir(string prefix = "sqlite") => new(prefix);

    public static SqliteDbScope OpenMemory()
    {
        var rc = sqlite3_open(":memory:", out var db);
        if (rc != SQLITE_OK)
        {
            var msg = db != default ? sqlite3_errmsg(db) : sqlite3_errstr(rc);
            if (db != default)
            {
                _ = sqlite3_close(db);
            }
            Assert.Fail($"sqlite3_open(:memory:) failed with {rc}: {msg}");
        }

        Assert.AreNotEqual(default, db);
        return new SqliteDbScope(db);
    }

    public static SqliteDbScope OpenFile(string path, int flags = SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE)
    {
        var rc = sqlite3_open_v2(path, out var db, flags, default);
        if (rc != SQLITE_OK)
        {
            var msg = db != default ? sqlite3_errmsg(db) : sqlite3_errstr(rc);
            if (db != default)
            {
                _ = sqlite3_close(db);
            }
            Assert.Fail($"sqlite3_open_v2('{path}', 0x{flags:X}) failed with {rc}: {msg}");
        }

        Assert.AreNotEqual(default, db);
        return new SqliteDbScope(db);
    }

    public static void ExecOk(sqlite3 db, string sql)
    {
        var rc = sqlite3_exec(db, sql, null, out var errMsg);
        Assert.AreEqual(SQLITE_OK, rc, $"SQL failed ({rc}): {errMsg ?? sqlite3_errmsg(db)}\nSQL: {sql}");
        Assert.IsNull(errMsg);
    }

    public static SqliteStmtScope Prepare(sqlite3 db, string sql)
    {
        var utf8 = Encoding.UTF8.GetBytes(sql);
        var rc = sqlite3_prepare_v2(db, utf8, out var stmt);
        Assert.AreEqual(SQLITE_OK, rc, $"sqlite3_prepare_v2 failed ({rc}): {sqlite3_errmsg(db)}\nSQL: {sql}");
        Assert.AreNotEqual(default, stmt);
        return new SqliteStmtScope(stmt);
    }

    public static long QuerySingleInt64(sqlite3 db, string sql)
    {
        using var stmt = Prepare(db, sql);
        var rc = sqlite3_step(stmt.Handle);
        Assert.AreEqual(SQLITE_ROW, rc, $"Expected SQLITE_ROW for '{sql}', got {rc}: {sqlite3_errmsg(db)}");
        return sqlite3_column_int64(stmt.Handle, 0);
    }

    public static double QuerySingleDouble(sqlite3 db, string sql)
    {
        using var stmt = Prepare(db, sql);
        var rc = sqlite3_step(stmt.Handle);
        Assert.AreEqual(SQLITE_ROW, rc, $"Expected SQLITE_ROW for '{sql}', got {rc}: {sqlite3_errmsg(db)}");
        return sqlite3_column_double(stmt.Handle, 0);
    }

    public static string? QuerySingleString(sqlite3 db, string sql)
    {
        using var stmt = Prepare(db, sql);
        var rc = sqlite3_step(stmt.Handle);
        Assert.AreEqual(SQLITE_ROW, rc, $"Expected SQLITE_ROW for '{sql}', got {rc}: {sqlite3_errmsg(db)}");
        return ReadColumnUtf8(stmt.Handle, 0);
    }

    public static byte[]? QuerySingleBlob(sqlite3 db, string sql)
    {
        using var stmt = Prepare(db, sql);
        var rc = sqlite3_step(stmt.Handle);
        Assert.AreEqual(SQLITE_ROW, rc, $"Expected SQLITE_ROW for '{sql}', got {rc}: {sqlite3_errmsg(db)}");
        return ReadColumnBlob(stmt.Handle, 0);
    }

    public static string? ReadColumnUtf8(sqlite3_stmt stmt, int col)
    {
        if (sqlite3_column_type(stmt, col) == SQLITE_NULL)
        {
            return null;
        }

        var ptr = sqlite3_column_text(stmt, col);
        var bytes = sqlite3_column_bytes(stmt, col);
        if (ptr == null)
        {
            return string.Empty;
        }

        return Encoding.UTF8.GetString(ptr, bytes);
    }

    public static byte[]? ReadColumnBlob(sqlite3_stmt stmt, int col)
    {
        if (sqlite3_column_type(stmt, col) == SQLITE_NULL)
        {
            return null;
        }

        var ptr = sqlite3_column_blob(stmt, col);
        var bytes = sqlite3_column_bytes(stmt, col);
        if (bytes == 0 || ptr == null)
        {
            return Array.Empty<byte>();
        }

        var result = new byte[bytes];
        new ReadOnlySpan<byte>(ptr, bytes).CopyTo(result);
        return result;
    }

    public static string? ReadUtf8Pointer(byte* ptr) =>
        ptr == null ? null : Marshal.PtrToStringUTF8((nint)ptr);
}

internal sealed class TempDirScope : IDisposable
{
    public string Path { get; }

    public TempDirScope(string prefix)
    {
        Path = TestPlatform.CreateTempDirectory(prefix);
    }

    public string Combine(string fileName) => System.IO.Path.Combine(Path, fileName);

    public void Dispose()
    {
        TestPlatform.TryDeleteDirectory(Path);
    }
}

internal struct SqliteDbScope : IDisposable
{
    public sqlite3 Handle;

    public SqliteDbScope(sqlite3 handle)
    {
        Handle = handle;
    }

    public void Dispose()
    {
        if (Handle != default)
        {
            var rc = sqlite3_close_v2(Handle);
            Handle = default;
            Assert.AreEqual(SQLITE_OK, rc, $"sqlite3_close_v2 failed with {rc}");
        }
    }
}

internal struct SqliteStmtScope : IDisposable
{
    public sqlite3_stmt Handle;

    public SqliteStmtScope(sqlite3_stmt handle)
    {
        Handle = handle;
    }

    public void Dispose()
    {
        if (Handle != default)
        {
            _ = sqlite3_finalize(Handle);
            Handle = default;
        }
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Globalization;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static sqlite;

[TestClass]
public unsafe class LifecycleAndMetadataTests
{
    [TestMethod]
    public void VersionAndThreadsafeMetadataAreConsistent()
    {
        var versionStr = sqlite3_libversion();
        var versionNum = sqlite3_libversion_number();
        var sourceId = sqlite3_sourceid();
        var threadsafe = sqlite3_threadsafe();

        Assert.IsFalse(string.IsNullOrWhiteSpace(versionStr));
        Assert.IsFalse(string.IsNullOrWhiteSpace(sourceId));
        Assert.IsTrue(threadsafe is 0 or 1 or 2, $"Unexpected sqlite3_threadsafe() value: {threadsafe}");

        // Verify raw byte* entry points agree with marshaled wrappers
        Assert.AreEqual(versionStr, Marshal.PtrToStringUTF8((nint)sqlite3_libversion_()));
        Assert.AreEqual(sourceId, Marshal.PtrToStringUTF8((nint)sqlite3_sourceid_()));

        // Verify libversion string matches numeric encoding X*1000000 + Y*1000 + Z
        var parts = versionStr.Split('.');
        Assert.IsGreaterThanOrEqualTo(3, parts.Length, $"Unexpected version format: {versionStr}");
        var major = int.Parse(parts[0], CultureInfo.InvariantCulture);
        var minor = int.Parse(parts[1], CultureInfo.InvariantCulture);
        var patch = int.Parse(parts[2], CultureInfo.InvariantCulture);
        Assert.AreEqual(major * 1_000_000 + minor * 1_000 + patch, versionNum);

        // Enforce 3.54+ on Alpine 3.25
        _ = SqliteTestHelper.HasSqlite354();
    }

    [TestMethod]
    public void OpenV2ReadWriteReadOnlyAndUriFlagsWork()
    {
        using var tempDir = SqliteTestHelper.CreateTempDir("sqlite-open");
        var dbPath = tempDir.Combine("lifecycle.db");

        // Opening non-existent DB read-only must fail with SQLITE_CANTOPEN
        var rc = sqlite3_open_v2(dbPath, out var missingDb, SQLITE_OPEN_READONLY, default);
        Assert.AreEqual(SQLITE_CANTOPEN, rc);
        if (missingDb != default)
        {
            Assert.AreEqual(SQLITE_OK, sqlite3_close(missingDb));
        }

        // Create and populate with READWRITE | CREATE
        using (var rwDb = SqliteTestHelper.OpenFile(dbPath, SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE))
        {
            Assert.AreEqual(0, sqlite3_db_readonly(rwDb.Handle, "main"));
            Assert.AreEqual(-1, sqlite3_db_readonly(rwDb.Handle, "nonexistent_schema"));

            var filename = sqlite3_db_filename(rwDb.Handle, "main");
            Assert.IsTrue(filename.Value != null);
            var resolvedPath = Marshal.PtrToStringUTF8((nint)filename.Value);
            Assert.IsNotNull(resolvedPath);
            Assert.AreEqual(Path.GetFileName(dbPath), Path.GetFileName(resolvedPath));

            var missingFilename = sqlite3_db_filename(rwDb.Handle, "nonexistent_schema");
            Assert.IsTrue(missingFilename.Value == null);

            SqliteTestHelper.ExecOk(rwDb.Handle, "CREATE TABLE kv (k TEXT PRIMARY KEY, v INT); INSERT INTO kv VALUES ('answer', 42);");
        }

        // Reopen with SQLITE_OPEN_READONLY
        using (var roDb = SqliteTestHelper.OpenFile(dbPath, SQLITE_OPEN_READONLY))
        {
            Assert.AreEqual(1, sqlite3_db_readonly(roDb.Handle, "main"));
            Assert.AreEqual(42L, SqliteTestHelper.QuerySingleInt64(roDb.Handle, "SELECT v FROM kv WHERE k = 'answer'"));

            var writeRc = sqlite3_exec(roDb.Handle, "INSERT INTO kv VALUES ('fail', 1)", null, out var errMsg);
            Assert.AreEqual(SQLITE_READONLY, writeRc);
            Assert.IsNotNull(errMsg);
        }

        // Reopen with SQLITE_OPEN_URI using query parameters (mode=ro)
        var uri = new Uri(dbPath).AbsoluteUri + "?mode=ro&custom_flag=yes";
        rc = sqlite3_open_v2(uri, out var uriDb, SQLITE_OPEN_URI | SQLITE_OPEN_READONLY, default);
        if (rc != SQLITE_OK)
        {
            var msg = uriDb != default ? sqlite3_errmsg(uriDb) : sqlite3_errstr(rc);
            if (uriDb != default)
            {
                _ = sqlite3_close(uriDb);
            }
            Assert.Fail($"Failed to open URI '{uri}' with {rc}: {msg}");
        }
        try
        {
            Assert.AreEqual(1, sqlite3_db_readonly(uriDb, "main"));
            Assert.AreEqual(42L, SqliteTestHelper.QuerySingleInt64(uriDb, "SELECT v FROM kv WHERE k = 'answer'"));

            var uriFilename = sqlite3_db_filename(uriDb, "main");
            Assert.IsTrue(uriFilename.Value != null);
            Assert.AreEqual("ro", sqlite3_uri_parameter(uriFilename, "mode"));
            Assert.AreEqual(1, sqlite3_uri_boolean(uriFilename, "custom_flag", 0));
        }
        finally
        {
            Assert.AreEqual(SQLITE_OK, sqlite3_close(uriDb));
        }
    }

    [TestMethod]
    public void Open16SupportsUnicodeFilenameAndRoundTripsData()
    {
        using var tempDir = SqliteTestHelper.CreateTempDir("sqlite-open16");
        var dbPath = tempDir.Combine("café_λ_sqlite16.db");

        var rc = sqlite3_open16(dbPath, out var db);
        if (rc != SQLITE_OK)
        {
            var msg = db != default ? sqlite3_errmsg(db) : sqlite3_errstr(rc);
            if (db != default)
            {
                _ = sqlite3_close_v2(db);
            }
            Assert.Fail($"sqlite3_open16 failed with {rc}: {msg}");
        }
        try
        {
            SqliteTestHelper.ExecOk(db, "CREATE TABLE notes (id INTEGER PRIMARY KEY, body TEXT); INSERT INTO notes VALUES (1, 'hello utf16');");
            Assert.AreEqual("hello utf16", SqliteTestHelper.QuerySingleString(db, "SELECT body FROM notes WHERE id = 1"));
            Assert.IsTrue(File.Exists(dbPath));
        }
        finally
        {
            Assert.AreEqual(SQLITE_OK, sqlite3_close_v2(db));
        }
    }

    [TestMethod]
    public void CloseReturnsBusyWithUnfinalizedStatementWhileCloseV2DefersCleanup()
    {
        // sqlite3_close returns SQLITE_BUSY when a statement is still live
        {
            var rc = sqlite3_open(":memory:", out var db);
            if (rc != SQLITE_OK)
            {
                if (db != default)
                {
                    _ = sqlite3_close(db);
                }
                Assert.Fail($"sqlite3_open failed with {rc}");
            }
            try
            {
                SqliteTestHelper.ExecOk(db, "CREATE TABLE t (x INT);");
                var stmtScope = SqliteTestHelper.Prepare(db, "SELECT x FROM t");
                try
                {
                    Assert.AreEqual(SQLITE_BUSY, sqlite3_close(db));
                }
                finally
                {
                    stmtScope.Dispose();
                }
            }
            finally
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_close(db));
            }
        }

        // sqlite3_close_v2 succeeds immediately and finalizes the connection once the last statement is finalized
        {
            var rc = sqlite3_open(":memory:", out var db);
            if (rc != SQLITE_OK)
            {
                if (db != default)
                {
                    _ = sqlite3_close_v2(db);
                }
                Assert.Fail($"sqlite3_open failed with {rc}");
            }
            var stmtScope = SqliteTestHelper.Prepare(db, "SELECT 1");
            try
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_close_v2(db));
                db = default;
            }
            finally
            {
                stmtScope.Dispose();
                if (db != default)
                {
                    _ = sqlite3_close_v2(db);
                }
            }
        }
    }

    [TestMethod]
    public void ErrorCodesExtendedResultCodesAndErrorMessagesWork()
    {
        using var db = SqliteTestHelper.OpenMemory();
        SqliteTestHelper.ExecOk(db.Handle, "CREATE TABLE users (id INTEGER PRIMARY KEY, email TEXT UNIQUE NOT NULL);");
        SqliteTestHelper.ExecOk(db.Handle, "INSERT INTO users VALUES (1, 'alice@example.com');");

        // Default: extended result codes OFF -> primary SQLITE_CONSTRAINT returned from step/errcode,
        // while sqlite3_extended_errcode returns SQLITE_CONSTRAINT_UNIQUE
        Assert.AreEqual(SQLITE_OK, sqlite3_extended_result_codes(db.Handle, 0));
        using (var stmt = SqliteTestHelper.Prepare(db.Handle, "INSERT INTO users VALUES (2, 'alice@example.com')"))
        {
            var stepRc = sqlite3_step(stmt.Handle);
            Assert.AreEqual(SQLITE_CONSTRAINT, stepRc);
            Assert.AreEqual(SQLITE_CONSTRAINT, sqlite3_errcode(db.Handle));
            Assert.AreEqual(SQLITE_CONSTRAINT_UNIQUE, sqlite3_extended_errcode(db.Handle));

            var errMsg8 = sqlite3_errmsg(db.Handle);
            var errMsg16 = sqlite3_errmsg16(db.Handle);
            Assert.IsFalse(string.IsNullOrWhiteSpace(errMsg8));
            Assert.AreEqual(errMsg8, errMsg16);
            StringAssert.Contains(errMsg8, "UNIQUE");
        }

        // Enable extended result codes ON -> step and errcode directly report SQLITE_CONSTRAINT_NOTNULL
        Assert.AreEqual(SQLITE_OK, sqlite3_extended_result_codes(db.Handle, 1));
        using (var stmt = SqliteTestHelper.Prepare(db.Handle, "INSERT INTO users VALUES (3, NULL)"))
        {
            var stepRc = sqlite3_step(stmt.Handle);
            Assert.AreEqual(SQLITE_CONSTRAINT_NOTNULL, stepRc);
            Assert.AreEqual(SQLITE_CONSTRAINT_NOTNULL, sqlite3_errcode(db.Handle));
            Assert.AreEqual(SQLITE_CONSTRAINT_NOTNULL, sqlite3_extended_errcode(db.Handle));

            var errMsg8 = sqlite3_errmsg(db.Handle);
            var errMsg16 = sqlite3_errmsg16(db.Handle);
            Assert.AreEqual(errMsg8, errMsg16);
            StringAssert.Contains(errMsg8, "NOT NULL");
        }

        // sqlite3_errstr provides human-readable descriptions for primary and extended codes
        var okStr = sqlite3_errstr(SQLITE_OK);
        var constraintStr = sqlite3_errstr(SQLITE_CONSTRAINT);
        var uniqueStr = sqlite3_errstr(SQLITE_CONSTRAINT_UNIQUE);
        Assert.IsFalse(string.IsNullOrWhiteSpace(okStr));
        Assert.IsFalse(string.IsNullOrWhiteSpace(constraintStr));
        Assert.IsFalse(string.IsNullOrWhiteSpace(uniqueStr));
        StringAssert.Contains(constraintStr, "constraint", StringComparison.OrdinalIgnoreCase);
    }
}

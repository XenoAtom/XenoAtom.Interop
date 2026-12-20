// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Text;

namespace XenoAtom.Interop.Tests;

using static sqlite;

[TestClass]
public unsafe class PreparedStatementTests
{
    [TestMethod]
    public void PrepareV2MultiStatementTailParsingExecutesAllStatements()
    {
        using var db = SqliteTestHelper.OpenMemory();
        var script = """
                     -- create schema
                     CREATE TABLE items (id INTEGER PRIMARY KEY, label TEXT);
                     INSERT INTO items (label) VALUES ('first;with;semicolons');
                     INSERT INTO items (label) VALUES ('second');
                     INSERT INTO items (label) VALUES ('third');
                     -- trailing comment and whitespace
                     """;

        var utf8 = Encoding.UTF8.GetBytes(script);
        var statementsExecuted = 0;

        fixed (byte* basePtr = utf8)
        {
            var current = basePtr;
            var end = basePtr + utf8.Length;

            while (current < end)
            {
                var remaining = checked((int)(end - current));
                var rc = sqlite3_prepare_v2(db.Handle, current, remaining, out var stmt, out var tail);
                Assert.AreEqual(SQLITE_OK, rc, $"prepare failed: {sqlite3_errmsg(db.Handle)}");
                Assert.IsTrue(tail >= current && tail <= end);

                if (stmt != default)
                {
                    try
                    {
                        var stepRc = sqlite3_step(stmt);
                        Assert.AreEqual(SQLITE_DONE, stepRc, $"step failed: {sqlite3_errmsg(db.Handle)}");
                        statementsExecuted++;
                    }
                    finally
                    {
                        Assert.AreEqual(SQLITE_OK, sqlite3_finalize(stmt));
                    }
                }

                if (tail == current)
                {
                    break;
                }

                current = tail;
            }
        }

        Assert.AreEqual(4, statementsExecuted);
        Assert.AreEqual(3L, SqliteTestHelper.QuerySingleInt64(db.Handle, "SELECT COUNT(*) FROM items"));
        Assert.AreEqual("first;with;semicolons", SqliteTestHelper.QuerySingleString(db.Handle, "SELECT label FROM items WHERE id = 1"));
    }

    [TestMethod]
    public void PrepareV3PersistentBindingsAndAllColumnTypesRoundTrip()
    {
        using var db = SqliteTestHelper.OpenMemory();
        SqliteTestHelper.ExecOk(db.Handle, """
            CREATE TABLE records (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                i32 INTEGER,
                i64 INTEGER,
                flt REAL,
                txt TEXT,
                raw BLOB,
                zero BLOB,
                nullable TEXT
            );
            """);

        var insertSql = Encoding.UTF8.GetBytes(
            "INSERT INTO records (i32, i64, flt, txt, raw, zero, nullable) VALUES (:i32, @i64, $flt, ?4, :raw, :zero, ?)");

        var utf8EmojiText = "Héllo 世界 Привет 🚀🧪🎉";
        var rawBlob = new byte[] { 0x00, 0x01, 0x7F, 0x80, 0xFE, 0xFF, 0x42 };

        var rc = sqlite3_prepare_v3(db.Handle, insertSql, (uint)SQLITE_PREPARE_PERSISTENT, out var insertStmt);
        Assert.AreEqual(SQLITE_OK, rc, sqlite3_errmsg(db.Handle));
        try
        {
            // Parameter introspection
            Assert.AreEqual(7, sqlite3_bind_parameter_count(insertStmt));
            Assert.AreEqual(1, sqlite3_bind_parameter_index(insertStmt, ":i32"));
            Assert.AreEqual(2, sqlite3_bind_parameter_index(insertStmt, "@i64"));
            Assert.AreEqual(3, sqlite3_bind_parameter_index(insertStmt, "$flt"));
            Assert.AreEqual(4, sqlite3_bind_parameter_index(insertStmt, "?4"));
            Assert.AreEqual(5, sqlite3_bind_parameter_index(insertStmt, ":raw"));
            Assert.AreEqual(6, sqlite3_bind_parameter_index(insertStmt, ":zero"));
            Assert.AreEqual(0, sqlite3_bind_parameter_index(insertStmt, ":does_not_exist"));

            Assert.AreEqual(":i32", sqlite3_bind_parameter_name(insertStmt, 1));
            Assert.AreEqual("@i64", sqlite3_bind_parameter_name(insertStmt, 2));
            Assert.AreEqual("$flt", sqlite3_bind_parameter_name(insertStmt, 3));
            Assert.AreEqual("?4", sqlite3_bind_parameter_name(insertStmt, 4));
            Assert.AreEqual(":raw", sqlite3_bind_parameter_name(insertStmt, 5));
            Assert.AreEqual(":zero", sqlite3_bind_parameter_name(insertStmt, 6));
            Assert.IsNull(sqlite3_bind_parameter_name(insertStmt, 7)); // anonymous '?'

            // Row 1: bind every type
            Assert.AreEqual(SQLITE_OK, sqlite3_bind_int(insertStmt, 1, int.MinValue));
            Assert.AreEqual(SQLITE_OK, sqlite3_bind_int64(insertStmt, 2, 0x0123_4567_89AB_CDEFL));
            Assert.AreEqual(SQLITE_OK, sqlite3_bind_double(insertStmt, 3, Math.PI));
            Assert.AreEqual(SQLITE_OK, sqlite3_bind_text(insertStmt, 4, utf8EmojiText, -1, SQLITE_TRANSIENT));
            fixed (byte* blobPtr = rawBlob)
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_bind_blob(insertStmt, 5, blobPtr, rawBlob.Length, SQLITE_TRANSIENT));
            }
            Assert.AreEqual(SQLITE_OK, sqlite3_bind_zeroblob(insertStmt, 6, 128));
            Assert.AreEqual(SQLITE_OK, sqlite3_bind_null(insertStmt, 7));

            Assert.AreEqual(SQLITE_DONE, sqlite3_step(insertStmt));
            Assert.AreEqual(1L, sqlite3_last_insert_rowid(db.Handle));

            // Reset & clear bindings -> Row 2 gets NULLs for all unbound params, plus text via pinned UTF-8 bytes
            Assert.AreEqual(SQLITE_OK, sqlite3_reset(insertStmt));
            Assert.AreEqual(SQLITE_OK, sqlite3_clear_bindings(insertStmt));
            var embeddedNulUtf8 = "ab\0cd"u8.ToArray();
            fixed (byte* pTxt = embeddedNulUtf8)
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_bind_text(insertStmt, 4, pTxt, embeddedNulUtf8.Length, SQLITE_STATIC));
                Assert.AreEqual(SQLITE_DONE, sqlite3_step(insertStmt));
                Assert.AreEqual(SQLITE_OK, sqlite3_clear_bindings(insertStmt));
            }
            Assert.AreEqual(2L, sqlite3_last_insert_rowid(db.Handle));
        }
        finally
        {
            Assert.AreEqual(SQLITE_OK, sqlite3_finalize(insertStmt));
        }

        // Read back Row 1 and verify column count, names (UTF-8 and UTF-16), types, and values
        using var selectStmt = SqliteTestHelper.Prepare(db.Handle, "SELECT id, i32, i64, flt, txt, raw, zero, nullable FROM records ORDER BY id");
        Assert.AreEqual(8, sqlite3_column_count(selectStmt.Handle));
        Assert.AreEqual("id", sqlite3_column_name(selectStmt.Handle, 0));
        Assert.AreEqual("txt", sqlite3_column_name(selectStmt.Handle, 4));
        Assert.AreEqual("txt", sqlite3_column_name16(selectStmt.Handle, 4));
        Assert.AreEqual("nullable", sqlite3_column_name16(selectStmt.Handle, 7));

        Assert.AreEqual(SQLITE_ROW, sqlite3_step(selectStmt.Handle));
        Assert.AreEqual(SQLITE_INTEGER, sqlite3_column_type(selectStmt.Handle, 0));
        Assert.AreEqual(1L, sqlite3_column_int64(selectStmt.Handle, 0));

        Assert.AreEqual(SQLITE_INTEGER, sqlite3_column_type(selectStmt.Handle, 1));
        Assert.AreEqual(int.MinValue, sqlite3_column_int(selectStmt.Handle, 1));

        Assert.AreEqual(SQLITE_INTEGER, sqlite3_column_type(selectStmt.Handle, 2));
        Assert.AreEqual(0x0123_4567_89AB_CDEFL, sqlite3_column_int64(selectStmt.Handle, 2));

        Assert.AreEqual(SQLITE_FLOAT, sqlite3_column_type(selectStmt.Handle, 3));
        Assert.AreEqual(Math.PI, sqlite3_column_double(selectStmt.Handle, 3), 1e-12);

        Assert.AreEqual(SQLITE_TEXT, sqlite3_column_type(selectStmt.Handle, 4));
        Assert.AreEqual(Encoding.UTF8.GetByteCount(utf8EmojiText), sqlite3_column_bytes(selectStmt.Handle, 4));
        Assert.AreEqual(utf8EmojiText, SqliteTestHelper.ReadColumnUtf8(selectStmt.Handle, 4));
        Assert.AreEqual(utf8EmojiText, sqlite3_column_text16(selectStmt.Handle, 4));

        Assert.AreEqual(SQLITE_BLOB, sqlite3_column_type(selectStmt.Handle, 5));
        CollectionAssert.AreEqual(rawBlob, SqliteTestHelper.ReadColumnBlob(selectStmt.Handle, 5));

        Assert.AreEqual(SQLITE_BLOB, sqlite3_column_type(selectStmt.Handle, 6));
        var zeroBytes = SqliteTestHelper.ReadColumnBlob(selectStmt.Handle, 6);
        Assert.IsNotNull(zeroBytes);
        Assert.HasCount(128, zeroBytes);
        Assert.IsTrue(zeroBytes.All(b => b == 0));

        Assert.AreEqual(SQLITE_NULL, sqlite3_column_type(selectStmt.Handle, 7));

        // Row 2: cleared bindings are NULL, and embedded-NUL UTF-8 text preserved exact byte length
        Assert.AreEqual(SQLITE_ROW, sqlite3_step(selectStmt.Handle));
        Assert.AreEqual(SQLITE_NULL, sqlite3_column_type(selectStmt.Handle, 1));
        Assert.AreEqual(SQLITE_NULL, sqlite3_column_type(selectStmt.Handle, 2));
        Assert.AreEqual(SQLITE_NULL, sqlite3_column_type(selectStmt.Handle, 3));
        Assert.AreEqual(SQLITE_TEXT, sqlite3_column_type(selectStmt.Handle, 4));
        Assert.AreEqual(5, sqlite3_column_bytes(selectStmt.Handle, 4));
        Assert.AreEqual("ab\0cd", SqliteTestHelper.ReadColumnUtf8(selectStmt.Handle, 4));
        Assert.AreEqual(SQLITE_NULL, sqlite3_column_type(selectStmt.Handle, 5));
        Assert.AreEqual(SQLITE_NULL, sqlite3_column_type(selectStmt.Handle, 6));
        Assert.AreEqual(SQLITE_NULL, sqlite3_column_type(selectStmt.Handle, 7));

        Assert.AreEqual(SQLITE_DONE, sqlite3_step(selectStmt.Handle));
    }

    [TestMethod]
    public void ChangesTotalChangesAndLastInsertRowidTrackDml()
    {
        using var db = SqliteTestHelper.OpenMemory();
        SqliteTestHelper.ExecOk(db.Handle, "CREATE TABLE counters (id INTEGER PRIMARY KEY, val INT);");

        Assert.AreEqual(0, sqlite3_changes(db.Handle));
        Assert.AreEqual(0L, sqlite3_changes64(db.Handle));
        Assert.AreEqual(0, sqlite3_total_changes(db.Handle));
        Assert.AreEqual(0L, sqlite3_total_changes64(db.Handle));

        SqliteTestHelper.ExecOk(db.Handle, "INSERT INTO counters (id, val) VALUES (10, 1), (20, 2), (30, 3);");
        Assert.AreEqual(3, sqlite3_changes(db.Handle));
        Assert.AreEqual(3L, sqlite3_changes64(db.Handle));
        Assert.AreEqual(3, sqlite3_total_changes(db.Handle));
        Assert.AreEqual(3L, sqlite3_total_changes64(db.Handle));
        Assert.AreEqual(30L, sqlite3_last_insert_rowid(db.Handle));

        SqliteTestHelper.ExecOk(db.Handle, "UPDATE counters SET val = val + 100 WHERE id >= 20;");
        Assert.AreEqual(2, sqlite3_changes(db.Handle));
        Assert.AreEqual(2L, sqlite3_changes64(db.Handle));
        Assert.AreEqual(5, sqlite3_total_changes(db.Handle));
        Assert.AreEqual(5L, sqlite3_total_changes64(db.Handle));

        SqliteTestHelper.ExecOk(db.Handle, "DELETE FROM counters WHERE id = 10;");
        Assert.AreEqual(1, sqlite3_changes(db.Handle));
        Assert.AreEqual(1L, sqlite3_changes64(db.Handle));
        Assert.AreEqual(6, sqlite3_total_changes(db.Handle));
        Assert.AreEqual(6L, sqlite3_total_changes64(db.Handle));
    }

    [TestMethod]
    public void Prepare16V2AndEmptySqlWorkCorrectly()
    {
        using var db = SqliteTestHelper.OpenMemory();
        var rc = sqlite3_prepare16_v2(db.Handle, "SELECT 'UTF16-OK 🚀'", out var stmt);
        Assert.AreEqual(SQLITE_OK, rc, sqlite3_errmsg(db.Handle));
        try
        {
            Assert.AreEqual(SQLITE_ROW, sqlite3_step(stmt));
            Assert.AreEqual("UTF16-OK 🚀", sqlite3_column_text16(stmt, 0));
            Assert.AreEqual(SQLITE_DONE, sqlite3_step(stmt));
        }
        finally
        {
            Assert.AreEqual(SQLITE_OK, sqlite3_finalize(stmt));
        }

        // Empty / comment-only SQL succeeds with null statement handle
        rc = sqlite3_prepare_v2(db.Handle, "   -- comment only"u8, out var emptyStmt);
        Assert.AreEqual(SQLITE_OK, rc);
        Assert.AreEqual(default, emptyStmt);
    }
}

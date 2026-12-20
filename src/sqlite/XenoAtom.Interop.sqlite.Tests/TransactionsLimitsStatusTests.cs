// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static sqlite;

[TestClass]
public unsafe class TransactionsLimitsStatusTests
{
    [TestMethod]
    public void TransactionsSavepointsRollbackAndAutocommitWork()
    {
        using var db = SqliteTestHelper.OpenMemory();
        SqliteTestHelper.ExecOk(db.Handle, "CREATE TABLE ledger (id INTEGER PRIMARY KEY, amount INT);");

        Assert.AreEqual(1, sqlite3_get_autocommit(db.Handle));

        SqliteTestHelper.ExecOk(db.Handle, "BEGIN;");
        Assert.AreEqual(0, sqlite3_get_autocommit(db.Handle));

        SqliteTestHelper.ExecOk(db.Handle, "INSERT INTO ledger VALUES (1, 100);");
        SqliteTestHelper.ExecOk(db.Handle, "SAVEPOINT sp1;");
        SqliteTestHelper.ExecOk(db.Handle, "INSERT INTO ledger VALUES (2, 200);");

        SqliteTestHelper.ExecOk(db.Handle, "SAVEPOINT sp2;");
        SqliteTestHelper.ExecOk(db.Handle, "INSERT INTO ledger VALUES (3, 300);");
        Assert.AreEqual(600L, SqliteTestHelper.QuerySingleInt64(db.Handle, "SELECT SUM(amount) FROM ledger"));

        // Roll back only sp2 -> row 3 is undone, still inside transaction
        SqliteTestHelper.ExecOk(db.Handle, "ROLLBACK TO sp2;");
        Assert.AreEqual(0, sqlite3_get_autocommit(db.Handle));
        Assert.AreEqual(300L, SqliteTestHelper.QuerySingleInt64(db.Handle, "SELECT SUM(amount) FROM ledger"));

        SqliteTestHelper.ExecOk(db.Handle, "RELEASE sp2;");
        SqliteTestHelper.ExecOk(db.Handle, "RELEASE sp1;");
        SqliteTestHelper.ExecOk(db.Handle, "COMMIT;");
        Assert.AreEqual(1, sqlite3_get_autocommit(db.Handle));
        Assert.AreEqual(300L, SqliteTestHelper.QuerySingleInt64(db.Handle, "SELECT SUM(amount) FROM ledger"));

        // Explicit full rollback leaves previous committed state intact
        SqliteTestHelper.ExecOk(db.Handle, "BEGIN;");
        Assert.AreEqual(0, sqlite3_get_autocommit(db.Handle));
        SqliteTestHelper.ExecOk(db.Handle, "INSERT INTO ledger VALUES (4, 400);");
        SqliteTestHelper.ExecOk(db.Handle, "ROLLBACK;");
        Assert.AreEqual(1, sqlite3_get_autocommit(db.Handle));
        Assert.AreEqual(300L, SqliteTestHelper.QuerySingleInt64(db.Handle, "SELECT SUM(amount) FROM ledger"));
    }

    [TestMethod]
    public void WalModeAndCheckpointV2WorkOnFileDatabase()
    {
        using var tempDir = SqliteTestHelper.CreateTempDir("sqlite-wal");
        var dbPath = tempDir.Combine("wal.db");

        using var writer = SqliteTestHelper.OpenFile(dbPath);
        var mode = SqliteTestHelper.QuerySingleString(writer.Handle, "PRAGMA journal_mode=WAL;");
        Assert.AreEqual("wal", mode?.ToLowerInvariant());

        SqliteTestHelper.ExecOk(writer.Handle, "CREATE TABLE log (id INTEGER PRIMARY KEY, msg TEXT);");
        SqliteTestHelper.ExecOk(writer.Handle, "BEGIN; INSERT INTO log VALUES (1, 'one'), (2, 'two'); COMMIT;");

        // Concurrent reader sees committed WAL rows
        using (var reader = SqliteTestHelper.OpenFile(dbPath, SQLITE_OPEN_READONLY))
        {
            Assert.AreEqual(2L, SqliteTestHelper.QuerySingleInt64(reader.Handle, "SELECT COUNT(*) FROM log"));
        }

        // Checkpoint WAL back into main database file
        var rc = sqlite3_wal_checkpoint_v2(writer.Handle, "main", SQLITE_CHECKPOINT_TRUNCATE, out var logFrames, out var checkpointedFrames);
        Assert.AreEqual(SQLITE_OK, rc);
        Assert.IsGreaterThanOrEqualTo(0, logFrames);
        Assert.IsGreaterThanOrEqualTo(0, checkpointedFrames);
        Assert.AreEqual(logFrames, checkpointedFrames);
    }

    [TestMethod]
    public void LimitsEnforceAndRestoreCorrectly()
    {
        using var db = SqliteTestHelper.OpenMemory();

        // Query current length limit
        var originalLengthLimit = sqlite3_limit(db.Handle, SQLITE_LIMIT_LENGTH, -1);
        Assert.IsGreaterThan(1000, originalLengthLimit);

        // Lower SQLITE_LIMIT_LENGTH to 32 bytes (SQLite enforces a minimum of 30) -> 64-byte blob must fail with SQLITE_TOOBIG
        var prev = sqlite3_limit(db.Handle, SQLITE_LIMIT_LENGTH, 32);
        Assert.AreEqual(originalLengthLimit, prev);
        Assert.AreEqual(32, sqlite3_limit(db.Handle, SQLITE_LIMIT_LENGTH, -1));

        using (var stmt = SqliteTestHelper.Prepare(db.Handle, "SELECT zeroblob(64)"))
        {
            var stepRc = sqlite3_step(stmt.Handle);
            Assert.AreEqual(SQLITE_TOOBIG, stepRc);
        }

        // Restore limit -> now succeeds
        Assert.AreEqual(32, sqlite3_limit(db.Handle, SQLITE_LIMIT_LENGTH, originalLengthLimit));
        var blob = SqliteTestHelper.QuerySingleBlob(db.Handle, "SELECT zeroblob(64)");
        Assert.IsNotNull(blob);
        Assert.HasCount(64, blob);

        // SQLite 3.54+ limits: SQLITE_LIMIT_SCHEMA and SQLITE_LIMIT_TRIGGER_STEPS
        if (SqliteTestHelper.HasSqlite354())
        {
            var origSchema = sqlite3_limit(db.Handle, SQLITE_LIMIT_SCHEMA, -1);
            Assert.IsGreaterThan(0, origSchema);
            var prevSchema = sqlite3_limit(db.Handle, SQLITE_LIMIT_SCHEMA, 64 * 1024);
            Assert.AreEqual(origSchema, prevSchema);
            Assert.AreEqual(64 * 1024, sqlite3_limit(db.Handle, SQLITE_LIMIT_SCHEMA, origSchema));

            var origTriggerSteps = sqlite3_limit(db.Handle, SQLITE_LIMIT_TRIGGER_STEPS, -1);
            Assert.IsGreaterThan(0, origTriggerSteps);

            // Lower trigger steps limit to 2 and verify a trigger with 4 statements fails
            SqliteTestHelper.ExecOk(db.Handle, "CREATE TABLE src (x INT); CREATE TABLE dst (x INT);");
            var prevSteps = sqlite3_limit(db.Handle, SQLITE_LIMIT_TRIGGER_STEPS, 2);
            Assert.AreEqual(origTriggerSteps, prevSteps);
            try
            {
                var trigRc = sqlite3_exec(db.Handle, """
                    CREATE TRIGGER trg_many AFTER INSERT ON src BEGIN
                        INSERT INTO dst VALUES (NEW.x);
                        INSERT INTO dst VALUES (NEW.x + 1);
                        INSERT INTO dst VALUES (NEW.x + 2);
                        INSERT INTO dst VALUES (NEW.x + 3);
                    END;
                    """, null, out _);
                if (trigRc == SQLITE_OK)
                {
                    var insRc = sqlite3_exec(db.Handle, "INSERT INTO src VALUES (1);", null, out _);
                    Assert.AreNotEqual(SQLITE_OK, insRc, "Expected trigger exceeding SQLITE_LIMIT_TRIGGER_STEPS to fail.");
                }
            }
            finally
            {
                Assert.AreEqual(2, sqlite3_limit(db.Handle, SQLITE_LIMIT_TRIGGER_STEPS, origTriggerSteps));
            }
        }
    }

    [TestMethod]
    public void DbStatusAndMemoryStatisticsReportValidValues()
    {
        using var db = SqliteTestHelper.OpenMemory();
        SqliteTestHelper.ExecOk(db.Handle, "CREATE TABLE memtest (id INTEGER PRIMARY KEY, payload TEXT);");
        for (var i = 0; i < 50; i++)
        {
            SqliteTestHelper.ExecOk(db.Handle, $"INSERT INTO memtest VALUES ({i}, '{new string('x', 128)}');");
        }

        Assert.AreEqual(SQLITE_OK, sqlite3_db_status(db.Handle, SQLITE_DBSTATUS_CACHE_USED, out var cacheCur, out var cacheHi, 0));
        Assert.IsGreaterThan(0, cacheCur);
        Assert.IsGreaterThanOrEqualTo(0, cacheHi);

        Assert.AreEqual(SQLITE_OK, sqlite3_db_status(db.Handle, SQLITE_DBSTATUS_SCHEMA_USED, out var schemaCur, out _, 0));
        Assert.IsGreaterThan(0, schemaCur);

        Assert.AreEqual(SQLITE_OK, sqlite3_db_status(db.Handle, SQLITE_DBSTATUS_LOOKASIDE_USED, out var lookasideCur, out var lookasideHi, 1));
        Assert.IsGreaterThanOrEqualTo(0, lookasideCur);
        Assert.IsGreaterThanOrEqualTo(lookasideCur, lookasideHi);

        using (var stmt = SqliteTestHelper.Prepare(db.Handle, "SELECT COUNT(*) FROM memtest"))
        {
            Assert.AreEqual(SQLITE_OK, sqlite3_db_status(db.Handle, SQLITE_DBSTATUS_STMT_USED, out var stmtUsed, out _, 0));
            Assert.IsGreaterThan(0, stmtUsed);
        }

        var memUsed = sqlite3_memory_used();
        var memHigh = sqlite3_memory_highwater(0);
        Assert.IsGreaterThan(0L, memUsed);
        Assert.IsGreaterThanOrEqualTo(memUsed, memHigh);

        // Reset highwater returns previous highwater and keeps it >= current usage
        var prevHigh = sqlite3_memory_highwater(1);
        Assert.IsGreaterThanOrEqualTo(memUsed, prevHigh);
        Assert.IsGreaterThanOrEqualTo(sqlite3_memory_used(), sqlite3_memory_highwater(0));
    }

    [TestMethod]
    public void CompleteAndIncompleteDetectStatementBoundaries()
    {
        Assert.AreEqual(1, sqlite3_complete("SELECT 1;"));
        Assert.AreEqual(1, sqlite3_complete("SELECT 'a;b'; -- trailing comment\n"));
        Assert.AreEqual(1, sqlite3_complete("SELECT 'a;b'; /* trailing block comment */"));
        Assert.AreEqual(1, sqlite3_complete("CREATE TRIGGER t AFTER INSERT ON x BEGIN SELECT 1; END;"));
        Assert.AreEqual(0, sqlite3_complete("SELECT 1"));
        Assert.AreEqual(0, sqlite3_complete("SELECT 'unterminated;"));
        Assert.AreEqual(0, sqlite3_complete("CREATE TRIGGER t AFTER INSERT ON x BEGIN SELECT 1;"));

        Assert.AreEqual(1, sqlite3_complete16("SELECT 1;"));
        Assert.AreEqual(0, sqlite3_complete16("SELECT 1"));

        if (SqliteTestHelper.HasSqlite354())
        {
            Assert.AreEqual((long)SQLITE_OK, sqlite3_incomplete("SELECT 1;"));
            Assert.AreEqual((long)SQLITE_OK, sqlite3_incomplete("CREATE TRIGGER t AFTER INSERT ON x BEGIN SELECT 1; END;"));
            Assert.AreEqual((long)SQLITE_EMPTY, sqlite3_incomplete(""));
            Assert.AreEqual((long)SQLITE_EMPTY, sqlite3_incomplete("   -- only whitespace and comment\n"));
            if (sqlite3_compileoption_used("ENABLE_API_ARMOR") != 0)
            {
                Assert.AreEqual((long)SQLITE_MISUSE, sqlite3_incomplete((byte*)null));
            }

            var missingSemi = sqlite3_incomplete("SELECT 1");
            Assert.AreNotEqual((long)SQLITE_OK, missingSemi);
            Assert.AreNotEqual((long)SQLITE_EMPTY, missingSemi);
            Assert.AreNotEqual((long)SQLITE_MISUSE, missingSemi);

            var unterminatedStr = sqlite3_incomplete("SELECT 'hello");
            Assert.AreNotEqual((long)SQLITE_OK, unterminatedStr);
            Assert.AreNotEqual((long)SQLITE_EMPTY, unterminatedStr);
            Assert.AreNotEqual((long)SQLITE_MISUSE, unterminatedStr);
        }
    }
}

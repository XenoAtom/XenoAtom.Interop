// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Text;

namespace XenoAtom.Interop.Tests;

using static sqlite;

[TestClass]
public unsafe class BlobBackupSerializeTests
{
    [TestMethod]
    public void IncrementalBlobReadWriteReopenAndReadOnlyWork()
    {
        using var db = SqliteTestHelper.OpenMemory();
        SqliteTestHelper.ExecOk(db.Handle, "CREATE TABLE blobs (id INTEGER PRIMARY KEY, data BLOB);");

        using (var ins = SqliteTestHelper.Prepare(db.Handle, "INSERT INTO blobs (id, data) VALUES (?1, ?2)"))
        {
            Assert.AreEqual(SQLITE_OK, sqlite3_bind_int64(ins.Handle, 1, 101));
            Assert.AreEqual(SQLITE_OK, sqlite3_bind_zeroblob(ins.Handle, 2, 4096));
            Assert.AreEqual(SQLITE_DONE, sqlite3_step(ins.Handle));

            Assert.AreEqual(SQLITE_OK, sqlite3_reset(ins.Handle));
            Assert.AreEqual(SQLITE_OK, sqlite3_bind_int64(ins.Handle, 1, 202));
            Assert.AreEqual(SQLITE_OK, sqlite3_bind_zeroblob(ins.Handle, 2, 1024));
            Assert.AreEqual(SQLITE_DONE, sqlite3_step(ins.Handle));
        }

        // Open row 101 for incremental read/write
        var rc = sqlite3_blob_open(db.Handle, "main", "blobs", "data", 101, 1, out var blob);
        Assert.AreEqual(SQLITE_OK, rc, sqlite3_errmsg(db.Handle));
        try
        {
            Assert.AreEqual(4096, sqlite3_blob_bytes(blob));

            var header = "HEADER-BYTES-0123"u8.ToArray();
            var middle = new byte[256];
            for (var i = 0; i < middle.Length; i++)
            {
                middle[i] = (byte)((i * 7 + 13) & 0xFF);
            }
            var trailer = "TAIL-END"u8.ToArray();

            fixed (byte* pH = header)
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_blob_write(blob, pH, header.Length, 0));
            }
            fixed (byte* pM = middle)
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_blob_write(blob, pM, middle.Length, 1000));
            }
            fixed (byte* pT = trailer)
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_blob_write(blob, pT, trailer.Length, 4096 - trailer.Length));
            }

            // Read back slices and verify
            var readHeader = new byte[header.Length];
            var readMiddle = new byte[middle.Length];
            var readTrailer = new byte[trailer.Length];
            fixed (byte* pRH = readHeader)
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_blob_read(blob, pRH, readHeader.Length, 0));
            }
            fixed (byte* pRM = readMiddle)
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_blob_read(blob, pRM, readMiddle.Length, 1000));
            }
            fixed (byte* pRT = readTrailer)
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_blob_read(blob, pRT, readTrailer.Length, 4096 - trailer.Length));
            }

            CollectionAssert.AreEqual(header, readHeader);
            CollectionAssert.AreEqual(middle, readMiddle);
            CollectionAssert.AreEqual(trailer, readTrailer);

            // Reopen handle on row 202 without closing/re-allocating
            Assert.AreEqual(SQLITE_OK, sqlite3_blob_reopen(blob, 202));
            Assert.AreEqual(1024, sqlite3_blob_bytes(blob));

            var row2Chunk = "SECOND-ROW-PAYLOAD"u8.ToArray();
            fixed (byte* pR2 = row2Chunk)
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_blob_write(blob, pR2, row2Chunk.Length, 512));
            }

            var readRow2 = new byte[row2Chunk.Length];
            fixed (byte* pRR2 = readRow2)
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_blob_read(blob, pRR2, readRow2.Length, 512));
            }
            CollectionAssert.AreEqual(row2Chunk, readRow2);
        }
        finally
        {
            Assert.AreEqual(SQLITE_OK, sqlite3_blob_close(blob));
        }

        // Open row 202 read-only (flags = 0): reads succeed, writes fail with SQLITE_READONLY
        rc = sqlite3_blob_open(db.Handle, "main", "blobs", "data", 202, 0, out var roBlob);
        Assert.AreEqual(SQLITE_OK, rc);
        try
        {
            var probe = new byte[6];
            fixed (byte* pProbe = probe)
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_blob_read(roBlob, pProbe, probe.Length, 512));
                Assert.AreEqual("SECOND", Encoding.ASCII.GetString(probe));
                Assert.AreEqual(SQLITE_READONLY, sqlite3_blob_write(roBlob, pProbe, probe.Length, 0));
            }
        }
        finally
        {
            // sqlite3_blob_close returns the error code of the most recent failed operation (SQLITE_READONLY)
            var closeRc = sqlite3_blob_close(roBlob);
            Assert.IsTrue(closeRc is SQLITE_OK or SQLITE_READONLY, $"Unexpected sqlite3_blob_close rc={closeRc}");
        }

        // Cross-check via regular SQL query
        var fullRow1 = SqliteTestHelper.QuerySingleBlob(db.Handle, "SELECT data FROM blobs WHERE id = 101");
        Assert.IsNotNull(fullRow1);
        Assert.HasCount(4096, fullRow1);
        Assert.AreEqual("HEADER-BYTES-0123", Encoding.ASCII.GetString(fullRow1, 0, 17));
        Assert.AreEqual("TAIL-END", Encoding.ASCII.GetString(fullRow1, 4088, 8));
    }

    [TestMethod]
    public void OnlineBackupCopiesMemoryDbToFileAndMemoryDestinations()
    {
        using var tempDir = SqliteTestHelper.CreateTempDir("sqlite-backup");
        var backupFile = tempDir.Combine("backed_up.db");

        using var src = SqliteTestHelper.OpenMemory();
        SqliteTestHelper.ExecOk(src.Handle, """
            CREATE TABLE events (id INTEGER PRIMARY KEY, tag TEXT, payload TEXT);
            CREATE INDEX idx_events_tag ON events(tag);
            """);

        // Insert enough rows to span multiple SQLite pages so incremental stepping exercises multiple steps
        SqliteTestHelper.ExecOk(src.Handle, "BEGIN;");
        using (var ins = SqliteTestHelper.Prepare(src.Handle, "INSERT INTO events (id, tag, payload) VALUES (?1, ?2, ?3)"))
        {
            var filler = new string('Z', 256);
            for (var i = 1; i <= 400; i++)
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_bind_int64(ins.Handle, 1, i));
                Assert.AreEqual(SQLITE_OK, sqlite3_bind_text(ins.Handle, 2, $"tag-{i % 10}", -1, SQLITE_TRANSIENT));
                Assert.AreEqual(SQLITE_OK, sqlite3_bind_text(ins.Handle, 3, $"row-{i}-{filler}", -1, SQLITE_TRANSIENT));
                Assert.AreEqual(SQLITE_DONE, sqlite3_step(ins.Handle));
                Assert.AreEqual(SQLITE_OK, sqlite3_reset(ins.Handle));
            }
        }
        SqliteTestHelper.ExecOk(src.Handle, "COMMIT;");

        // 1) Incremental backup from in-memory DB to file-backed DB (5 pages per step)
        using (var destFileDb = SqliteTestHelper.OpenFile(backupFile))
        {
            var backup = sqlite3_backup_init(destFileDb.Handle, "main", src.Handle, "main");
            if (backup == default)
            {
                Assert.Fail($"sqlite3_backup_init failed: {sqlite3_errmsg(destFileDb.Handle)}");
            }
            try
            {
                var steps = 0;
                int stepRc;
                int totalPages = 0;
                int previousRemaining = int.MaxValue;
                do
                {
                    stepRc = sqlite3_backup_step(backup, 5);
                    Assert.IsTrue(stepRc is SQLITE_OK or SQLITE_DONE, $"Unexpected sqlite3_backup_step rc={stepRc}");
                    steps++;

                    totalPages = sqlite3_backup_pagecount(backup);
                    var remaining = sqlite3_backup_remaining(backup);
                    Assert.IsGreaterThan(0, totalPages);
                    Assert.IsGreaterThanOrEqualTo(0, remaining);
                    Assert.IsLessThanOrEqualTo(previousRemaining, remaining);
                    previousRemaining = remaining;
                }
                while (stepRc == SQLITE_OK);

                Assert.AreEqual(SQLITE_DONE, stepRc);
                Assert.AreEqual(0, sqlite3_backup_remaining(backup));
                Assert.IsGreaterThan(1, steps, $"Expected multi-step backup over {totalPages} pages.");
            }
            finally
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_backup_finish(backup));
            }
        }

        // Reopen file DB from disk and verify integrity and contents
        using (var verifyDb = SqliteTestHelper.OpenFile(backupFile, SQLITE_OPEN_READONLY))
        {
            Assert.AreEqual("ok", SqliteTestHelper.QuerySingleString(verifyDb.Handle, "PRAGMA integrity_check;"));
            Assert.AreEqual(400L, SqliteTestHelper.QuerySingleInt64(verifyDb.Handle, "SELECT COUNT(*) FROM events"));
            Assert.AreEqual(40L, SqliteTestHelper.QuerySingleInt64(verifyDb.Handle, "SELECT COUNT(*) FROM events WHERE tag = 'tag-7'"));
            StringAssert.StartsWith(SqliteTestHelper.QuerySingleString(verifyDb.Handle, "SELECT payload FROM events WHERE id = 250"), "row-250-ZZZ");
        }

        // 2) Full single-step backup from in-memory DB to another in-memory DB
        using var destMemDb = SqliteTestHelper.OpenMemory();
        {
            var backup = sqlite3_backup_init(destMemDb.Handle, "main", src.Handle, "main");
            Assert.AreNotEqual(default, backup);
            try
            {
                Assert.AreEqual(SQLITE_DONE, sqlite3_backup_step(backup, -1));
                Assert.AreEqual(0, sqlite3_backup_remaining(backup));
                Assert.IsGreaterThan(0, sqlite3_backup_pagecount(backup));
            }
            finally
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_backup_finish(backup));
            }
        }

        Assert.AreEqual(400L, SqliteTestHelper.QuerySingleInt64(destMemDb.Handle, "SELECT COUNT(*) FROM events"));
    }

    [TestMethod]
    public void SerializeAndDeserializeRoundTripWritableAndReadOnlyDatabases()
    {
        using var src = SqliteTestHelper.OpenMemory();
        SqliteTestHelper.ExecOk(src.Handle, """
            CREATE TABLE docs (id INTEGER PRIMARY KEY, title TEXT, data BLOB);
            INSERT INTO docs VALUES (1, 'First Document 🚀', X'DEADBEEF');
            INSERT INTO docs VALUES (2, 'Second Document', X'0102030405');
            """);

        var serializedPtr = sqlite3_serialize(src.Handle, "main", out var serializedSize, 0);
        Assert.IsTrue(serializedPtr != null, "sqlite3_serialize returned null");
        Assert.IsGreaterThan(16L, serializedSize);

        try
        {
            // Verify standard SQLite 3 header magic
            var magic = Encoding.ASCII.GetString(serializedPtr, 16);
            Assert.AreEqual("SQLite format 3\0", magic);

            // 1) Deserialize into a fresh writable/resizeable in-memory DB using a sqlite3_malloc64 copy
            using (var writableDb = SqliteTestHelper.OpenMemory())
            {
                var copyBuf = (byte*)sqlite3_malloc64((ulong)serializedSize);
                Assert.IsTrue(copyBuf != null);
                Buffer.MemoryCopy(serializedPtr, copyBuf, serializedSize, serializedSize);

                var rc = sqlite3_deserialize(
                    writableDb.Handle,
                    "main",
                    copyBuf,
                    serializedSize,
                    serializedSize,
                    (uint)(SQLITE_DESERIALIZE_FREEONCLOSE | SQLITE_DESERIALIZE_RESIZEABLE));
                if (rc != SQLITE_OK)
                {
                    // SQLITE_DESERIALIZE_FREEONCLOSE instructs SQLite to free copyBuf even on failure.
                    Assert.Fail($"sqlite3_deserialize (writable) failed with {rc}: {sqlite3_errmsg(writableDb.Handle)}");
                }

                Assert.AreEqual(2L, SqliteTestHelper.QuerySingleInt64(writableDb.Handle, "SELECT COUNT(*) FROM docs"));
                Assert.AreEqual("First Document 🚀", SqliteTestHelper.QuerySingleString(writableDb.Handle, "SELECT title FROM docs WHERE id = 1"));
                CollectionAssert.AreEqual(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }, SqliteTestHelper.QuerySingleBlob(writableDb.Handle, "SELECT data FROM docs WHERE id = 1"));

                // Verify the deserialized DB is independently writable and resizeable
                SqliteTestHelper.ExecOk(writableDb.Handle, $"INSERT INTO docs VALUES (3, '{new string('A', 8192)}', zeroblob(4096));");
                Assert.AreEqual(3L, SqliteTestHelper.QuerySingleInt64(writableDb.Handle, "SELECT COUNT(*) FROM docs"));
                Assert.AreEqual(2L, SqliteTestHelper.QuerySingleInt64(src.Handle, "SELECT COUNT(*) FROM docs"));
            }

            // 2) Deserialize with SQLITE_DESERIALIZE_READONLY -> reads succeed, writes fail with SQLITE_READONLY
            using (var roDb = SqliteTestHelper.OpenMemory())
            {
                var copyBuf = (byte*)sqlite3_malloc64((ulong)serializedSize);
                Assert.IsTrue(copyBuf != null);
                Buffer.MemoryCopy(serializedPtr, copyBuf, serializedSize, serializedSize);

                var rc = sqlite3_deserialize(
                    roDb.Handle,
                    "main",
                    copyBuf,
                    serializedSize,
                    serializedSize,
                    (uint)(SQLITE_DESERIALIZE_FREEONCLOSE | SQLITE_DESERIALIZE_READONLY));
                if (rc != SQLITE_OK)
                {
                    // SQLITE_DESERIALIZE_FREEONCLOSE instructs SQLite to free copyBuf even on failure.
                    Assert.Fail($"sqlite3_deserialize (readonly) failed with {rc}: {sqlite3_errmsg(roDb.Handle)}");
                }

                Assert.AreEqual(2L, SqliteTestHelper.QuerySingleInt64(roDb.Handle, "SELECT COUNT(*) FROM docs"));
                Assert.AreEqual(SQLITE_READONLY, sqlite3_exec(roDb.Handle, "INSERT INTO docs VALUES (99, 'fail', X'00');", null, out _));
            }
        }
        finally
        {
            sqlite3_free(serializedPtr);
        }
    }
}

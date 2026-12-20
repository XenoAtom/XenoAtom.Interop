// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static sqlite;

[TestClass]
public class BasicTests
{
    [TestMethod]
    public unsafe void ExecCreateInsertSelectDropRoundTrip()
    {
        using var tempDir = SqliteTestHelper.CreateTempDir("sqlite-basic");
        var dbFile = tempDir.Combine("test.db");

        // Create sqlite3 database using UTF-16 open
        var rc = sqlite3_open16(dbFile, out var db);
        if (rc != SQLITE_OK)
        {
            var msg = db != default ? sqlite3_errmsg(db) : sqlite3_errstr(rc);
            if (db != default)
            {
                _ = sqlite3_close(db);
            }
            Assert.Fail($"sqlite3_open16 failed with {rc}: {msg}");
        }
        try
        {
            var sql = """
                      CREATE TABLE COMPANY(
                      ID INT PRIMARY KEY     NOT NULL,
                      NAME           TEXT    NOT NULL,
                      AGE            INT     NOT NULL,
                      ADDRESS        CHAR(50),
                      SALARY         REAL );
                      """;

            rc = sqlite3_exec(db, sql, null, null, out var errMsgPtr);
            if (errMsgPtr != null)
            {
                sqlite3_free(errMsgPtr);
            }
            Assert.AreEqual(SQLITE_OK, rc);

            sql = """
                  INSERT INTO COMPANY (ID,NAME,AGE,ADDRESS,SALARY)
                  VALUES (1, 'Paul', 32, 'California', 20000.00 );
                  INSERT INTO COMPANY (ID,NAME,AGE,ADDRESS,SALARY)
                  VALUES (2, 'Allen', 25, 'Texas', 15000.00 );
                  """;
            rc = sqlite3_exec(db, sql, null, out var errMsg);
            Assert.AreEqual(SQLITE_OK, rc);
            Assert.IsNull(errMsg);

            sql = "SELECT * from COMPANY ORDER BY ID";
            var writer = new StringWriter();
            rc = sqlite3_exec(db, sql, columns =>
            {
                for (var i = 0; i < columns.Count; i++)
                {
                    var column = columns.GetColumnName(i);
                    var value = columns.GetColumnText(i);
                    writer.WriteLine($"{column} = {value}");
                }
                return 0;
            });
            Assert.AreEqual(SQLITE_OK, rc);

            var result = writer.ToString().ReplaceLineEndings("\n");
            Assert.AreEqual(
                "ID = 1\nNAME = Paul\nAGE = 32\nADDRESS = California\nSALARY = 20000.0\n" +
                "ID = 2\nNAME = Allen\nAGE = 25\nADDRESS = Texas\nSALARY = 15000.0\n",
                result);

            // Callback returning non-zero aborts execution with SQLITE_ABORT
            var rowsSeen = 0;
            rc = sqlite3_exec(db, sql, _ =>
            {
                rowsSeen++;
                return 1;
            }, out errMsg);
            Assert.AreEqual(SQLITE_ABORT, rc);
            Assert.AreEqual(1, rowsSeen);
            Assert.IsNotNull(errMsg);

            // Invalid SQL returns error message and frees native buffer cleanly
            rc = sqlite3_exec(db, "SELECT * FROM DOES_NOT_EXIST", null, out errMsg);
            Assert.AreEqual(SQLITE_ERROR, rc);
            Assert.IsNotNull(errMsg);
            StringAssert.Contains(errMsg, "DOES_NOT_EXIST");

            // Drop table
            rc = sqlite3_exec(db, "DROP TABLE COMPANY", null);
            Assert.AreEqual(SQLITE_OK, rc);
        }
        finally
        {
            rc = sqlite3_close(db);
            Assert.AreEqual(SQLITE_OK, rc);
        }
    }

    [TestMethod]
    public void ExecCallbackManagedExceptionPropagatesCleanly()
    {
        using var db = SqliteTestHelper.OpenMemory();
        SqliteTestHelper.ExecOk(db.Handle, "CREATE TABLE t (x INT); INSERT INTO t VALUES (1), (2), (3);");

        var rowsSeen = 0;
        var ex = Assert.ThrowsExactly<InvalidOperationException>(() =>
        {
            _ = sqlite3_exec(db.Handle, "SELECT x FROM t ORDER BY x", _ =>
            {
                rowsSeen++;
                throw new InvalidOperationException("callback boom");
            });
        });

        Assert.AreEqual("callback boom", ex.Message);
        Assert.AreEqual(1, rowsSeen);

        // Connection remains healthy and usable after callback exception
        Assert.AreEqual(3L, SqliteTestHelper.QuerySingleInt64(db.Handle, "SELECT COUNT(*) FROM t"));
    }
}

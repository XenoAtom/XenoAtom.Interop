// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static sqlite;

/// <summary>
/// The overloads that pass arguments to the variadic functions of SQLite. The tests check that SQLite received the values, not only that the call succeeds.
/// </summary>
[TestClass]
public unsafe class VariadicFunctionTests
{
    private static readonly List<(nint UserData, int Code, string? Message)> LogMessages = new();

    [TestMethod]
    public void DbConfigSetsAndReadsSwitch()
    {
        using var db = SqliteTestHelper.OpenMemory();

        foreach (var enabled in new[] { 1, 0, 1 })
        {
            Assert.AreEqual(SQLITE_OK, sqlite3_db_config(db.Handle, SQLITE_DBCONFIG_ENABLE_FKEY, enabled, out var result));
            Assert.AreEqual(enabled, result);
            Assert.AreEqual(enabled, SqliteTestHelper.QuerySingleInt64(db.Handle, "PRAGMA foreign_keys"));

            Assert.AreEqual(SQLITE_OK, sqlite3_db_config(db.Handle, SQLITE_DBCONFIG_ENABLE_FKEY, -1, out result));
            Assert.AreEqual(enabled, result);
        }
    }

    [TestMethod]
    public void DbConfigKnowsAllOptions()
    {
        var hasAllOptions = SqliteTestHelper.HasSqlite354();
        using var db = SqliteTestHelper.OpenMemory();
        foreach (var option in Enumerable.Range(SQLITE_DBCONFIG_ENABLE_FKEY, SQLITE_DBCONFIG_MAX - SQLITE_DBCONFIG_ENABLE_FKEY + 1))
        {
            // It throws for a new option of SQLite: extend the range of this overload if the option has the same arguments, or add an overload
            var rc = sqlite3_db_config(db.Handle, option, -1, out var result);
            if (rc == SQLITE_OK)
            {
                Assert.IsTrue(result is 0 or 1 || option == SQLITE_DBCONFIG_FP_DIGITS, $"Unexpected setting {result} for the option {option}");
            }
            else
            {
                Assert.IsFalse(hasAllOptions, $"The option {option} failed with {rc}");
            }
        }
    }

    [TestMethod]
    public void DbConfigSetsFloatingPointDigits()
    {
        if (!SqliteTestHelper.HasSqlite354())
        {
            Assert.Inconclusive("SQLITE_DBCONFIG_FP_DIGITS requires a more recent version of SQLite");
        }

        using var db = SqliteTestHelper.OpenMemory();
        Assert.AreEqual(SQLITE_OK, sqlite3_db_config(db.Handle, SQLITE_DBCONFIG_FP_DIGITS, 5, out var digits));
        Assert.AreEqual(5, digits);
        Assert.AreEqual("1.2346", SqliteTestHelper.QuerySingleString(db.Handle, "SELECT CAST(1.23456789 AS TEXT)"));

        Assert.AreEqual(SQLITE_OK, sqlite3_db_config(db.Handle, SQLITE_DBCONFIG_FP_DIGITS, 0, out digits));
        Assert.AreEqual(5, digits);
    }

    [TestMethod]
    public void DbConfigRenamesMainSchema()
    {
        var name = (byte*)Marshal.StringToCoTaskMemUTF8("renamed");
        try
        {
            using var db = SqliteTestHelper.OpenMemory();
            Assert.AreEqual(SQLITE_OK, sqlite3_db_config(db.Handle, SQLITE_DBCONFIG_MAINDBNAME, name));
            Assert.AreEqual("renamed", sqlite3_db_name(db.Handle, 0));
            SqliteTestHelper.ExecOk(db.Handle, "CREATE TABLE renamed.t (a)");
        }
        finally
        {
            Marshal.FreeCoTaskMem((nint)name);
        }
    }

    [TestMethod]
    public void DbConfigUsesLookasideBuffer()
    {
        const int slotSize = 512;
        const int slotCount = 32;
        var buffer = NativeMemory.AlignedAlloc(slotSize * slotCount, 8);
        try
        {
            using var db = SqliteTestHelper.OpenMemory();

            Assert.AreEqual(SQLITE_OK, sqlite3_db_config(db.Handle, SQLITE_DBCONFIG_LOOKASIDE, null, 0, 0));
            Assert.AreEqual(0, GetLookasideHits(db.Handle));

            new Span<byte>(buffer, slotSize * slotCount).Clear();
            Assert.AreEqual(SQLITE_OK, sqlite3_db_config(db.Handle, SQLITE_DBCONFIG_LOOKASIDE, buffer, slotSize, slotCount));
            Assert.IsGreaterThan(0, GetLookasideHits(db.Handle));
            Assert.IsTrue(new Span<byte>(buffer, slotSize * slotCount).ContainsAnyExcept((byte)0), "Expected SQLite to use the buffer");
        }
        finally
        {
            NativeMemory.AlignedFree(buffer);
        }
    }

    private static int GetLookasideHits(sqlite3 db)
    {
        Assert.AreEqual(1L, SqliteTestHelper.QuerySingleInt64(db, "SELECT 1"));
        Assert.AreEqual(SQLITE_OK, sqlite3_db_status(db, SQLITE_DBSTATUS_LOOKASIDE_HIT, out _, out var hits, 1));
        return hits;
    }

    [TestMethod]
    public void ConfigSetsInteger()
    {
        // The option cannot change while SQLite is initialized
        Assert.AreEqual(SQLITE_OK, sqlite3_initialize());
        Assert.AreEqual(SQLITE_MISUSE, sqlite3_config(SQLITE_CONFIG_MEMSTATUS, 0));

        Assert.IsFalse(IsMemoryCounted(0));
        Assert.IsTrue(IsMemoryCounted(1));

        static bool IsMemoryCounted(int memStatus)
        {
            Assert.AreEqual(SQLITE_OK, sqlite3_shutdown());
            Assert.AreEqual(SQLITE_OK, sqlite3_config(SQLITE_CONFIG_MEMSTATUS, memStatus));
            var before = sqlite3_memory_used();
            using var db = SqliteTestHelper.OpenMemory();
            return sqlite3_memory_used() > before;
        }
    }

    [TestMethod]
    public void ConfigSetsLogCallback()
    {
        // SQLite accepts this option while it is initialized since 3.42 only
        Assert.AreEqual(SQLITE_OK, sqlite3_shutdown());
        Assert.AreEqual(SQLITE_OK, sqlite3_config(SQLITE_CONFIG_LOG, &OnLog, (void*)42));
        try
        {
            LogMessages.Clear();
            sqlite3_log(SQLITE_NOTICE, "100%% sure");
            CollectionAssert.AreEqual(new[] { ((nint)42, SQLITE_NOTICE, (string?)"100% sure") }, LogMessages);
        }
        finally
        {
            Assert.AreEqual(SQLITE_OK, sqlite3_shutdown());
            Assert.AreEqual(SQLITE_OK, sqlite3_config(SQLITE_CONFIG_LOG, null, null));
        }

        LogMessages.Clear();
        sqlite3_log(SQLITE_NOTICE, "nobody reads it");
        Assert.IsEmpty(LogMessages);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnLog(void* userData, int code, byte* message) => LogMessages.Add(((nint)userData, code, SqliteTestHelper.ReadUtf8Pointer(message)));

    /// <summary>
    /// With the support of constraints, SQLite can ignore a conflict of the virtual table. Without it, the statement always fails.
    /// </summary>
    [TestMethod]
    [DataRow(0, SQLITE_CONSTRAINT)]
    [DataRow(1, SQLITE_OK)]
    public void VtabConfigSetsConstraintSupport(int value, int expectedResult)
    {
        // SQLite keeps the pointer to the module
        var module = (sqlite3_module*)NativeMemory.AllocZeroed((nuint)sizeof(sqlite3_module));
        try
        {
            module->xCreate = &OnConnectTable;
            module->xConnect = &OnConnectTable;
            module->xDisconnect = &OnDisconnectTable;
            module->xDestroy = &OnDisconnectTable;
            module->xUpdate = &OnUpdateTable;

            using var db = SqliteTestHelper.OpenMemory();
            Assert.AreEqual(SQLITE_OK, sqlite3_create_module(db.Handle, "conflicts", in *module, (void*)value));
            SqliteTestHelper.ExecOk(db.Handle, "CREATE VIRTUAL TABLE t USING conflicts");
            Assert.AreEqual(expectedResult, sqlite3_exec(db.Handle, "INSERT OR IGNORE INTO t VALUES (1)", null, out _));
        }
        finally
        {
            NativeMemory.Free(module);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnConnectTable(sqlite3 db, void* constraintSupport, int argc, byte** argv, sqlite3_vtab** table, byte** error)
    {
        *table = (sqlite3_vtab*)sqlite3_malloc(sizeof(sqlite3_vtab));
        **table = default;
        var rc = sqlite3_declare_vtab(db, "CREATE TABLE t (a)");
        return rc != SQLITE_OK ? rc : sqlite3_vtab_config(db, SQLITE_VTAB_CONSTRAINT_SUPPORT, (int)constraintSupport);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnDisconnectTable(sqlite3_vtab* table)
    {
        sqlite3_free(table);
        return SQLITE_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnUpdateTable(sqlite3_vtab* table, int argc, sqlite3_value* argv, long* rowId) => SQLITE_CONSTRAINT;

    [TestMethod]
    public void OverloadsRejectOptionsWithOtherArguments()
    {
        // The option is checked before the call, which does not need a connection
        Assert.Throws<ArgumentException>(() => sqlite3_db_config(default, SQLITE_DBCONFIG_MAINDBNAME, 1, out _));
        Assert.Throws<ArgumentException>(() => sqlite3_db_config(default, SQLITE_DBCONFIG_LOOKASIDE, 1, out _));
        Assert.Throws<ArgumentException>(() => sqlite3_db_config(default, SQLITE_DBCONFIG_MAX + 1, 1, out _));
        Assert.Throws<ArgumentException>(() => sqlite3_db_config(default, SQLITE_DBCONFIG_ENABLE_FKEY, null));
        Assert.Throws<ArgumentException>(() => sqlite3_db_config(default, SQLITE_DBCONFIG_ENABLE_FKEY, null, 0, 0));
        Assert.Throws<ArgumentException>(() => sqlite3_config(SQLITE_CONFIG_LOG, 1));
        Assert.Throws<ArgumentException>(() => sqlite3_config(SQLITE_CONFIG_MALLOC, 1));
        Assert.Throws<ArgumentException>(() => sqlite3_config(SQLITE_CONFIG_SQLLOG, null, null));
        Assert.Throws<ArgumentException>(() => sqlite3_vtab_config(default, SQLITE_VTAB_INNOCUOUS, 1));
    }
}

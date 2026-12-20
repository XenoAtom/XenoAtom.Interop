// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static sqlite;

[TestClass]
public unsafe class CallbacksAndHooksTests
{
    private sealed class FunctionAppState
    {
        public long Factor;
        public int Calls;
        public bool Destroyed;
        public Exception? UnexpectedError;
    }

    private sealed class CollationState
    {
        public int Comparisons;
        public bool Destroyed;
        public Exception? UnexpectedError;
    }

    private sealed class AuthorizerState
    {
        public readonly List<(int Action, string? Arg1, string? Arg2, string? DbName)> Events = new();
        public Exception? UnexpectedError;
    }

    private sealed class HookState
    {
        public int CommitCount;
        public int RollbackCount;
        public bool VetoNextCommit;
        public readonly List<(int Op, string? DbName, string? TableName, long RowId)> Updates = new();
        public Exception? UnexpectedError;
    }

    private sealed class BusyState
    {
        public int MaxRetries;
        public readonly List<int> SeenCounts = new();
        public Exception? UnexpectedError;
    }

    private sealed class TraceState
    {
        public readonly List<string> Statements = new();
        public readonly List<long> ProfileNanos = new();
        public int RowCount;
        public int CloseCount;
        public Exception? UnexpectedError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SumSquaresContext
    {
        public long SumOfSquares;
        public long Count;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDestroyFunctionState(void* pApp)
    {
        if (pApp == null)
        {
            return;
        }

        var handle = GCHandle.FromIntPtr((nint)pApp);
        if (handle.Target is FunctionAppState state)
        {
            state.Destroyed = true;
        }
        handle.Free();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ScalarWeightedSum(sqlite3_context ctx, int argc, sqlite3_value* argv)
    {
        var pApp = sqlite3_user_data(ctx);
        var state = pApp != null ? GCHandle.FromIntPtr((nint)pApp).Target as FunctionAppState : null;
        try
        {
            if (argc != 2)
            {
                sqlite3_result_error(ctx, "weighted_sum expects 2 arguments", -1);
                return;
            }

            if (sqlite3_value_type(argv[0]) == SQLITE_NULL || sqlite3_value_type(argv[1]) == SQLITE_NULL)
            {
                sqlite3_result_null(ctx);
                return;
            }

            var a = sqlite3_value_int64(argv[0]);
            var b = sqlite3_value_int64(argv[1]);
            var factor = state?.Factor ?? 1;
            if (state is not null)
            {
                state.Calls++;
            }

            sqlite3_result_int64(ctx, (a + b) * factor);
        }
        catch (Exception ex)
        {
            if (state is not null)
            {
                state.UnexpectedError ??= ex;
            }
            sqlite3_result_error(ctx, "managed exception", -1);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ScalarHypot(sqlite3_context ctx, int argc, sqlite3_value* argv)
    {
        try
        {
            var a = sqlite3_value_double(argv[0]);
            var b = sqlite3_value_double(argv[1]);
            sqlite3_result_double(ctx, Math.Sqrt(a * a + b * b));
        }
        catch
        {
            sqlite3_result_error(ctx, "managed exception", -1);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ScalarShoutUtf8AndUtf16Check(sqlite3_context ctx, int argc, sqlite3_value* argv)
    {
        try
        {
            var ptr = sqlite3_value_text(argv[0]);
            var len = sqlite3_value_bytes(argv[0]);
            var textUtf8 = ptr == null ? string.Empty : Encoding.UTF8.GetString(ptr, len);

            // Verify sqlite3_value_text16, text16le, and text16be all decode accurately without freeing SQLite memory
            var textUtf16 = sqlite3_value_text16(argv[0]);
            var textUtf16Le = sqlite3_value_text16le(argv[0]);
            var textUtf16Be = sqlite3_value_text16be(argv[0]);
            if (textUtf8 != textUtf16 || textUtf8 != textUtf16Le || textUtf8 != textUtf16Be)
            {
                sqlite3_result_error(ctx, "UTF-8/UTF-16/UTF-16LE/UTF-16BE mismatch", -1);
                return;
            }

            var output = $"[{textUtf8.ToUpperInvariant()}]";
            sqlite3_result_text(ctx, output, -1, SQLITE_TRANSIENT);
        }
        catch
        {
            sqlite3_result_error(ctx, "managed exception", -1);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ScalarXorBlob(sqlite3_context ctx, int argc, sqlite3_value* argv)
    {
        try
        {
            var ptr = (byte*)sqlite3_value_blob(argv[0]);
            var len = sqlite3_value_bytes(argv[0]);
            if (ptr == null || len == 0)
            {
                sqlite3_result_blob(ctx, null, 0, SQLITE_STATIC);
                return;
            }

            var copy = new byte[len];
            for (var i = 0; i < len; i++)
            {
                copy[i] = (byte)(ptr[i] ^ 0xA5);
            }

            fixed (byte* outPtr = copy)
            {
                sqlite3_result_blob(ctx, outPtr, copy.Length, SQLITE_TRANSIENT);
            }
        }
        catch
        {
            sqlite3_result_error(ctx, "managed exception", -1);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ScalarAlwaysFail(sqlite3_context ctx, int argc, sqlite3_value* argv)
    {
        sqlite3_result_error(ctx, "custom domain failure", -1);
        sqlite3_result_error_code(ctx, SQLITE_CONSTRAINT_FUNCTION);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ScalarJoinWithSqliteStr(sqlite3_context ctx, int argc, sqlite3_value* argv)
    {
        try
        {
            var db = sqlite3_context_db_handle(ctx);
            var str = sqlite3_str_new(db);
            sqlite3_str_appendall(str, "joined:");
            for (var i = 0; i < argc; i++)
            {
                if (i > 0)
                {
                    sqlite3_str_appendchar(str, 1, (byte)'|');
                }

                var ptr = sqlite3_value_text(argv[i]);
                var len = sqlite3_value_bytes(argv[i]);
                if (ptr != null && len > 0)
                {
                    sqlite3_str_append(str, ptr, len);
                }
            }

            // Transfers ownership and frees the sqlite3_str object (SQLite 3.54+)
            sqlite3_result_str(ctx, str, SQLITE_FINISH);
        }
        catch
        {
            sqlite3_result_error(ctx, "managed exception", -1);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void AggregateSumSquaresStep(sqlite3_context ctx, int argc, sqlite3_value* argv)
    {
        try
        {
            if (sqlite3_value_type(argv[0]) == SQLITE_NULL)
            {
                return;
            }

            var agg = (SumSquaresContext*)sqlite3_aggregate_context(ctx, sizeof(SumSquaresContext));
            if (agg == null)
            {
                sqlite3_result_error_nomem(ctx);
                return;
            }

            var v = sqlite3_value_int64(argv[0]);
            agg->SumOfSquares += v * v;
            agg->Count++;
        }
        catch
        {
            sqlite3_result_error(ctx, "managed exception", -1);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void AggregateSumSquaresFinal(sqlite3_context ctx)
    {
        try
        {
            // Pass 0 so SQLite does not allocate a brand-new context for empty groups
            var agg = (SumSquaresContext*)sqlite3_aggregate_context(ctx, 0);
            if (agg == null || agg->Count == 0)
            {
                sqlite3_result_null(ctx);
                return;
            }

            sqlite3_result_int64(ctx, agg->SumOfSquares);
        }
        catch
        {
            sqlite3_result_error(ctx, "managed exception", -1);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int LengthThenLexCollation(void* pArg, int len1, void* p1, int len2, void* p2)
    {
        var state = pArg != null ? GCHandle.FromIntPtr((nint)pArg).Target as CollationState : null;
        try
        {
            if (state is not null)
            {
                state.Comparisons++;
            }

            var s1 = Encoding.UTF8.GetString((byte*)p1, len1);
            var s2 = Encoding.UTF8.GetString((byte*)p2, len2);

            var cmp = s1.Length.CompareTo(s2.Length);
            if (cmp != 0)
            {
                return cmp;
            }

            return string.CompareOrdinal(s1, s2);
        }
        catch (Exception ex)
        {
            if (state is not null)
            {
                state.UnexpectedError ??= ex;
            }
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDestroyCollationState(void* pArg)
    {
        if (pArg == null)
        {
            return;
        }

        var handle = GCHandle.FromIntPtr((nint)pArg);
        if (handle.Target is CollationState state)
        {
            state.Destroyed = true;
        }
        handle.Free();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnAuthorize(void* pUserData, int actionCode, byte* arg1, byte* arg2, byte* dbName, byte* triggerName)
    {
        var state = pUserData != null ? GCHandle.FromIntPtr((nint)pUserData).Target as AuthorizerState : null;
        try
        {
            var s1 = SqliteTestHelper.ReadUtf8Pointer(arg1);
            var s2 = SqliteTestHelper.ReadUtf8Pointer(arg2);
            var sDb = SqliteTestHelper.ReadUtf8Pointer(dbName);

            state?.Events.Add((actionCode, s1, s2, sDb));

            if (actionCode == SQLITE_DROP_TABLE)
            {
                return SQLITE_DENY;
            }

            if (actionCode == SQLITE_DELETE && string.Equals(s1, "vault", StringComparison.OrdinalIgnoreCase))
            {
                return SQLITE_DENY;
            }

            if (actionCode == SQLITE_READ && string.Equals(s2, "secret", StringComparison.OrdinalIgnoreCase))
            {
                return SQLITE_IGNORE;
            }

            return SQLITE_OK;
        }
        catch (Exception ex)
        {
            if (state is not null)
            {
                state.UnexpectedError ??= ex;
            }
            return SQLITE_DENY;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnCommitHook(void* pArg)
    {
        var state = pArg != null ? GCHandle.FromIntPtr((nint)pArg).Target as HookState : null;
        try
        {
            if (state is null)
            {
                return 0;
            }

            state.CommitCount++;
            if (state.VetoNextCommit)
            {
                state.VetoNextCommit = false;
                return 1; // Non-zero converts COMMIT into ROLLBACK
            }

            return 0;
        }
        catch (Exception ex)
        {
            if (state is not null)
            {
                state.UnexpectedError ??= ex;
            }
            return 1;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnRollbackHook(void* pArg)
    {
        var state = pArg != null ? GCHandle.FromIntPtr((nint)pArg).Target as HookState : null;
        try
        {
            if (state is not null)
            {
                state.RollbackCount++;
            }
        }
        catch (Exception ex)
        {
            if (state is not null)
            {
                state.UnexpectedError ??= ex;
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnUpdateHook(void* pArg, int op, byte* dbName, byte* tableName, long rowid)
    {
        var state = pArg != null ? GCHandle.FromIntPtr((nint)pArg).Target as HookState : null;
        try
        {
            state?.Updates.Add((
                op,
                SqliteTestHelper.ReadUtf8Pointer(dbName),
                SqliteTestHelper.ReadUtf8Pointer(tableName),
                rowid));
        }
        catch (Exception ex)
        {
            if (state is not null)
            {
                state.UnexpectedError ??= ex;
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnBusy(void* pArg, int count)
    {
        var state = pArg != null ? GCHandle.FromIntPtr((nint)pArg).Target as BusyState : null;
        try
        {
            if (state is null)
            {
                return 0;
            }

            state.SeenCounts.Add(count);
            return count < state.MaxRetries ? 1 : 0;
        }
        catch (Exception ex)
        {
            if (state is not null)
            {
                state.UnexpectedError ??= ex;
            }
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnTrace(uint traceEvent, void* pCtx, void* p, void* x)
    {
        var state = pCtx != null ? GCHandle.FromIntPtr((nint)pCtx).Target as TraceState : null;
        try
        {
            if (state is null)
            {
                return 0;
            }

            if (traceEvent == (uint)SQLITE_TRACE_STMT)
            {
                var sql = SqliteTestHelper.ReadUtf8Pointer((byte*)x);
                if (sql is not null)
                {
                    state.Statements.Add(sql);
                }
            }
            else if (traceEvent == (uint)SQLITE_TRACE_ROW)
            {
                state.RowCount++;
            }
            else if (traceEvent == (uint)SQLITE_TRACE_PROFILE)
            {
                if (x != null)
                {
                    state.ProfileNanos.Add(*(long*)x);
                }
            }
            else if (traceEvent == (uint)SQLITE_TRACE_CLOSE)
            {
                state.CloseCount++;
            }
        }
        catch (Exception ex)
        {
            if (state is not null)
            {
                state.UnexpectedError ??= ex;
            }
        }

        return 0;
    }

    [TestMethod]
    public void CustomScalarFunctionsAndDestroyCallbackWork()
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

        var appState = new FunctionAppState { Factor = 10 };
        GCHandle appHandle = default;
        try
        {
            appHandle = GCHandle.Alloc(appState);
            // Register weighted_sum with xDestroy so SQLite frees appHandle when DB closes
            rc = sqlite3_create_function_v2(
                db,
                "weighted_sum",
                2,
                SQLITE_UTF8 | SQLITE_DETERMINISTIC,
                (void*)GCHandle.ToIntPtr(appHandle),
                &ScalarWeightedSum,
                null,
                null,
                &OnDestroyFunctionState);
            Assert.AreEqual(SQLITE_OK, rc);

            Assert.AreEqual(SQLITE_OK, sqlite3_create_function_v2(db, "my_hypot", 2, SQLITE_UTF8 | SQLITE_DETERMINISTIC, null, &ScalarHypot, null, null, null));
            Assert.AreEqual(SQLITE_OK, sqlite3_create_function_v2(db, "shout", 1, SQLITE_UTF8 | SQLITE_DETERMINISTIC, null, &ScalarShoutUtf8AndUtf16Check, null, null, null));
            Assert.AreEqual(SQLITE_OK, sqlite3_create_function_v2(db, "xor_blob", 1, SQLITE_UTF8 | SQLITE_DETERMINISTIC, null, &ScalarXorBlob, null, null, null));
            Assert.AreEqual(SQLITE_OK, sqlite3_create_function_v2(db, "always_fail", 0, SQLITE_UTF8, null, &ScalarAlwaysFail, null, null, null));

            Assert.AreEqual(70L, SqliteTestHelper.QuerySingleInt64(db, "SELECT weighted_sum(3, 4)"));
            Assert.AreEqual(1, appState.Calls);

            using (var nullStmt = SqliteTestHelper.Prepare(db, "SELECT weighted_sum(3, NULL)"))
            {
                Assert.AreEqual(SQLITE_ROW, sqlite3_step(nullStmt.Handle));
                Assert.AreEqual(SQLITE_NULL, sqlite3_column_type(nullStmt.Handle, 0));
            }

            Assert.AreEqual(5.0, SqliteTestHelper.QuerySingleDouble(db, "SELECT my_hypot(3.0, 4.0)"), 1e-12);
            Assert.AreEqual("[CAFÉ 🚀]", SqliteTestHelper.QuerySingleString(db, "SELECT shout('café 🚀')"));

            var xored = SqliteTestHelper.QuerySingleBlob(db, "SELECT xor_blob(X'00FF5AA5')");
            CollectionAssert.AreEqual(new byte[] { 0xA5, 0x5A, 0xFF, 0x00 }, xored);

            // Custom error message and extended error code
            Assert.AreEqual(SQLITE_OK, sqlite3_extended_result_codes(db, 1));
            using (var errStmt = SqliteTestHelper.Prepare(db, "SELECT always_fail()"))
            {
                Assert.AreEqual(SQLITE_CONSTRAINT_FUNCTION, sqlite3_step(errStmt.Handle));
                StringAssert.Contains(sqlite3_errmsg(db), "custom domain failure");
            }

            // Dynamic string builder API (sqlite3_str_*) works on all versions
            var str = sqlite3_str_new(db);
            sqlite3_str_appendall(str, "hello");
            sqlite3_str_appendchar(str, 3, (byte)'!');
            Assert.AreEqual(SQLITE_OK, sqlite3_str_errcode(str));
            Assert.AreEqual(8, sqlite3_str_length(str));
            var builtPtr = sqlite3_str_finish(str);
            Assert.IsTrue(builtPtr != null);
            try
            {
                Assert.AreEqual("hello!!!", Marshal.PtrToStringUTF8((nint)builtPtr));
            }
            finally
            {
                sqlite3_free(builtPtr);
            }

            // SQLite 3.54+ sqlite3_result_str with SQLITE_FINISH
            if (SqliteTestHelper.HasSqlite354())
            {
                Assert.AreEqual(SQLITE_OK, sqlite3_create_function_v2(
                    db,
                    "join_str",
                    -1,
                    SQLITE_UTF8 | SQLITE_DETERMINISTIC,
                    null,
                    &ScalarJoinWithSqliteStr,
                    null,
                    null,
                    null));

                Assert.AreEqual(
                    "joined:alpha|β|🚀",
                    SqliteTestHelper.QuerySingleString(db, "SELECT join_str('alpha', 'β', '🚀')"));
            }

            Assert.IsNull(appState.UnexpectedError);
            Assert.IsFalse(appState.Destroyed);
        }
        finally
        {
            Assert.AreEqual(SQLITE_OK, sqlite3_close(db));
            if (!appState.Destroyed && appHandle.IsAllocated)
            {
                appHandle.Free();
            }
        }

        Assert.IsTrue(appState.Destroyed, "Expected xDestroy callback to be invoked on sqlite3_close.");
    }

    [TestMethod]
    public void CustomAggregateFunctionHandlesGroupsAndEmptySet()
    {
        using var db = SqliteTestHelper.OpenMemory();
        Assert.AreEqual(SQLITE_OK, sqlite3_create_function_v2(
            db.Handle,
            "sum_squares",
            1,
            SQLITE_UTF8 | SQLITE_DETERMINISTIC,
            null,
            null,
            &AggregateSumSquaresStep,
            &AggregateSumSquaresFinal,
            null));

        SqliteTestHelper.ExecOk(db.Handle, """
            CREATE TABLE nums (grp TEXT, val INT);
            INSERT INTO nums VALUES ('a', 2), ('a', 3), ('a', NULL), ('b', 4), ('b', 5);
            """);

        using (var stmt = SqliteTestHelper.Prepare(db.Handle, "SELECT grp, sum_squares(val) FROM nums GROUP BY grp ORDER BY grp"))
        {
            Assert.AreEqual(SQLITE_ROW, sqlite3_step(stmt.Handle));
            Assert.AreEqual("a", SqliteTestHelper.ReadColumnUtf8(stmt.Handle, 0));
            Assert.AreEqual(13L, sqlite3_column_int64(stmt.Handle, 1)); // 2^2 + 3^2

            Assert.AreEqual(SQLITE_ROW, sqlite3_step(stmt.Handle));
            Assert.AreEqual("b", SqliteTestHelper.ReadColumnUtf8(stmt.Handle, 0));
            Assert.AreEqual(41L, sqlite3_column_int64(stmt.Handle, 1)); // 4^2 + 5^2

            Assert.AreEqual(SQLITE_DONE, sqlite3_step(stmt.Handle));
        }

        // Empty result set returns NULL without allocating aggregate state
        using (var emptyStmt = SqliteTestHelper.Prepare(db.Handle, "SELECT sum_squares(val) FROM nums WHERE grp = 'none'"))
        {
            Assert.AreEqual(SQLITE_ROW, sqlite3_step(emptyStmt.Handle));
            Assert.AreEqual(SQLITE_NULL, sqlite3_column_type(emptyStmt.Handle, 0));
        }
    }

    [TestMethod]
    public void CustomCollationOrdersRowsAndInvokesDestroy()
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

        var state = new CollationState();
        GCHandle handle = default;
        try
        {
            handle = GCHandle.Alloc(state);
            rc = sqlite3_create_collation_v2(
                db,
                "LEN_LEX",
                SQLITE_UTF8,
                (void*)GCHandle.ToIntPtr(handle),
                &LengthThenLexCollation,
                &OnDestroyCollationState);
            Assert.AreEqual(SQLITE_OK, rc);

            SqliteTestHelper.ExecOk(db, """
                CREATE TABLE words (w TEXT);
                INSERT INTO words VALUES ('banana'), ('fig'), ('apple'), ('kiwi'), ('a'), ('pear');
                """);

            var ordered = new List<string>();
            using (var stmt = SqliteTestHelper.Prepare(db, "SELECT w FROM words ORDER BY w COLLATE LEN_LEX"))
            {
                while (sqlite3_step(stmt.Handle) == SQLITE_ROW)
                {
                    ordered.Add(SqliteTestHelper.ReadColumnUtf8(stmt.Handle, 0)!);
                }
            }

            CollectionAssert.AreEqual(new[] { "a", "fig", "kiwi", "pear", "apple", "banana" }, ordered);
            Assert.IsGreaterThan(0, state.Comparisons);
            Assert.IsNull(state.UnexpectedError);
        }
        finally
        {
            Assert.AreEqual(SQLITE_OK, sqlite3_close(db));
            if (!state.Destroyed && handle.IsAllocated)
            {
                handle.Free();
            }
        }

        Assert.IsTrue(state.Destroyed, "Expected collation xDestroy callback to be invoked on sqlite3_close.");
    }

    [TestMethod]
    public void AuthorizerDeniesDropAndDeleteAndIgnoresSecretColumn()
    {
        using var db = SqliteTestHelper.OpenMemory();
        SqliteTestHelper.ExecOk(db.Handle, """
            CREATE TABLE vault (id INTEGER PRIMARY KEY, label TEXT, secret TEXT);
            INSERT INTO vault VALUES (1, 'public-info', 'top-secret-42');
            """);

        var state = new AuthorizerState();
        var handle = GCHandle.Alloc(state);
        try
        {
            Assert.AreEqual(SQLITE_OK, sqlite3_set_authorizer(db.Handle, &OnAuthorize, (void*)GCHandle.ToIntPtr(handle)));

            // DROP TABLE is denied with SQLITE_AUTH
            var dropRc = sqlite3_exec(db.Handle, "DROP TABLE vault;", null, out _);
            Assert.AreEqual(SQLITE_AUTH, dropRc);

            // DELETE is denied with SQLITE_AUTH
            var delRc = sqlite3_exec(db.Handle, "DELETE FROM vault WHERE id = 1;", null, out _);
            Assert.AreEqual(SQLITE_AUTH, delRc);

            // SELECT is allowed, but 'secret' column is masked to NULL via SQLITE_IGNORE
            using (var stmt = SqliteTestHelper.Prepare(db.Handle, "SELECT label, secret FROM vault WHERE id = 1"))
            {
                Assert.AreEqual(SQLITE_ROW, sqlite3_step(stmt.Handle));
                Assert.AreEqual("public-info", SqliteTestHelper.ReadColumnUtf8(stmt.Handle, 0));
                Assert.AreEqual(SQLITE_NULL, sqlite3_column_type(stmt.Handle, 1));
            }

            Assert.IsTrue(state.Events.Any(e => e.Action == SQLITE_DROP_TABLE && e.Arg1 == "vault"));
            Assert.IsTrue(state.Events.Any(e => e.Action == SQLITE_DELETE && e.Arg1 == "vault"));
            Assert.IsNull(state.UnexpectedError);

            // Clear authorizer -> secret is visible and DELETE/DROP succeed
            Assert.AreEqual(SQLITE_OK, sqlite3_set_authorizer(db.Handle, null, null));
            Assert.AreEqual("top-secret-42", SqliteTestHelper.QuerySingleString(db.Handle, "SELECT secret FROM vault WHERE id = 1"));
            SqliteTestHelper.ExecOk(db.Handle, "DELETE FROM vault WHERE id = 1; DROP TABLE vault;");
        }
        finally
        {
            _ = sqlite3_set_authorizer(db.Handle, null, null);
            handle.Free();
        }
    }

    [TestMethod]
    public void CommitRollbackAndUpdateHooksTrackMutationsAndVetoCommits()
    {
        using var db = SqliteTestHelper.OpenMemory();
        SqliteTestHelper.ExecOk(db.Handle, "CREATE TABLE audit (id INTEGER PRIMARY KEY, name TEXT);");

        var state = new HookState();
        var handle = GCHandle.Alloc(state);
        var statePtr = (void*)GCHandle.ToIntPtr(handle);
        try
        {
            _ = sqlite3_commit_hook(db.Handle, &OnCommitHook, statePtr);
            _ = sqlite3_rollback_hook(db.Handle, &OnRollbackHook, statePtr);
            _ = sqlite3_update_hook(db.Handle, &OnUpdateHook, statePtr);

            // Normal INSERT, UPDATE, DELETE each trigger update + commit hooks
            SqliteTestHelper.ExecOk(db.Handle, "INSERT INTO audit VALUES (10, 'alpha');");
            SqliteTestHelper.ExecOk(db.Handle, "UPDATE audit SET name = 'beta' WHERE id = 10;");
            SqliteTestHelper.ExecOk(db.Handle, "DELETE FROM audit WHERE id = 10;");

            Assert.AreEqual(3, state.CommitCount);
            Assert.AreEqual(0, state.RollbackCount);
            Assert.HasCount(3, state.Updates);
            Assert.AreEqual((SQLITE_INSERT, "main", "audit", 10L), state.Updates[0]);
            Assert.AreEqual((SQLITE_UPDATE, "main", "audit", 10L), state.Updates[1]);
            Assert.AreEqual((SQLITE_DELETE, "main", "audit", 10L), state.Updates[2]);

            // Explicit rollback invokes rollback hook
            SqliteTestHelper.ExecOk(db.Handle, "BEGIN; INSERT INTO audit VALUES (20, 'rolled'); ROLLBACK;");
            Assert.AreEqual(1, state.RollbackCount);
            Assert.AreEqual(0L, SqliteTestHelper.QuerySingleInt64(db.Handle, "SELECT COUNT(*) FROM audit"));

            // Commit hook veto converts COMMIT into SQLITE_CONSTRAINT_COMMITHOOK and invokes rollback hook
            Assert.AreEqual(SQLITE_OK, sqlite3_extended_result_codes(db.Handle, 1));
            state.VetoNextCommit = true;
            var rc = sqlite3_exec(db.Handle, "BEGIN; INSERT INTO audit VALUES (30, 'vetoed'); COMMIT;", null, out _);
            Assert.AreEqual(SQLITE_CONSTRAINT_COMMITHOOK, rc);
            Assert.AreEqual(4, state.CommitCount);
            Assert.AreEqual(2, state.RollbackCount);
            Assert.AreEqual(0L, SqliteTestHelper.QuerySingleInt64(db.Handle, "SELECT COUNT(*) FROM audit"));

            Assert.IsNull(state.UnexpectedError);
        }
        finally
        {
            _ = sqlite3_commit_hook(db.Handle, null, null);
            _ = sqlite3_rollback_hook(db.Handle, null, null);
            _ = sqlite3_update_hook(db.Handle, null, null);
            handle.Free();
        }
    }

    [TestMethod]
    public void BusyHandlerAndBusyTimeoutHandleLockContention()
    {
        using var tempDir = SqliteTestHelper.CreateTempDir("sqlite-busy");
        var dbPath = tempDir.Combine("busy.db");

        using var db1 = SqliteTestHelper.OpenFile(dbPath);
        SqliteTestHelper.ExecOk(db1.Handle, "CREATE TABLE locktest (id INTEGER PRIMARY KEY, val INT);");

        using var db2 = SqliteTestHelper.OpenFile(dbPath);

        // Connection 1 holds an exclusive write lock and has a busy timeout for clean commit
        Assert.AreEqual(SQLITE_OK, sqlite3_busy_timeout(db1.Handle, 5000));
        SqliteTestHelper.ExecOk(db1.Handle, "BEGIN EXCLUSIVE; INSERT INTO locktest VALUES (1, 100);");

        // 1) Custom busy handler on Connection 2 retries 3 times then gives up -> SQLITE_BUSY
        var busyState = new BusyState { MaxRetries = 3 };
        var busyHandle = GCHandle.Alloc(busyState);
        try
        {
            Assert.AreEqual(SQLITE_OK, sqlite3_busy_handler(db2.Handle, &OnBusy, (void*)GCHandle.ToIntPtr(busyHandle)));
            var rc = sqlite3_exec(db2.Handle, "BEGIN IMMEDIATE;", null, out _);
            Assert.AreEqual(SQLITE_BUSY, rc);
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, busyState.SeenCounts);
            Assert.IsNull(busyState.UnexpectedError);
        }
        finally
        {
            _ = sqlite3_busy_handler(db2.Handle, null, null);
            busyHandle.Free();
        }

        // 2) Built-in busy_timeout fails after short timeout while lock is still held
        Assert.AreEqual(SQLITE_OK, sqlite3_busy_timeout(db2.Handle, 25));
        Assert.AreEqual(SQLITE_BUSY, sqlite3_exec(db2.Handle, "BEGIN IMMEDIATE;", null, out _));

        // 3) Once db1 releases lock asynchronously, db2 with generous busy_timeout succeeds
        Assert.AreEqual(SQLITE_OK, sqlite3_busy_timeout(db2.Handle, 5000));
        var releaseTask = Task.Run(() =>
        {
            Thread.Sleep(50);
            SqliteTestHelper.ExecOk(db1.Handle, "COMMIT;");
        });

        try
        {
            SqliteTestHelper.ExecOk(db2.Handle, "BEGIN IMMEDIATE; INSERT INTO locktest VALUES (2, 200); COMMIT;");
        }
        finally
        {
            releaseTask.GetAwaiter().GetResult();
        }

        Assert.AreEqual(2L, SqliteTestHelper.QuerySingleInt64(db2.Handle, "SELECT COUNT(*) FROM locktest"));
    }

    [TestMethod]
    public void TraceV2CapturesStatementRowProfileAndCloseEvents()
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

        var state = new TraceState();
        GCHandle handle = default;
        try
        {
            handle = GCHandle.Alloc(state);
            var mask = (uint)(SQLITE_TRACE_STMT | SQLITE_TRACE_PROFILE | SQLITE_TRACE_ROW | SQLITE_TRACE_CLOSE);
            Assert.AreEqual(SQLITE_OK, sqlite3_trace_v2(db, mask, &OnTrace, (void*)GCHandle.ToIntPtr(handle)));

            SqliteTestHelper.ExecOk(db, "CREATE TABLE t (x INT); INSERT INTO t VALUES (1), (2), (3);");

            var rowsBeforeSelect = state.RowCount;
            using (var stmt = SqliteTestHelper.Prepare(db, "SELECT x FROM t ORDER BY x"))
            {
                var count = 0;
                while (sqlite3_step(stmt.Handle) == SQLITE_ROW)
                {
                    count++;
                }
                Assert.AreEqual(3, count);
            }
            Assert.AreEqual(3, state.RowCount - rowsBeforeSelect);
        }
        finally
        {
            // Close BEFORE freeing GCHandle so SQLITE_TRACE_CLOSE can safely record into state
            Assert.AreEqual(SQLITE_OK, sqlite3_close(db));
            if (handle.IsAllocated)
            {
                handle.Free();
            }
        }

        Assert.IsNull(state.UnexpectedError);
        Assert.IsTrue(state.Statements.Any(s => s.Contains("SELECT x FROM t ORDER BY x", StringComparison.Ordinal)));
        Assert.IsGreaterThanOrEqualTo(3, state.RowCount);
        Assert.IsNotEmpty(state.ProfileNanos);
        Assert.IsTrue(state.ProfileNanos.All(ns => ns >= 0));
        Assert.AreEqual(1, state.CloseCount);
    }
}

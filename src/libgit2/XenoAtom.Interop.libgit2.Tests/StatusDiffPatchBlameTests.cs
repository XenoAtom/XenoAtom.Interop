// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using static XenoAtom.Interop.libgit2;

namespace XenoAtom.Interop.Tests;

[TestClass]
public class StatusDiffPatchBlameTests : TestBase
{
    private sealed class DiffCollector
    {
        public List<(string Path, git_delta_t Status, float Progress)> Files { get; } = new();
        public List<(int OldStart, int OldLines, int NewStart, int NewLines, string Header)> Hunks { get; } = new();
        public List<(char Origin, int OldLineNo, int NewLineNo, string Content)> Lines { get; } = new();
        public bool StopAfterFirstFile { get; init; }
        public Exception? Exception { get; set; }
    }

    private sealed class StatusCollector
    {
        public Dictionary<string, git_status_t> Entries { get; } = new(StringComparer.Ordinal);
        public Exception? Exception { get; set; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe int DiffFileCallback(git_diff_delta* delta, float progress, void* payload)
    {
        var collector = (DiffCollector)GCHandle.FromIntPtr((nint)payload).Target!;
        try
        {
            var path = delta->new_file.path_string ?? delta->old_file.path_string ?? string.Empty;
            collector.Files.Add((path, delta->status, progress));
            return collector.StopAfterFirstFile ? (int)GIT_EUSER : 0;
        }
        catch (Exception ex)
        {
            collector.Exception = ex;
            return (int)GIT_EUSER;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe int DiffHunkCallback(git_diff_delta* delta, git_diff_hunk* hunk, void* payload)
    {
        var collector = (DiffCollector)GCHandle.FromIntPtr((nint)payload).Target!;
        try
        {
            var header = LibGit2Helper.UnmanagedUtf8StringToString(hunk->header, (int)hunk->header_len) ?? string.Empty;
            collector.Hunks.Add((hunk->old_start, hunk->old_lines, hunk->new_start, hunk->new_lines, header));
            return 0;
        }
        catch (Exception ex)
        {
            collector.Exception = ex;
            return (int)GIT_EUSER;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe int DiffLineCallback(git_diff_delta* delta, git_diff_hunk* hunk, git_diff_line* line, void* payload)
    {
        var collector = (DiffCollector)GCHandle.FromIntPtr((nint)payload).Target!;
        try
        {
            collector.Lines.Add(((char)line->origin, line->old_lineno, line->new_lineno, line->content_string ?? string.Empty));
            return 0;
        }
        catch (Exception ex)
        {
            collector.Exception = ex;
            return (int)GIT_EUSER;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe int StatusForeachCallback(byte* path, uint statusFlags, void* payload)
    {
        var collector = (StatusCollector)GCHandle.FromIntPtr((nint)payload).Target!;
        try
        {
            var pathStr = LibGit2Helper.UnmanagedUtf8StringToString(path) ?? string.Empty;
            collector.Entries[pathStr] = (git_status_t)statusFlags;
            return 0;
        }
        catch (Exception ex)
        {
            collector.Exception = ex;
            return (int)GIT_EUSER;
        }
    }

    [TestMethod]
    public unsafe void DiffStructAbiLayoutMatchesNative64Bit()
    {
        // Regression test: git_diff_file.mode is uint16_t (2 bytes) in C, not 4-byte git_filemode_t.
        // A 4-byte mode field shifts git_diff_file to 56 bytes and git_diff_delta.new_file to offset 72.
        if (nint.Size == 8)
        {
            Assert.AreEqual(48, sizeof(git_diff_file));
            Assert.AreEqual((nint)16, Marshal.OffsetOf<git_diff_delta>(nameof(git_diff_delta.old_file)));
            Assert.AreEqual((nint)64, Marshal.OffsetOf<git_diff_delta>(nameof(git_diff_delta.new_file)));
            Assert.AreEqual(112, sizeof(git_diff_delta));
        }
    }

    [TestMethod]
    public unsafe void StatusListByIndexFileAndForeach()
    {
        var repoDir = CreateTempFolder("status");
        git_repository repo = default;
        git_index index = default;
        git_status_list statusList = default;

        try
        {
            repo = InitRepository(repoDir);
            WriteAndStageFile(repo, repoDir, "keep.txt", "unchanged\n");
            WriteAndStageFile(repo, repoDir, "mod_wt.txt", "original\n");
            WriteAndStageFile(repo, repoDir, "mod_idx.txt", "original\n");
            WriteAndStageFile(repo, repoDir, "del_wt.txt", "will delete in workdir\n");
            WriteAndStageFile(repo, repoDir, "del_idx.txt", "will delete in index\n");
            CommitIndex(repo, "Initial state", unixTimeSeconds: 1700000100);

            // Create every status category
            File.WriteAllText(Path.Combine(repoDir, "untracked.txt"), "brand new\n");
            File.WriteAllText(Path.Combine(repoDir, "mod_wt.txt"), "modified in workdir\n");
            File.Delete(Path.Combine(repoDir, "del_wt.txt"));

            WriteAndStageFile(repo, repoDir, "staged_new.txt", "staged new\n");
            WriteAndStageFile(repo, repoDir, "mod_idx.txt", "modified in index\n");

            git_repository_index(out index, repo).Check();
            git_index_remove_bypath(index, "del_idx.txt").Check();
            git_index_write(index).Check();
            File.Delete(Path.Combine(repoDir, "del_idx.txt"));

            // Check git_status_file for each individual path
            git_status_file(out var stKeep, repo, "keep.txt").Check();
            Assert.AreEqual(GIT_STATUS_CURRENT, stKeep);

            git_status_file(out var stUntracked, repo, "untracked.txt").Check();
            Assert.IsTrue(stUntracked.HasFlag(GIT_STATUS_WT_NEW));

            git_status_file(out var stModWt, repo, "mod_wt.txt").Check();
            Assert.IsTrue(stModWt.HasFlag(GIT_STATUS_WT_MODIFIED));

            git_status_file(out var stDelWt, repo, "del_wt.txt").Check();
            Assert.IsTrue(stDelWt.HasFlag(GIT_STATUS_WT_DELETED));

            git_status_file(out var stStagedNew, repo, "staged_new.txt").Check();
            Assert.IsTrue(stStagedNew.HasFlag(GIT_STATUS_INDEX_NEW));

            git_status_file(out var stModIdx, repo, "mod_idx.txt").Check();
            Assert.IsTrue(stModIdx.HasFlag(GIT_STATUS_INDEX_MODIFIED));

            git_status_file(out var stDelIdx, repo, "del_idx.txt").Check();
            Assert.IsTrue(stDelIdx.HasFlag(GIT_STATUS_INDEX_DELETED));

            Assert.AreEqual(GIT_ENOTFOUND, git_status_file(out _, repo, "nonexistent.txt").ErrorCode);

            // Check git_status_list_new / entrycount / byindex
            git_status_options_init(out var opts, GIT_STATUS_OPTIONS_VERSION).Check();
            opts.show = GIT_STATUS_SHOW_INDEX_AND_WORKDIR;
            opts.flags = GIT_STATUS_OPT_INCLUDE_UNTRACKED | GIT_STATUS_OPT_RECURSE_UNTRACKED_DIRS;

            git_status_list_new(out statusList, repo, in opts).Check();
            var count = git_status_list_entrycount(statusList);
            Assert.AreEqual((nuint)6, count);

            var entriesByPath = new Dictionary<string, git_status_t>(StringComparer.Ordinal);
            for (nuint i = 0; i < count; i++)
            {
                var entry = git_status_byindex(statusList, i);
                Assert.IsTrue(entry != null);
                string? entryPath = null;
                if (entry->head_to_index != null)
                {
                    entryPath = entry->head_to_index->new_file.path_string ?? entry->head_to_index->old_file.path_string;
                }
                else if (entry->index_to_workdir != null)
                {
                    entryPath = entry->index_to_workdir->new_file.path_string ?? entry->index_to_workdir->old_file.path_string;
                }

                Assert.IsNotNull(entryPath);
                entriesByPath[entryPath!] = entry->status;
            }

            Assert.IsTrue(entriesByPath["untracked.txt"].HasFlag(GIT_STATUS_WT_NEW));
            Assert.IsTrue(entriesByPath["mod_wt.txt"].HasFlag(GIT_STATUS_WT_MODIFIED));
            Assert.IsTrue(entriesByPath["del_wt.txt"].HasFlag(GIT_STATUS_WT_DELETED));
            Assert.IsTrue(entriesByPath["staged_new.txt"].HasFlag(GIT_STATUS_INDEX_NEW));
            Assert.IsTrue(entriesByPath["mod_idx.txt"].HasFlag(GIT_STATUS_INDEX_MODIFIED));
            Assert.IsTrue(entriesByPath["del_idx.txt"].HasFlag(GIT_STATUS_INDEX_DELETED));

            // Check git_status_foreach with [UnmanagedCallersOnly] callback
            var statusCollector = new StatusCollector();
            var gcHandle = GCHandle.Alloc(statusCollector);
            git_result statusCbRes;
            try
            {
                statusCbRes = git_status_foreach_ext(repo, in opts, new git_status_cb(&StatusForeachCallback), (void*)GCHandle.ToIntPtr(gcHandle));
            }
            finally
            {
                gcHandle.Free();
            }

            if (statusCollector.Exception is not null)
            {
                ExceptionDispatchInfo.Throw(statusCollector.Exception);
            }
            statusCbRes.Check();

            Assert.AreEqual(6, statusCollector.Entries.Count);
            Assert.IsTrue(statusCollector.Entries["staged_new.txt"].HasFlag(GIT_STATUS_INDEX_NEW));
            Assert.IsTrue(statusCollector.Entries["untracked.txt"].HasFlag(GIT_STATUS_WT_NEW));
        }
        finally
        {
            if (statusList.Handle != 0) git_status_list_free(statusList);
            if (index.Handle != 0) git_index_free(index);
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }

    [TestMethod]
    public unsafe void DiffTreeToTreeWorkdirStatsForeachCallbacksAndPatch()
    {
        var repoDir = CreateTempFolder("diff-patch");
        git_repository repo = default;
        git_commit c1 = default;
        git_commit c2 = default;
        git_tree t1 = default;
        git_tree t2 = default;
        git_diff treeDiff = default;
        git_diff workdirDiff = default;
        git_diff_stats stats = default;
        git_patch patch = default;

        try
        {
            repo = InitRepository(repoDir);

            WriteAndStageFile(repo, repoDir, "alpha.txt", "line1\nline2\nline3\n");
            WriteAndStageFile(repo, repoDir, "remove_me.txt", "bye\n");
            var oid1 = CommitIndex(repo, "Base", unixTimeSeconds: 1700000100);

            WriteAndStageFile(repo, repoDir, "alpha.txt", "line1\nline2-edited\nline3\nline4-added\n");
            WriteAndStageFile(repo, repoDir, "added.txt", "new line 1\nnew line 2\n");
            git_index idx = default;
            try
            {
                git_repository_index(out idx, repo).Check();
                git_index_remove_bypath(idx, "remove_me.txt").Check();
                git_index_write(idx).Check();
            }
            finally
            {
                if (idx.Handle != 0) git_index_free(idx);
            }
            File.Delete(Path.Combine(repoDir, "remove_me.txt"));
            var oid2 = CommitIndex(repo, "Changes", unixTimeSeconds: 1700000200);

            git_commit_lookup(out c1, repo, in oid1).Check();
            git_commit_lookup(out c2, repo, in oid2).Check();
            git_commit_tree(out t1, c1).Check();
            git_commit_tree(out t2, c2).Check();

            git_diff_options_init(out var diffOpts, GIT_DIFF_OPTIONS_VERSION).Check();
            git_diff_tree_to_tree(out treeDiff, repo, t1, t2, in diffOpts).Check();
            Assert.AreEqual((nuint)3, git_diff_num_deltas(treeDiff));

            // Stats check
            git_diff_get_stats(out stats, treeDiff).Check();
            Assert.AreEqual((nuint)3, git_diff_stats_files_changed(stats));
            Assert.AreEqual((nuint)4, git_diff_stats_insertions(stats)); // alpha (+2), added (+2)
            Assert.AreEqual((nuint)2, git_diff_stats_deletions(stats));  // alpha (-1), remove_me (-1)

            git_buf statsBuf = default;
            try
            {
                git_diff_stats_to_buf(out statsBuf, stats, GIT_DIFF_STATS_SHORT, 80).Check();
                var statsText = statsBuf.AsString() ?? string.Empty;
                StringAssert.Contains(statsText, "3 files changed");
            }
            finally
            {
                git_buf_dispose(ref statsBuf);
            }

            // git_diff_foreach with [UnmanagedCallersOnly] file/hunk/line callbacks
            var collector = new DiffCollector();
            var handle = GCHandle.Alloc(collector);
            git_result diffCbRes;
            try
            {
                diffCbRes = git_diff_foreach(
                    treeDiff,
                    new git_diff_file_cb(&DiffFileCallback),
                    default,
                    new git_diff_hunk_cb(&DiffHunkCallback),
                    new git_diff_line_cb(&DiffLineCallback),
                    (void*)GCHandle.ToIntPtr(handle));
            }
            finally
            {
                handle.Free();
            }

            if (collector.Exception is not null)
            {
                ExceptionDispatchInfo.Throw(collector.Exception);
            }
            diffCbRes.Check();

            Assert.AreEqual(3, collector.Files.Count);
            foreach (var f in collector.Files)
            {
                Assert.IsTrue(f.Progress >= 0f && f.Progress <= 1f, $"Unexpected progress value {f.Progress}");
            }

            Assert.IsTrue(collector.Hunks.Count >= 3);
            Assert.IsTrue(collector.Lines.Exists(l => l.Origin == '+' && l.Content.Contains("line2-edited")));
            Assert.IsTrue(collector.Lines.Exists(l => l.Origin == '-' && l.Content.Contains("line2\n")));
            Assert.IsTrue(collector.Lines.Exists(l => l.Origin == '+' && l.Content.Contains("line4-added")));
            Assert.IsTrue(collector.Lines.Exists(l => l.Origin == '-' && l.Content.Contains("bye")));

            // Verify early termination via GIT_EUSER from file callback
            var stopCollector = new DiffCollector { StopAfterFirstFile = true };
            var stopHandle = GCHandle.Alloc(stopCollector);
            git_result stopRes;
            try
            {
                stopRes = git_diff_foreach(treeDiff, new git_diff_file_cb(&DiffFileCallback), default, default, default, (void*)GCHandle.ToIntPtr(stopHandle));
            }
            finally
            {
                stopHandle.Free();
            }

            if (stopCollector.Exception is not null)
            {
                ExceptionDispatchInfo.Throw(stopCollector.Exception);
            }
            Assert.AreEqual(GIT_EUSER, stopRes.ErrorCode);
            Assert.AreEqual(1, stopCollector.Files.Count);

            // Patch from diff & git_patch_to_buf
            nuint alphaIdx = 0;
            bool foundAlpha = false;
            for (nuint i = 0; i < git_diff_num_deltas(treeDiff); i++)
            {
                git_patch_from_diff(out var candidatePatch, treeDiff, i).Check();
                var delta = git_patch_get_delta(candidatePatch);
                if (delta->new_file.path_string == "alpha.txt")
                {
                    patch = candidatePatch;
                    alphaIdx = i;
                    foundAlpha = true;
                    break;
                }
                git_patch_free(candidatePatch);
            }

            Assert.IsTrue(foundAlpha, $"Expected alpha.txt delta in treeDiff (idx={alphaIdx})");
            Assert.AreEqual((nuint)1, git_patch_num_hunks(patch));
            git_patch_line_stats(out nuint ctxLines, out nuint addLines, out nuint delLines, patch).Check();
            Assert.IsTrue(ctxLines >= 2);
            Assert.AreEqual((nuint)2, addLines);
            Assert.AreEqual((nuint)1, delLines);

            git_buf patchBuf = default;
            try
            {
                git_patch_to_buf(out patchBuf, patch).Check();
                var patchText = patchBuf.AsString() ?? string.Empty;
                StringAssert.Contains(patchText, "alpha.txt");
                StringAssert.Contains(patchText, "@@");
                StringAssert.Contains(patchText, "-line2");
                StringAssert.Contains(patchText, "+line2-edited");
                StringAssert.Contains(patchText, "+line4-added");
            }
            finally
            {
                git_buf_dispose(ref patchBuf);
            }

            // git_diff_tree_to_workdir_with_index (modify workdir without committing)
            File.WriteAllText(Path.Combine(repoDir, "alpha.txt"), "line1\nline2-workdir\nline3\nline4-added\n");
            git_diff_tree_to_workdir_with_index(out workdirDiff, repo, t2, in diffOpts).Check();
            Assert.AreEqual((nuint)1, git_diff_num_deltas(workdirDiff));

            var wdCollector = new DiffCollector();
            var wdHandle = GCHandle.Alloc(wdCollector);
            git_result wdCbRes;
            try
            {
                wdCbRes = git_diff_foreach(workdirDiff, new git_diff_file_cb(&DiffFileCallback), default, new git_diff_hunk_cb(&DiffHunkCallback), new git_diff_line_cb(&DiffLineCallback), (void*)GCHandle.ToIntPtr(wdHandle));
            }
            finally
            {
                wdHandle.Free();
            }

            if (wdCollector.Exception is not null)
            {
                ExceptionDispatchInfo.Throw(wdCollector.Exception);
            }
            wdCbRes.Check();

            Assert.AreEqual(1, wdCollector.Files.Count);
            Assert.AreEqual("alpha.txt", wdCollector.Files[0].Path);
            Assert.AreEqual(GIT_DELTA_MODIFIED, wdCollector.Files[0].Status);
            Assert.IsTrue(wdCollector.Lines.Exists(l => l.Origin == '+' && l.Content.Contains("line2-workdir")));
        }
        finally
        {
            if (patch.Handle != 0) git_patch_free(patch);
            if (stats.Handle != 0) git_diff_stats_free(stats);
            if (workdirDiff.Handle != 0) git_diff_free(workdirDiff);
            if (treeDiff.Handle != 0) git_diff_free(treeDiff);
            if (t2.Handle != 0) git_tree_free(t2);
            if (t1.Handle != 0) git_tree_free(t1);
            if (c2.Handle != 0) git_commit_free(c2);
            if (c1.Handle != 0) git_commit_free(c1);
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }

    [TestMethod]
    public unsafe void BlameFileAndBuffer()
    {
        var repoDir = CreateTempFolder("blame");
        git_repository repo = default;
        git_blame blame = default;
        git_blame bufferBlame = default;

        try
        {
            repo = InitRepository(repoDir);

            WriteAndStageFile(repo, repoDir, "story.txt", "Line 1 by Alice\nLine 2 by Alice\nLine 3 by Alice\n");
            var aliceOid = CommitIndex(repo, "Alice writes initial story", "Alice", "alice@example.com", unixTimeSeconds: 1700001000);

            WriteAndStageFile(repo, repoDir, "story.txt", "Line 1 by Alice\nLine 2 edited by Bob\nLine 3 by Alice\nLine 4 added by Bob\n");
            var bobOid = CommitIndex(repo, "Bob edits line 2 and adds line 4", "Bob", "bob@example.com", unixTimeSeconds: 1700002000);

            git_blame_options blameOpts = default;
            git_blame_options_init(ref blameOpts, GIT_BLAME_OPTIONS_VERSION).Check();

            git_blame_file(out blame, repo, "story.txt", ref blameOpts).Check();
            Assert.AreNotEqual(0, blame.Handle);

            // Also test git_blame_buffer with an uncommitted line change
            byte[] modifiedBuf = Encoding.UTF8.GetBytes("Line 1 by Alice\nLine 2 edited by Bob\nLine 3 uncommitted\nLine 4 added by Bob\n");
            fixed (byte* pModified = modifiedBuf)
            {
                git_blame_buffer(out bufferBlame, blame, pModified, (nuint)modifiedBuf.Length).Check();
            }
            Assert.AreNotEqual(0, bufferBlame.Handle);

            // libgit2 1.9+ replaced git_blame_get_hunk_count/byindex with git_blame_hunkcount/byindex
            // and expanded git_blame_hunk with final_committer, orig_committer, and summary.
            var (major, minor, rev) = GetRuntimeVersion();
            bool isLibgit2_1_9_OrNewer = major > 1 || (major == 1 && minor >= 9);
            if (TestPlatform.IsAlpineTestEnvironment)
            {
                Assert.IsTrue(isLibgit2_1_9_OrNewer, $"Expected libgit2 >= 1.9 on Alpine, got {major}.{minor}.{rev}");
            }

            if (isLibgit2_1_9_OrNewer)
            {
                var lineCount = git_blame_linecount(blame);
                Assert.IsTrue(lineCount >= 4, $"Expected at least 4 blamed lines, got {lineCount}");
                var hunkCount = git_blame_hunkcount(blame);
                Assert.AreEqual((nuint)4, hunkCount);

                // Hunk 0: Line 1 -> Alice (boundary commit)
                var h0 = git_blame_hunk_byindex(blame, 0);
                Assert.IsTrue(h0 != null);
                Assert.AreEqual((nuint)1, h0->lines_in_hunk);
                Assert.AreEqual((nuint)1, h0->final_start_line_number);
                Assert.AreEqual(aliceOid, h0->final_commit_id);
                Assert.AreEqual("story.txt", h0->orig_path_managed);
                Assert.IsTrue(h0->final_signature != null);
                Assert.AreEqual("Alice", h0->final_signature->name_string);
                Assert.AreEqual((byte)1, h0->boundary);

                // Hunk 1: Line 2 -> Bob
                var h1 = git_blame_hunk_byindex(blame, 1);
                Assert.IsTrue(h1 != null);
                Assert.AreEqual((nuint)1, h1->lines_in_hunk);
                Assert.AreEqual((nuint)2, h1->final_start_line_number);
                Assert.AreEqual(bobOid, h1->final_commit_id);
                Assert.IsTrue(h1->final_signature != null);
                Assert.AreEqual("Bob", h1->final_signature->name_string);
                Assert.AreEqual((byte)0, h1->boundary);
                Assert.IsTrue(h1->summary != null);
                StringAssert.Contains(LibGit2Helper.UnmanagedUtf8StringToString(h1->summary)!, "Bob edits");

                // Lookup by 1-based line number
                var line3Hunk = git_blame_hunk_byline(blame, 3);
                Assert.IsTrue(line3Hunk != null);
                Assert.AreEqual(aliceOid, line3Hunk->final_commit_id);

                var line4Hunk = git_blame_hunk_byline(blame, 4);
                Assert.IsTrue(line4Hunk != null);
                Assert.AreEqual(bobOid, line4Hunk->final_commit_id);

                // Verify git_blame_line_byindex
                var line2Data = git_blame_line_byindex(blame, 2);
                Assert.IsTrue(line2Data != null);
                var line2Text = LibGit2Helper.UnmanagedUtf8StringToString(line2Data->ptr, (int)line2Data->len);
                Assert.AreEqual("Line 2 edited by Bob", line2Text);

                // In bufferBlame, uncommitted line 3 has a zero OID
                var uncommittedHunk = git_blame_hunk_byline(bufferBlame, 3);
                Assert.IsTrue(uncommittedHunk != null);
                Assert.AreEqual(1, git_oid_is_zero(in uncommittedHunk->final_commit_id));
            }
        }
        finally
        {
            if (bufferBlame.Handle != 0) git_blame_free(bufferBlame);
            if (blame.Handle != 0) git_blame_free(blame);
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }
}

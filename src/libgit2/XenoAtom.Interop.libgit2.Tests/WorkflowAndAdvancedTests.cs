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
public class WorkflowAndAdvancedTests : TestBase
{
    private sealed class StashCollector
    {
        public List<(nuint Index, string Message, git_oid Oid)> Entries { get; } = new();
        public Exception? Exception { get; set; }
    }

    private sealed class NoteCollector
    {
        public List<(git_oid BlobId, git_oid TargetId)> Entries { get; } = new();
        public Exception? Exception { get; set; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe int StashForeachCallback(nuint index, byte* message, git_oid* stashId, void* payload)
    {
        var collector = (StashCollector)GCHandle.FromIntPtr((nint)payload).Target!;
        try
        {
            collector.Entries.Add((index, LibGit2Helper.UnmanagedUtf8StringToString(message) ?? string.Empty, *stashId));
            return 0;
        }
        catch (Exception ex)
        {
            collector.Exception = ex;
            return (int)GIT_EUSER;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe int NoteForeachCallback(git_oid* blobId, git_oid* annotatedObjectId, void* payload)
    {
        var collector = (NoteCollector)GCHandle.FromIntPtr((nint)payload).Target!;
        try
        {
            collector.Entries.Add((*blobId, *annotatedObjectId));
            return 0;
        }
        catch (Exception ex)
        {
            collector.Exception = ex;
            return (int)GIT_EUSER;
        }
    }

    [TestMethod]
    public unsafe void ThreeWayMergeCleanAndConflictDetection()
    {
        var repoDir = CreateTempFolder("merge");
        git_repository repo = default;
        git_commit baseCommit = default;
        git_commit oursCommit = default;
        git_commit cleanTheirsCommit = default;
        git_commit conflictTheirsCommit = default;
        git_tree baseTree = default;
        git_tree oursTree = default;
        git_tree cleanTheirsTree = default;
        git_tree conflictTheirsTree = default;
        git_index cleanIndex = default;
        git_index conflictIndex = default;
        git_tree mergedTree = default;
        git_annotated_commit annotatedClean = default;
        git_annotated_commit annotatedBase = default;

        try
        {
            repo = InitRepository(repoDir);

            // Base commit
            WriteAndStageFile(repo, repoDir, "shared.txt", "line1\nline2\nline3\nline4\nline5\n");
            WriteAndStageFile(repo, repoDir, "base.txt", "base\n");
            var baseOid = CommitIndex(repo, "Base commit", unixTimeSeconds: 1700000100);

            // Ours commit (HEAD): modifies line1 and adds ours.txt
            WriteAndStageFile(repo, repoDir, "shared.txt", "line1-ours\nline2\nline3\nline4\nline5\n");
            WriteAndStageFile(repo, repoDir, "ours.txt", "from ours\n");
            var oursOid = CommitIndex(repo, "Ours commit", unixTimeSeconds: 1700000200);

            // Clean theirs commit (based on baseOid): modifies line5 and adds theirs.txt (non-overlapping!)
            git_commit_lookup(out baseCommit, repo, in baseOid).Check();
            git_commit_tree(out baseTree, baseCommit).Check();

            git_index idx = default;
            try
            {
                git_repository_index(out idx, repo).Check();
                git_index_read_tree(idx, baseTree).Check();
                git_index_write(idx).Check();
            }
            finally
            {
                if (idx.Handle != 0) git_index_free(idx);
            }

            WriteAndStageFile(repo, repoDir, "shared.txt", "line1\nline2\nline3\nline4\nline5-theirs\n");
            WriteAndStageFile(repo, repoDir, "theirs.txt", "from theirs\n");
            var cleanTheirsOid = CommitIndex(repo, "Clean theirs commit", unixTimeSeconds: 1700000300, updateRef: null, parentOids: [baseOid]);

            // Conflicting theirs commit (based on baseOid): modifies line1 differently!
            try
            {
                git_repository_index(out idx, repo).Check();
                git_index_read_tree(idx, baseTree).Check();
                git_index_write(idx).Check();
            }
            finally
            {
                if (idx.Handle != 0) git_index_free(idx);
            }

            WriteAndStageFile(repo, repoDir, "shared.txt", "line1-conflict-theirs\nline2\nline3\nline4\nline5\n");
            var conflictTheirsOid = CommitIndex(repo, "Conflicting theirs commit", unixTimeSeconds: 1700000400, updateRef: null, parentOids: [baseOid]);

            // Merge base check
            git_merge_base(out var computedBase, repo, in oursOid, in cleanTheirsOid).Check();
            Assert.AreEqual(baseOid, computedBase);

            // Merge analysis: NORMAL for divergent branch, UP_TO_DATE for ancestor
            git_annotated_commit_lookup(out annotatedClean, repo, in cleanTheirsOid).Check();
            git_merge_analysis(out var analysisNormal, out _, repo, [annotatedClean]).Check();
            Assert.IsTrue(analysisNormal.HasFlag(GIT_MERGE_ANALYSIS_NORMAL));

            git_annotated_commit_lookup(out annotatedBase, repo, in baseOid).Check();
            git_merge_analysis(out var analysisUpToDate, out _, repo, [annotatedBase]).Check();
            Assert.IsTrue(analysisUpToDate.HasFlag(GIT_MERGE_ANALYSIS_UP_TO_DATE));

            // Clean 3-way merge using git_merge_trees
            git_commit_lookup(out oursCommit, repo, in oursOid).Check();
            git_commit_lookup(out cleanTheirsCommit, repo, in cleanTheirsOid).Check();
            git_commit_lookup(out conflictTheirsCommit, repo, in conflictTheirsOid).Check();
            git_commit_tree(out oursTree, oursCommit).Check();
            git_commit_tree(out cleanTheirsTree, cleanTheirsCommit).Check();
            git_commit_tree(out conflictTheirsTree, conflictTheirsCommit).Check();

            git_merge_options_init(out var mergeOpts, GIT_MERGE_OPTIONS_VERSION).Check();
            git_merge_trees(out cleanIndex, repo, baseTree, oursTree, cleanTheirsTree, in mergeOpts).Check();
            Assert.AreEqual(0, git_index_has_conflicts(cleanIndex), "Expected clean 3-way merge without conflicts");

            // Write merged tree and verify merged content
            git_index_write_tree_to(out var mergedTreeOid, cleanIndex, repo).Check();
            git_tree_lookup(out mergedTree, repo, in mergedTreeOid).Check();
            Assert.AreNotEqual(0, git_tree_entry_byname(mergedTree, "ours.txt").Handle);
            Assert.AreNotEqual(0, git_tree_entry_byname(mergedTree, "theirs.txt").Handle);

            var sharedEntry = git_tree_entry_byname(mergedTree, "shared.txt");
            Assert.AreNotEqual(0, sharedEntry.Handle);
            git_blob_lookup(out var mergedBlob, repo, in *git_tree_entry_id(sharedEntry)).Check();
            try
            {
                var mergedText = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(git_blob_rawcontent(mergedBlob), (int)(ulong)git_blob_rawsize(mergedBlob)));
                Assert.AreEqual("line1-ours\nline2\nline3\nline4\nline5-theirs\n", mergedText);
            }
            finally
            {
                git_blob_free(mergedBlob);
            }

            // Conflicting 3-way merge using git_merge_trees
            git_merge_trees(out conflictIndex, repo, baseTree, oursTree, conflictTheirsTree, in mergeOpts).Check();
            Assert.AreNotEqual(0, git_index_has_conflicts(conflictIndex), "Expected merge conflict on shared.txt");

            git_index_entry* ourEntry = null;
            git_index_entry* theirEntry = null;
            git_index_conflict_get(out var ancestorEntry, ref ourEntry, ref theirEntry, conflictIndex, "shared.txt").Check();
            Assert.IsTrue(ancestorEntry != null);
            Assert.IsTrue(ourEntry != null);
            Assert.IsTrue(theirEntry != null);
            Assert.AreEqual("shared.txt", ancestorEntry->path_string);
            Assert.AreNotEqual(ourEntry->id, theirEntry->id);
        }
        finally
        {
            if (annotatedBase.Handle != 0) git_annotated_commit_free(annotatedBase);
            if (annotatedClean.Handle != 0) git_annotated_commit_free(annotatedClean);
            if (mergedTree.Handle != 0) git_tree_free(mergedTree);
            if (conflictIndex.Handle != 0) git_index_free(conflictIndex);
            if (cleanIndex.Handle != 0) git_index_free(cleanIndex);
            if (conflictTheirsTree.Handle != 0) git_tree_free(conflictTheirsTree);
            if (cleanTheirsTree.Handle != 0) git_tree_free(cleanTheirsTree);
            if (oursTree.Handle != 0) git_tree_free(oursTree);
            if (baseTree.Handle != 0) git_tree_free(baseTree);
            if (conflictTheirsCommit.Handle != 0) git_commit_free(conflictTheirsCommit);
            if (cleanTheirsCommit.Handle != 0) git_commit_free(cleanTheirsCommit);
            if (oursCommit.Handle != 0) git_commit_free(oursCommit);
            if (baseCommit.Handle != 0) git_commit_free(baseCommit);
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }

    [TestMethod]
    public unsafe void CheckoutTreeCheckoutHeadAndResetModes()
    {
        var repoDir = CreateTempFolder("checkout-reset");
        git_repository repo = default;
        git_object obj1 = default;
        git_object obj2 = default;
        git_reference headRef = default;

        try
        {
            repo = InitRepository(repoDir);

            WriteAndStageFile(repo, repoDir, "app.txt", "version 1\n");
            var oid1 = CommitIndex(repo, "v1", unixTimeSeconds: 1700000100);

            WriteAndStageFile(repo, repoDir, "app.txt", "version 2\n");
            var oid2 = CommitIndex(repo, "v2", unixTimeSeconds: 1700000200);

            git_object_lookup(out obj1, repo, in oid1, GIT_OBJECT_COMMIT).Check();
            git_object_lookup(out obj2, repo, in oid2, GIT_OBJECT_COMMIT).Check();

            git_checkout_options_init(out var checkoutOpts, GIT_CHECKOUT_OPTIONS_VERSION).Check();
            checkoutOpts.checkout_strategy = (uint)GIT_CHECKOUT_FORCE;

            // git_checkout_tree to commit 1
            git_checkout_tree(repo, obj1, in checkoutOpts).Check();
            Assert.AreEqual("version 1\n", File.ReadAllText(Path.Combine(repoDir, "app.txt")));

            // git_checkout_head restores HEAD (commit 2)
            File.WriteAllText(Path.Combine(repoDir, "app.txt"), "dirty local edit\n");
            git_checkout_head(repo, in checkoutOpts).Check();
            Assert.AreEqual("version 2\n", File.ReadAllText(Path.Combine(repoDir, "app.txt")));

            // GIT_RESET_SOFT: HEAD moves to oid1, index & workdir keep v2 (so index is modified vs HEAD)
            git_reset(repo, obj1, GIT_RESET_SOFT, in checkoutOpts).Check();
            git_repository_head(out headRef, repo).Check();
            Assert.AreEqual(oid1, *git_reference_target(headRef));
            git_reference_free(headRef);
            headRef = default;

            Assert.AreEqual("version 2\n", File.ReadAllText(Path.Combine(repoDir, "app.txt")));
            git_status_file(out var softStatus, repo, "app.txt").Check();
            Assert.IsTrue(softStatus.HasFlag(GIT_STATUS_INDEX_MODIFIED), $"Expected INDEX_MODIFIED after soft reset, got {softStatus}");

            // Restore HEAD to oid2 before testing MIXED
            git_reset(repo, obj2, GIT_RESET_HARD, in checkoutOpts).Check();
            Assert.AreEqual("version 2\n", File.ReadAllText(Path.Combine(repoDir, "app.txt")));

            // GIT_RESET_MIXED: HEAD and index move to oid1, workdir keeps v2 (WT_MODIFIED, not INDEX_MODIFIED)
            git_reset(repo, obj1, GIT_RESET_MIXED, in checkoutOpts).Check();
            Assert.AreEqual("version 2\n", File.ReadAllText(Path.Combine(repoDir, "app.txt")));
            git_status_file(out var mixedStatus, repo, "app.txt").Check();
            Assert.IsTrue(mixedStatus.HasFlag(GIT_STATUS_WT_MODIFIED), $"Expected WT_MODIFIED after mixed reset, got {mixedStatus}");
            Assert.IsFalse(mixedStatus.HasFlag(GIT_STATUS_INDEX_MODIFIED));

            // GIT_RESET_HARD: HEAD, index, and workdir all revert to oid1
            git_reset(repo, obj1, GIT_RESET_HARD, in checkoutOpts).Check();
            Assert.AreEqual("version 1\n", File.ReadAllText(Path.Combine(repoDir, "app.txt")));
            git_status_file(out var hardStatus, repo, "app.txt").Check();
            Assert.AreEqual(GIT_STATUS_CURRENT, hardStatus);
        }
        finally
        {
            if (headRef.Handle != 0) git_reference_free(headRef);
            if (obj2.Handle != 0) git_object_free(obj2);
            if (obj1.Handle != 0) git_object_free(obj1);
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }

    [TestMethod]
    public unsafe void StashSaveForeachAndPop()
    {
        var repoDir = CreateTempFolder("stash");
        git_repository repo = default;
        git_signature* stasher = null;

        try
        {
            repo = InitRepository(repoDir);
            WriteAndStageFile(repo, repoDir, "work.txt", "clean content\n");
            CommitIndex(repo, "Initial", unixTimeSeconds: 1700000100);

            // Modify tracked file in workdir
            File.WriteAllText(Path.Combine(repoDir, "work.txt"), "wip stashed content\n");

            git_signature_new(out stasher, "Stasher", "stasher@example.com", 1700000200, 0).Check();
            git_stash_save(out var stashOid, repo, in *stasher, "WIP feature", GIT_STASH_DEFAULT).Check();
            Assert.AreEqual(0, git_oid_is_zero(in stashOid));

            // Workdir should now be clean again
            Assert.AreEqual("clean content\n", File.ReadAllText(Path.Combine(repoDir, "work.txt")));

            // Iterate stash via [UnmanagedCallersOnly] callback
            var stashCollector = new StashCollector();
            var handle = GCHandle.Alloc(stashCollector);
            git_result stashCbRes;
            try
            {
                stashCbRes = git_stash_foreach(repo, new git_stash_cb(&StashForeachCallback), (void*)GCHandle.ToIntPtr(handle));
            }
            finally
            {
                handle.Free();
            }

            if (stashCollector.Exception is not null)
            {
                ExceptionDispatchInfo.Throw(stashCollector.Exception);
            }
            stashCbRes.Check();

            Assert.AreEqual(1, stashCollector.Entries.Count);
            Assert.AreEqual((nuint)0, stashCollector.Entries[0].Index);
            StringAssert.Contains(stashCollector.Entries[0].Message, "WIP feature");
            Assert.AreEqual(stashOid, stashCollector.Entries[0].Oid);

            // Pop stash and verify workdir restored and stash list is empty
            git_stash_apply_options_init(out var applyOpts, GIT_STASH_APPLY_OPTIONS_VERSION).Check();
            git_stash_pop(repo, 0, in applyOpts).Check();
            Assert.AreEqual("wip stashed content\n", File.ReadAllText(Path.Combine(repoDir, "work.txt")));

            stashCollector.Entries.Clear();
            var handle2 = GCHandle.Alloc(stashCollector);
            try
            {
                stashCbRes = git_stash_foreach(repo, new git_stash_cb(&StashForeachCallback), (void*)GCHandle.ToIntPtr(handle2));
            }
            finally
            {
                handle2.Free();
            }

            if (stashCollector.Exception is not null)
            {
                ExceptionDispatchInfo.Throw(stashCollector.Exception);
            }
            stashCbRes.Check();

            Assert.AreEqual(0, stashCollector.Entries.Count);
        }
        finally
        {
            if (stasher != null) git_signature_free(stasher);
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }

    [TestMethod]
    public unsafe void NotesCreateReadForeachAndRemove()
    {
        var repoDir = CreateTempFolder("notes");
        git_repository repo = default;
        git_signature* sig = null;
        git_note note = default;

        try
        {
            repo = InitRepository(repoDir);
            WriteAndStageFile(repo, repoDir, "note_target.txt", "hello\n");
            var commitOid = CommitIndex(repo, "Annotated commit", unixTimeSeconds: 1700000100);

            git_signature_new(out sig, "Reviewer", "reviewer@example.com", 1700000200, 0).Check();
            git_note_create(out var noteOid, repo, ReadOnlySpan<char>.Empty, in *sig, in *sig, in commitOid, "Reviewed-by: Reviewer", 0).Check();
            Assert.AreEqual(0, git_oid_is_zero(in noteOid));

            git_note_read(out note, repo, ReadOnlySpan<char>.Empty, in commitOid).Check();
            Assert.AreEqual("Reviewed-by: Reviewer", git_note_message(note));
            Assert.AreEqual(noteOid, *git_note_id(note));
            Assert.AreEqual("Reviewer", git_note_author(note)->name_string);

            // Verify git_note_foreach callback
            var noteCollector = new NoteCollector();
            var handle = GCHandle.Alloc(noteCollector);
            git_result noteCbRes;
            try
            {
                noteCbRes = git_note_foreach(repo, ReadOnlySpan<char>.Empty, new git_note_foreach_cb(&NoteForeachCallback), (void*)GCHandle.ToIntPtr(handle));
            }
            finally
            {
                handle.Free();
            }

            if (noteCollector.Exception is not null)
            {
                ExceptionDispatchInfo.Throw(noteCollector.Exception);
            }
            noteCbRes.Check();

            Assert.AreEqual(1, noteCollector.Entries.Count);
            Assert.AreEqual(noteOid, noteCollector.Entries[0].BlobId);
            Assert.AreEqual(commitOid, noteCollector.Entries[0].TargetId);

            // Remove note and verify GIT_ENOTFOUND
            git_note_remove(repo, ReadOnlySpan<char>.Empty, in *sig, in *sig, in commitOid).Check();
            var readMissing = git_note_read(out _, repo, ReadOnlySpan<char>.Empty, in commitOid);
            Assert.AreEqual(GIT_ENOTFOUND, readMissing.ErrorCode);
        }
        finally
        {
            if (note.Handle != 0) git_note_free(note);
            if (sig != null) git_signature_free(sig);
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }

    [TestMethod]
    public unsafe void ReflogDescribeAndOdb()
    {
        var repoDir = CreateTempFolder("reflog-describe-odb");
        git_repository repo = default;
        git_reflog reflog = default;
        git_object commit1Obj = default;
        git_object commit2Obj = default;
        git_signature* tagger = null;
        git_describe_result desc1 = default;
        git_describe_result desc2 = default;
        git_odb odb = default;
        git_odb_object odbObj = default;

        try
        {
            repo = InitRepository(repoDir);

            WriteAndStageFile(repo, repoDir, "code.txt", "v1\n");
            var oid1 = CommitIndex(repo, "First commit", unixTimeSeconds: 1700000100);
            WriteAndStageFile(repo, repoDir, "code.txt", "v2\n");
            var oid2 = CommitIndex(repo, "Second commit", unixTimeSeconds: 1700000200);

            // 1. Reflog
            git_reflog_read(out reflog, repo, "HEAD").Check();
            var reflogCount = git_reflog_entrycount(reflog);
            Assert.IsTrue(reflogCount >= 2, $"Expected at least 2 reflog entries, got {reflogCount}");

            var latestEntry = git_reflog_entry_byindex(reflog, 0);
            Assert.AreNotEqual(0, latestEntry.Handle);
            Assert.AreEqual(oid1, *git_reflog_entry_id_old(latestEntry));
            Assert.AreEqual(oid2, *git_reflog_entry_id_new(latestEntry));
            StringAssert.Contains(git_reflog_entry_message(latestEntry), "Second commit");
            Assert.IsTrue(git_reflog_entry_committer(latestEntry) != null);

            var initialEntry = git_reflog_entry_byindex(reflog, 1);
            Assert.AreEqual(1, git_oid_is_zero(in *git_reflog_entry_id_old(initialEntry)));
            Assert.AreEqual(oid1, *git_reflog_entry_id_new(initialEntry));

            // 2. Describe: tag oid1 with v1.0.0 and describe oid1 & oid2
            git_object_lookup(out commit1Obj, repo, in oid1, GIT_OBJECT_COMMIT).Check();
            git_object_lookup(out commit2Obj, repo, in oid2, GIT_OBJECT_COMMIT).Check();
            git_signature_new(out tagger, "Tagger", "tagger@example.com", 1700000150, 0).Check();
            git_tag_create(out _, repo, "v1.0.0", commit1Obj, in *tagger, "Release 1.0.0", 0).Check();

            git_describe_options_init(out var descOpts, GIT_DESCRIBE_OPTIONS_VERSION).Check();
            git_describe_format_options_init(out var fmtOpts, GIT_DESCRIBE_FORMAT_OPTIONS_VERSION).Check();

            git_describe_commit(out desc1, commit1Obj, in descOpts).Check();
            git_buf desc1Buf = default;
            try
            {
                git_describe_format(out desc1Buf, desc1, in fmtOpts).Check();
                Assert.AreEqual("v1.0.0", desc1Buf.AsString());
            }
            finally
            {
                git_buf_dispose(ref desc1Buf);
            }

            git_describe_commit(out desc2, commit2Obj, in descOpts).Check();
            git_buf desc2Buf = default;
            try
            {
                git_describe_format(out desc2Buf, desc2, in fmtOpts).Check();
                var desc2Text = desc2Buf.AsString()!;
                StringAssert.StartsWith(desc2Text, "v1.0.0-1-g");
                StringAssert.Contains(desc2Text, oid2.ToString().Substring(0, 7));
            }
            finally
            {
                git_buf_dispose(ref desc2Buf);
            }

            // 3. ODB: git_repository_odb, git_odb_hash, git_odb_exists, git_odb_read
            git_repository_odb(out odb, repo).Check();
            byte[] payload = Encoding.UTF8.GetBytes("odb payload test\n");
            git_odb_hash(out var hashedOid, payload, GIT_OBJECT_BLOB).Check();
            Assert.AreEqual(0, git_odb_exists(odb, in hashedOid));

            git_blob_create_from_buffer(out var writtenOid, repo, payload).Check();
            Assert.AreEqual(hashedOid, writtenOid);
            Assert.AreEqual(1, git_odb_exists(odb, in writtenOid));

            git_odb_read(ref odbObj, odb, in writtenOid).Check();
            Assert.AreEqual(GIT_OBJECT_BLOB, git_odb_object_type(odbObj));
            Assert.AreEqual((nuint)payload.Length, git_odb_object_size(odbObj));
            Assert.AreEqual(writtenOid, *git_odb_object_id(odbObj));
            var odbSpan = new ReadOnlySpan<byte>(git_odb_object_data(odbObj), (int)git_odb_object_size(odbObj));
            Assert.IsTrue(odbSpan.SequenceEqual(payload));
        }
        finally
        {
            if (odbObj.Handle != 0) git_odb_object_free(odbObj);
            if (odb.Handle != 0) git_odb_free(odb);
            if (desc2.Handle != 0) git_describe_result_free(desc2);
            if (desc1.Handle != 0) git_describe_result_free(desc1);
            if (tagger != null) git_signature_free(tagger);
            if (commit2Obj.Handle != 0) git_object_free(commit2Obj);
            if (commit1Obj.Handle != 0) git_object_free(commit1Obj);
            if (reflog.Handle != 0) git_reflog_free(reflog);
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }

    [TestMethod]
    public unsafe void LocalCloneAndRemoteManagement()
    {
        var sourceDir = CreateTempFolder("clone-src");
        var cloneDir = CreateTempFolder("clone-dst");
        // git_clone expects target directory to either not exist or be empty
        Directory.Delete(cloneDir);

        git_repository srcRepo = default;
        git_repository clonedRepo = default;
        git_reference clonedHead = default;
        git_remote originRemote = default;
        git_remote upstreamRemote = default;
        git_remote lookedUpUpstream = default;
        git_strarray remoteNames = default;

        try
        {
            srcRepo = InitRepository(sourceDir);
            WriteAndStageFile(srcRepo, sourceDir, "README.md", "Cloned repo content\n");
            var srcCommitOid = CommitIndex(srcRepo, "Source initial commit", unixTimeSeconds: 1700000100);

            // Clone from local path using git_clone (disable filters for deterministic LF line endings across Windows/Linux).
            // Note: git_remote_callbacks gained `update_refs` in libgit2 1.9, shifting git_clone_options fields after
            // `fetch_opts` by 8 bytes relative to 1.8.4 (Windows LibGit2Sharp.NativeBinaries). Only fields before
            // `fetch_opts` (such as `checkout_opts`) are mutated here so the test remains ABI-safe on both 1.8.4 and 1.9.7.
            git_clone_options_init(out var cloneOpts, GIT_CLONE_OPTIONS_VERSION).Check();
            cloneOpts.checkout_opts.disable_filters = 1;
            git_clone(out clonedRepo, sourceDir, cloneDir, in cloneOpts).Check();

            Assert.AreEqual("Cloned repo content\n", File.ReadAllText(Path.Combine(cloneDir, "README.md")));
            git_repository_head(out clonedHead, clonedRepo).Check();
            Assert.AreEqual(srcCommitOid, *git_reference_target(clonedHead));

            // Lookup auto-created "origin" remote
            git_remote_lookup(out originRemote, clonedRepo, "origin").Check();
            Assert.AreEqual("origin", git_remote_name(originRemote));
            Assert.IsFalse(string.IsNullOrEmpty(git_remote_url(originRemote)));

            // Create a second remote "upstream", list, lookup, and delete
            var upstreamUrl = new Uri(sourceDir).AbsoluteUri;
            git_remote_create(out upstreamRemote, clonedRepo, "upstream", upstreamUrl).Check();
            Assert.AreEqual("upstream", git_remote_name(upstreamRemote));
            Assert.AreEqual(upstreamUrl, git_remote_url(upstreamRemote));

            git_remote_list(out remoteNames, clonedRepo).Check();
            var remotes = remoteNames.ToArray();
            Assert.AreEqual(2, remotes.Length);
            CollectionAssert.Contains(remotes, "origin");
            CollectionAssert.Contains(remotes, "upstream");

            git_remote_lookup(out lookedUpUpstream, clonedRepo, "upstream").Check();
            Assert.AreEqual(upstreamUrl, git_remote_url(lookedUpUpstream));

            git_remote_delete(clonedRepo, "upstream").Check();
            Assert.AreEqual(GIT_ENOTFOUND, git_remote_lookup(out _, clonedRepo, "upstream").ErrorCode);
        }
        finally
        {
            if (remoteNames.strings != null) git_strarray_dispose(ref remoteNames);
            if (lookedUpUpstream.Handle != 0) git_remote_free(lookedUpUpstream);
            if (upstreamRemote.Handle != 0) git_remote_free(upstreamRemote);
            if (originRemote.Handle != 0) git_remote_free(originRemote);
            if (clonedHead.Handle != 0) git_reference_free(clonedHead);
            if (clonedRepo.Handle != 0) git_repository_free(clonedRepo);
            if (srcRepo.Handle != 0) git_repository_free(srcRepo);
        }
    }
}

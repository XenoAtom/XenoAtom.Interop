// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Collections.Generic;
using System.Text;
using static XenoAtom.Interop.libgit2;

namespace XenoAtom.Interop.Tests;

[TestClass]
public class HistoryAndRefsTests : TestBase
{
    [TestMethod]
    public unsafe void IndexAddFromBufferRemoveWriteAndWriteTree()
    {
        var repoDir = CreateTempFolder("index");
        git_repository repo = default;
        git_index index = default;
        git_tree tree = default;

        try
        {
            repo = InitRepository(repoDir, initialHead: "main");
            File.WriteAllText(Path.Combine(repoDir, "disk.txt"), "from disk\n");
            File.WriteAllText(Path.Combine(repoDir, "obsolete.txt"), "to remove\n");

            git_repository_index(out index, repo).Check();
            git_index_add_bypath(index, "disk.txt").Check();
            git_index_add_bypath(index, "obsolete.txt").Check();

            // Add an entry purely from an in-memory buffer
            byte[] memContent = Encoding.UTF8.GetBytes("from memory buffer\n");
            var memEntry = new git_index_entry
            {
                mode = (uint)GIT_FILEMODE_BLOB,
                path_string = "virtual/inmem.txt",
            };
            try
            {
                fixed (byte* pMem = memContent)
                {
                    git_index_add_from_buffer(index, in memEntry, pMem, (nuint)memContent.Length).Check();
                }
            }
            finally
            {
                memEntry.Dispose();
            }

            Assert.AreEqual((nuint)3, git_index_entrycount(index));

            var fetchedMem = git_index_get_bypath(index, "virtual/inmem.txt", (int)GIT_INDEX_STAGE_NORMAL);
            Assert.IsTrue(fetchedMem != null);
            Assert.AreEqual("virtual/inmem.txt", fetchedMem->path_string);
            Assert.AreEqual((uint)memContent.Length, fetchedMem->file_size);
            Assert.AreEqual((uint)GIT_FILEMODE_BLOB, fetchedMem->mode);

            // Remove one entry
            git_index_remove_bypath(index, "obsolete.txt").Check();
            Assert.AreEqual((nuint)2, git_index_entrycount(index));
            Assert.IsTrue(git_index_get_bypath(index, "obsolete.txt", (int)GIT_INDEX_STAGE_NORMAL) == null);

            git_index_write(index).Check();
            git_index_write_tree(out var treeOid, index).Check();

            git_tree_lookup(out tree, repo, in treeOid).Check();
            Assert.AreNotEqual(0, git_tree_entry_byname(tree, "disk.txt").Handle);
            Assert.AreNotEqual(0, git_tree_entry_byname(tree, "virtual").Handle);
            Assert.AreEqual(0, git_tree_entry_byname(tree, "obsolete.txt").Handle);
        }
        finally
        {
            if (tree.Handle != 0) git_tree_free(tree);
            if (index.Handle != 0) git_index_free(index);
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }

    [TestMethod]
    public unsafe void MultiCommitHistoryWithParentsAndMergeCommit()
    {
        var repoDir = CreateTempFolder("commits");
        git_repository repo = default;
        git_commit mergeCommit = default;
        git_commit parent0 = default;
        git_commit parent1 = default;

        try
        {
            repo = InitRepository(repoDir, initialHead: "main");

            WriteAndStageFile(repo, repoDir, "base.txt", "base\n");
            var rootOid = CommitIndex(repo, "Root commit", unixTimeSeconds: 1700000100);

            WriteAndStageFile(repo, repoDir, "left.txt", "left\n");
            var leftOid = CommitIndex(repo, "Left commit", unixTimeSeconds: 1700000200, updateRef: "HEAD", parentOids: [rootOid]);

            WriteAndStageFile(repo, repoDir, "right.txt", "right\n");
            var rightOid = CommitIndex(repo, "Right commit", unixTimeSeconds: 1700000300, updateRef: null, parentOids: [rootOid]);

            WriteAndStageFile(repo, repoDir, "merged.txt", "merged\n");
            var mergeOid = CommitIndex(repo, "Merge commit", "Merger", "merger@example.com", unixTimeSeconds: 1700000400, updateRef: "HEAD", parentOids: [leftOid, rightOid]);

            git_commit_lookup(out mergeCommit, repo, in mergeOid).Check();
            Assert.AreEqual("Merge commit", git_commit_message(mergeCommit));
            Assert.AreEqual(2u, git_commit_parentcount(mergeCommit));
            Assert.AreEqual(1700000400L, (long)git_commit_time(mergeCommit));

            var author = git_commit_author(mergeCommit);
            Assert.IsTrue(author != null);
            Assert.AreEqual("Merger", author->name_string);
            Assert.AreEqual("merger@example.com", author->email_string);

            Assert.AreEqual(leftOid, *git_commit_parent_id(mergeCommit, 0));
            Assert.AreEqual(rightOid, *git_commit_parent_id(mergeCommit, 1));

            git_commit_parent(out parent0, mergeCommit, 0).Check();
            git_commit_parent(out parent1, mergeCommit, 1).Check();
            Assert.AreEqual("Left commit", git_commit_message(parent0));
            Assert.AreEqual("Right commit", git_commit_message(parent1));
            Assert.AreEqual(1u, git_commit_parentcount(parent0));
            Assert.AreEqual(rootOid, *git_commit_parent_id(parent0, 0));
        }
        finally
        {
            if (parent1.Handle != 0) git_commit_free(parent1);
            if (parent0.Handle != 0) git_commit_free(parent0);
            if (mergeCommit.Handle != 0) git_commit_free(mergeCommit);
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }

    [TestMethod]
    public unsafe void BranchesReferencesAndTags()
    {
        var repoDir = CreateTempFolder("refs-tags");
        git_repository repo = default;
        git_commit c1 = default;
        git_commit c2 = default;
        git_reference devBranch = default;
        git_reference renamedBranch = default;
        git_reference lookedUpBranch = default;
        git_branch_iterator branchIter = default;
        git_reference directRef = default;
        git_reference symRef = default;
        git_reference dwimRef = default;
        git_reference resolvedRef = default;
        git_object c2Obj = default;
        git_signature* tagger = null;
        git_tag annotatedTag = default;
        git_strarray tagList = default;

        try
        {
            repo = InitRepository(repoDir, initialHead: "main");

            WriteAndStageFile(repo, repoDir, "file.txt", "v1\n");
            var oid1 = CommitIndex(repo, "Commit 1", unixTimeSeconds: 1700001000);
            WriteAndStageFile(repo, repoDir, "file.txt", "v2\n");
            var oid2 = CommitIndex(repo, "Commit 2", unixTimeSeconds: 1700002000);

            git_commit_lookup(out c1, repo, in oid1).Check();
            git_commit_lookup(out c2, repo, in oid2).Check();

            // Branches: create, lookup, move, iterate, delete
            git_branch_create(out devBranch, repo, "dev", c1, 0).Check();
            git_branch_name(out string? devName, devBranch).Check();
            Assert.AreEqual("dev", devName);
            Assert.AreEqual(0, git_branch_is_head(devBranch));

            git_branch_move(out renamedBranch, devBranch, "develop", 0).Check();
            git_branch_lookup(out lookedUpBranch, repo, "develop", GIT_BRANCH_LOCAL).Check();
            Assert.AreEqual(oid1, *git_reference_target(lookedUpBranch));

            // Iterate all local branches
            var foundBranches = new List<string>();
            git_branch_iterator_new(out branchIter, repo, GIT_BRANCH_LOCAL).Check();
            while (true)
            {
                var nextRes = git_branch_next(out var bRef, out var bType, branchIter);
                if (nextRes.ErrorCode == GIT_ITEROVER)
                {
                    break;
                }

                nextRes.Check();
                try
                {
                    Assert.AreEqual(GIT_BRANCH_LOCAL, bType);
                    git_branch_name(out string? bName, bRef).Check();
                    foundBranches.Add(bName!);
                }
                finally
                {
                    git_reference_free(bRef);
                }
            }

            CollectionAssert.Contains(foundBranches, "develop");
            Assert.IsTrue(foundBranches.Count >= 2, "Expected default branch + develop");

            // Delete branch and verify it no longer exists
            git_branch_delete(lookedUpBranch).Check();
            var deletedLookup = git_branch_lookup(out _, repo, "develop", GIT_BRANCH_LOCAL);
            Assert.AreEqual(GIT_ENOTFOUND, deletedLookup.ErrorCode);

            // References: direct, symbolic, dwim, resolve
            git_reference_create(out directRef, repo, "refs/custom/release", in oid2, 0, "create custom ref").Check();
            Assert.AreEqual(oid2, *git_reference_target(directRef));

            git_reference_symbolic_create(out symRef, repo, "refs/heads/alias", "refs/custom/release", 0, "create symbolic ref").Check();
            Assert.AreEqual("refs/custom/release", git_reference_symbolic_target(symRef));

            // git_reference_lookup returns the symbolic reference itself; git_reference_resolve peels it to the target.
            git_reference_resolve(out resolvedRef, symRef).Check();
            Assert.AreEqual("refs/custom/release", git_reference_name(resolvedRef));
            Assert.AreEqual(oid2, *git_reference_target(resolvedRef));

            // git_reference_dwim resolves shorthand names (and follows symbolic refs)
            git_reference_dwim(out dwimRef, repo, "alias").Check();
            Assert.AreEqual("refs/custom/release", git_reference_name(dwimRef));
            Assert.AreEqual(oid2, *git_reference_target(dwimRef));

            // Tags: lightweight & annotated, lookup, list, delete
            git_object_lookup(out c2Obj, repo, in oid2, GIT_OBJECT_COMMIT).Check();
            git_tag_create_lightweight(out var lwTagTarget, repo, "v0.1-light", c2Obj, 0).Check();
            Assert.AreEqual(oid2, lwTagTarget);

            git_signature_new(out tagger, "Release Bot", "bot@example.com", 1700003000, 0).Check();
            git_tag_create(out var annTagOid, repo, "v1.0.0", c2Obj, in *tagger, "Release 1.0.0", 0).Check();

            git_tag_lookup(out annotatedTag, repo, in annTagOid).Check();
            Assert.AreEqual("v1.0.0", git_tag_name(annotatedTag));
            Assert.AreEqual("Release 1.0.0", git_tag_message(annotatedTag));
            Assert.AreEqual(oid2, *git_tag_target_id(annotatedTag));

            git_tag_list(out tagList, repo).Check();
            var tags = tagList.ToArray();
            Assert.AreEqual(2, tags.Length);
            CollectionAssert.Contains(tags, "v0.1-light");
            CollectionAssert.Contains(tags, "v1.0.0");

            git_tag_delete(repo, "v0.1-light").Check();
            git_strarray_dispose(ref tagList);
            tagList = default;

            git_tag_list(out tagList, repo).Check();
            tags = tagList.ToArray();
            Assert.AreEqual(1, tags.Length);
            Assert.AreEqual("v1.0.0", tags[0]);
        }
        finally
        {
            if (tagList.strings != null) git_strarray_dispose(ref tagList);
            if (annotatedTag.Handle != 0) git_tag_free(annotatedTag);
            if (tagger != null) git_signature_free(tagger);
            if (c2Obj.Handle != 0) git_object_free(c2Obj);
            if (resolvedRef.Handle != 0) git_reference_free(resolvedRef);
            if (dwimRef.Handle != 0) git_reference_free(dwimRef);
            if (symRef.Handle != 0) git_reference_free(symRef);
            if (directRef.Handle != 0) git_reference_free(directRef);
            if (branchIter.Handle != 0) git_branch_iterator_free(branchIter);
            if (lookedUpBranch.Handle != 0) git_reference_free(lookedUpBranch);
            if (renamedBranch.Handle != 0) git_reference_free(renamedBranch);
            if (devBranch.Handle != 0) git_reference_free(devBranch);
            if (c2.Handle != 0) git_commit_free(c2);
            if (c1.Handle != 0) git_commit_free(c1);
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }

    [TestMethod]
    public unsafe void RevwalkSortingHideRangeAndRevparseSingle()
    {
        var repoDir = CreateTempFolder("revwalk");
        git_repository repo = default;
        git_revwalk walk = default;
        git_object revHead = default;
        git_object revParent = default;
        git_object revTree = default;
        git_object revShort = default;

        try
        {
            repo = InitRepository(repoDir, initialHead: "main");

            // 4 linear commits with strictly increasing timestamps
            WriteAndStageFile(repo, repoDir, "step.txt", "1\n");
            var oid1 = CommitIndex(repo, "C1", unixTimeSeconds: 1700000100);
            WriteAndStageFile(repo, repoDir, "step.txt", "2\n");
            var oid2 = CommitIndex(repo, "C2", unixTimeSeconds: 1700000200);
            WriteAndStageFile(repo, repoDir, "step.txt", "3\n");
            var oid3 = CommitIndex(repo, "C3", unixTimeSeconds: 1700000300);
            WriteAndStageFile(repo, repoDir, "step.txt", "4\n");
            var oid4 = CommitIndex(repo, "C4", unixTimeSeconds: 1700000400);

            git_revwalk_new(out walk, repo).Check();

            // 1. GIT_SORT_TIME (newest first)
            git_revwalk_sorting(walk, GIT_SORT_TIME).Check();
            git_revwalk_push_head(walk).Check();
            var timeOrder = DrainWalk(walk);
            CollectionAssert.AreEqual(new[] { oid4, oid3, oid2, oid1 }, timeOrder);

            // 2. GIT_SORT_TOPOLOGICAL | GIT_SORT_REVERSE (oldest first)
            git_revwalk_reset(walk).Check();
            git_revwalk_sorting(walk, GIT_SORT_TOPOLOGICAL | GIT_SORT_REVERSE).Check();
            git_revwalk_push_head(walk).Check();
            var reverseOrder = DrainWalk(walk);
            CollectionAssert.AreEqual(new[] { oid1, oid2, oid3, oid4 }, reverseOrder);

            // 3. git_revwalk_hide (hide oid2 and its ancestors -> only oid4, oid3)
            git_revwalk_reset(walk).Check();
            git_revwalk_sorting(walk, GIT_SORT_TOPOLOGICAL).Check();
            git_revwalk_push(walk, in oid4).Check();
            git_revwalk_hide(walk, in oid2).Check();
            var afterHide = DrainWalk(walk);
            CollectionAssert.AreEqual(new[] { oid4, oid3 }, afterHide);

            // 4. git_revwalk_push_range ("oid1..oid3" -> oid3, oid2)
            git_revwalk_reset(walk).Check();
            git_revwalk_sorting(walk, GIT_SORT_TOPOLOGICAL).Check();
            git_revwalk_push_range(walk, $"{oid1}..{oid3}").Check();
            var rangeWalk = DrainWalk(walk);
            CollectionAssert.AreEqual(new[] { oid3, oid2 }, rangeWalk);

            // 5. git_revparse_single
            git_revparse_single(out revHead, repo, "HEAD").Check();
            Assert.AreEqual(GIT_OBJECT_COMMIT, git_object_type(revHead));
            Assert.AreEqual(oid4, *git_object_id(revHead));

            git_revparse_single(out revParent, repo, "HEAD~2").Check();
            Assert.AreEqual(oid2, *git_object_id(revParent));

            git_revparse_single(out revTree, repo, "HEAD^{tree}").Check();
            Assert.AreEqual(GIT_OBJECT_TREE, git_object_type(revTree));

            var abbrev = oid3.ToString().Substring(0, 10);
            git_revparse_single(out revShort, repo, abbrev).Check();
            Assert.AreEqual(oid3, *git_object_id(revShort));
        }
        finally
        {
            if (revShort.Handle != 0) git_object_free(revShort);
            if (revTree.Handle != 0) git_object_free(revTree);
            if (revParent.Handle != 0) git_object_free(revParent);
            if (revHead.Handle != 0) git_object_free(revHead);
            if (walk.Handle != 0) git_revwalk_free(walk);
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }

    private static List<git_oid> DrainWalk(git_revwalk walk)
    {
        var list = new List<git_oid>();
        while (true)
        {
            var res = git_revwalk_next(out var oid, walk);
            if (res.ErrorCode == GIT_ITEROVER)
            {
                break;
            }

            res.Check();
            list.Add(oid);
        }

        return list;
    }
}

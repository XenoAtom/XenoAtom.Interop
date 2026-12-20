// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.libgit2;

[TestClass]
public class BasicTests : TestBase
{
    [TestMethod]
    public unsafe void TestSimple()
    {
        SetupTestFolder();

        git_repository initRepo = default;
        git_index initIndex = default;
        git_tree initTree = default;
        git_signature* initSig = null;
        git_repository repo = default;
        git_revwalk revwalk = default;

        try
        {
            // Create a self-contained repository with a commit so discovery works regardless of build output path
            var result = git_repository_init(out initRepo, Environment.CurrentDirectory, 0);
            Assert.IsTrue(result.Success);
            File.WriteAllText("hello.txt", "hello");
            result = git_repository_index(out initIndex, initRepo);
            Assert.IsTrue(result.Success);
            result = git_index_add_bypath(initIndex, "hello.txt");
            Assert.IsTrue(result.Success);
            result = git_index_write_tree(out var initTreeOid, initIndex);
            Assert.IsTrue(result.Success);
            result = git_tree_lookup(out initTree, initRepo, initTreeOid);
            Assert.IsTrue(result.Success);
            result = git_signature_now(out initSig, "Tester", "tester@example.com");
            Assert.IsTrue(result.Success);
            result = git_commit_create(out _, initRepo, "HEAD", *initSig, *initSig, "UTF-8", "Initial commit", initTree, 0, null);
            Assert.IsTrue(result.Success);
            git_signature_free(initSig);
            initSig = null;
            git_tree_free(initTree);
            initTree = default;
            git_index_free(initIndex);
            initIndex = default;
            git_repository_free(initRepo);
            initRepo = default;

            var nestedDir = Path.Combine(Environment.CurrentDirectory, "sub", "dir");
            Directory.CreateDirectory(nestedDir);

            // Discover the repository path from a nested subdirectory
            string? repoPath;
            git_buf bufOut = default;
            try
            {
                result = git_repository_discover(out bufOut, nestedDir, 0, ReadOnlySpan<char>.Empty);
                Assert.IsTrue(result.Success);
                Assert.IsTrue(bufOut.size > 0);
                repoPath = bufOut.AsString();
            }
            finally
            {
                git_buf_dispose(ref bufOut);
            }

            // Open this repository
            result = git_repository_open_ext(out repo, nestedDir, 0, default);
            Assert.IsTrue(result.Success);
            var repoPath2 = git_repository_path(repo);
            Assert.AreEqual(repoPath, repoPath2);

            // Iterate over the commits
            result = git_revwalk_new(out revwalk, repo);
            Assert.IsTrue(result.Success);
            result = git_revwalk_sorting(revwalk, GIT_SORT_TIME | GIT_SORT_REVERSE);
            Assert.IsTrue(result.Success);
            result = git_revwalk_push_head(revwalk);
            Assert.IsTrue(result.Success);

            var messages = new List<string>();
            git_result walkRes;
            while ((walkRes = git_revwalk_next(out var oid, revwalk)) == 0)
            {
                result = git_commit_lookup(out var commit, repo, oid);
                Assert.IsTrue(result.Success);
                try
                {
                    messages.Add(git_commit_message(commit));
                }
                finally
                {
                    git_commit_free(commit);
                }
            }

            Assert.AreEqual(GIT_ITEROVER, walkRes.ErrorCode);
            Assert.AreEqual(1, messages.Count);
            Assert.AreEqual("Initial commit", messages[0]);
        }
        finally
        {
            if (revwalk.Handle != 0) git_revwalk_free(revwalk);
            if (repo.Handle != 0) git_repository_free(repo);
            if (initSig != null) git_signature_free(initSig);
            if (initTree.Handle != 0) git_tree_free(initTree);
            if (initIndex.Handle != 0) git_index_free(initIndex);
            if (initRepo.Handle != 0) git_repository_free(initRepo);
        }
    }

    [TestMethod]
    public void TestGitError()
    {
        var ex = Assert.Throws<LibGit2Exception>(() => git_repository_head(out _, default).Check());
        Assert.AreEqual(git_error_code.GIT_ERROR, ex.ErrorCode);
    }

    [TestMethod]
    public unsafe void TestRepoCommitsAndTags()
    {
        SetupTestFolder();

        git_repository repo = default;
        git_index index = default;
        git_tree tree = default;
        git_signature* signature = null;
        git_object commitObj = default;
        git_strarray tagNamesRaw = default;

        try
        {
            var result = git_repository_init(out repo, Environment.CurrentDirectory, 0);
            Assert.IsTrue(result.Success, $"Cannot initialize git repository at {Environment.CurrentDirectory}");

            File.WriteAllText("readme.md", "This is a HelloWorld file.");

            result = git_repository_index(out index, repo);
            Assert.IsTrue(result.Success, "Cannot get the index");

            result = git_index_add_bypath(index, "readme.md");
            Assert.IsTrue(result.Success, "Cannot add the file to the index");

            result = git_index_write(index);
            Assert.IsTrue(result.Success, "Cannot write the index");

            result = git_index_write_tree(out var treeOid, index);
            Assert.IsTrue(result.Success, "Cannot write the tree");

            result = git_tree_lookup(out tree, repo, treeOid);
            Assert.IsTrue(result.Success, "Cannot lookup the tree");

            result = git_signature_now(out signature, "John", "john@corp.com");
            Assert.IsTrue(result.Success, "Cannot create a signature");

            result = git_commit_create(out var commitOid, repo, "HEAD", *signature, *signature, "UTF-8", "Initial commit", tree, 0, null);
            Assert.IsTrue(result.Success, "Cannot create a commit");

            var idAsString = commitOid.ToString();
            Assert.IsFalse(Regex.Match(idAsString, "^0{40}$").Success, "Invalid commit id");

            result = git_object_lookup(out commitObj, repo, commitOid, GIT_OBJECT_COMMIT);
            Assert.IsTrue(result.Success, "Cannot lookup the object");

            // create a tag
            result = git_tag_create(out _, repo, "v1.0", commitObj, *signature, "This is a tag", 0);
            Assert.IsTrue(result.Success, "Cannot create a tag");

            result = git_tag_list(out tagNamesRaw, repo);
            Assert.IsTrue(result.Success, "Cannot list tags");

            Assert.IsTrue(tagNamesRaw.count == 1, $"No tags found. {tagNamesRaw.count}");
            Assert.IsTrue(tagNamesRaw.strings != null, "No tags found");

            var tagNames = tagNamesRaw.ToArray();
            Assert.IsTrue(tagNames.Length == 1, $"No tags found. {tagNames.Length}");
            Assert.AreEqual("v1.0", tagNames[0]);
        }
        finally
        {
            if (tagNamesRaw.strings != null) git_strarray_dispose(ref tagNamesRaw);
            if (commitObj.Handle != 0) git_object_free(commitObj);
            if (signature != null) git_signature_free(signature);
            if (tree.Handle != 0) git_tree_free(tree);
            if (index.Handle != 0) git_index_free(index);
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }
}

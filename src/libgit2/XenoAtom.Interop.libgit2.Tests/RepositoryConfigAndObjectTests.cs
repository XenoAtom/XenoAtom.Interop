// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Text;
using static XenoAtom.Interop.libgit2;

namespace XenoAtom.Interop.Tests;

[TestClass]
public class RepositoryConfigAndObjectTests : TestBase
{
    [TestMethod]
    public unsafe void RepositoryInitDiscoverOpenBareEmptyAndHead()
    {
        // Normal repository lifecycle
        var normalDir = CreateTempFolder("repo-normal");
        git_repository repo = default;
        git_repository reopened = default;
        git_reference headRef = default;
        git_reference featureRef = default;
        git_commit initialCommit = default;

        try
        {
            repo = InitRepository(normalDir, bare: false);
            Assert.AreEqual(0, git_repository_is_bare(repo));
            Assert.AreEqual(1, git_repository_is_empty(repo).Value);

            WriteAndStageFile(repo, normalDir, "README.md", "# Hello\n");
            var commit1 = CommitIndex(repo, "Initial commit", unixTimeSeconds: 1700000000);
            Assert.AreEqual(0, git_repository_is_empty(repo).Value);

            // Discover from a deeply nested directory
            var nested = Path.Combine(normalDir, "a", "b", "c");
            Directory.CreateDirectory(nested);
            git_buf discoveredBuf = default;
            string discoveredPath;
            try
            {
                git_repository_discover(out discoveredBuf, nested, 0, ReadOnlySpan<char>.Empty).Check();
                discoveredPath = discoveredBuf.AsString()!;
                Assert.IsFalse(string.IsNullOrEmpty(discoveredPath));
            }
            finally
            {
                git_buf_dispose(ref discoveredBuf);
            }

            // Reopen via discovered path
            git_repository_open(out reopened, discoveredPath).Check();
            Assert.AreEqual(0, git_repository_is_bare(reopened));
            Assert.AreEqual(0, git_repository_is_empty(reopened).Value);

            // Create a second branch and switch HEAD via git_repository_set_head
            git_commit_lookup(out initialCommit, reopened, in commit1).Check();
            git_branch_create(out featureRef, reopened, "feature/head-switch", initialCommit, 0).Check();
            git_repository_set_head(reopened, "refs/heads/feature/head-switch").Check();

            git_repository_head(out headRef, reopened).Check();
            Assert.AreEqual("refs/heads/feature/head-switch", git_reference_name(headRef));
            var headOid = git_reference_target(headRef);
            Assert.IsTrue(headOid != null);
            Assert.AreEqual(commit1, *headOid);
        }
        finally
        {
            if (headRef.Handle != 0) git_reference_free(headRef);
            if (featureRef.Handle != 0) git_reference_free(featureRef);
            if (initialCommit.Handle != 0) git_commit_free(initialCommit);
            if (reopened.Handle != 0) git_repository_free(reopened);
            if (repo.Handle != 0) git_repository_free(repo);
        }

        // Bare repository lifecycle
        var bareDir = CreateTempFolder("repo-bare");
        git_repository bareRepo = default;
        git_repository reopenedBare = default;
        try
        {
            git_repository_init(out bareRepo, bareDir, 1).Check();
            Assert.AreEqual(1, git_repository_is_bare(bareRepo));
            Assert.AreEqual(1, git_repository_is_empty(bareRepo).Value);
            Assert.IsNull(git_repository_workdir(bareRepo));

            git_repository_open(out reopenedBare, bareDir).Check();
            Assert.AreEqual(1, git_repository_is_bare(reopenedBare));
        }
        finally
        {
            if (reopenedBare.Handle != 0) git_repository_free(reopenedBare);
            if (bareRepo.Handle != 0) git_repository_free(bareRepo);
        }
    }

    [TestMethod]
    public void ConfigOnDiskRepositoryConfigTypesDeleteAndSnapshot()
    {
        var tempDir = CreateTempFolder("config");
        var standaloneConfigPath = Path.Combine(tempDir, "standalone.gitconfig");
        File.WriteAllText(standaloneConfigPath, string.Empty);

        git_config onDisk = default;
        git_config snap1 = default;
        git_config snap2 = default;
        try
        {
            git_config_open_ondisk(out onDisk, standaloneConfigPath).Check();
            git_config_set_string(onDisk, "custom.greeting", "hello world").Check();
            git_config_set_int32(onDisk, "custom.count", 42).Check();
            git_config_set_bool(onDisk, "custom.enabled", 1).Check();

            git_config_get_int32(out int countVal, onDisk, "custom.count").Check();
            Assert.AreEqual(42, countVal);

            git_config_get_bool(out int boolVal, onDisk, "custom.enabled").Check();
            Assert.AreEqual(1, boolVal);

            // git_config_get_string requires a snapshot
            git_config_snapshot(out snap1, onDisk).Check();
            git_config_get_string(out string? greeting, snap1, "custom.greeting").Check();
            Assert.AreEqual("hello world", greeting);

            // Mutate underlying config and verify snapshot isolation
            git_config_set_string(onDisk, "custom.greeting", "updated").Check();
            git_config_get_string(out string? snap1Greeting, snap1, "custom.greeting").Check();
            Assert.AreEqual("hello world", snap1Greeting);

            git_config_snapshot(out snap2, onDisk).Check();
            git_config_get_string(out string? snap2Greeting, snap2, "custom.greeting").Check();
            Assert.AreEqual("updated", snap2Greeting);

            // Delete entry and verify GIT_ENOTFOUND
            git_config_delete_entry(onDisk, "custom.count").Check();
            var missingRes = git_config_get_int32(out _, onDisk, "custom.count");
            Assert.AreEqual(GIT_ENOTFOUND, missingRes.ErrorCode);
        }
        finally
        {
            if (snap2.Handle != 0) git_config_free(snap2);
            if (snap1.Handle != 0) git_config_free(snap1);
            if (onDisk.Handle != 0) git_config_free(onDisk);
        }

        // Also test git_repository_config
        var repoDir = CreateTempFolder("repo-config");
        git_repository repo = default;
        git_config repoCfg = default;
        git_config repoSnap = default;
        try
        {
            repo = InitRepository(repoDir);
            git_repository_config(out repoCfg, repo).Check();
            git_config_set_string(repoCfg, "xenoatom.mode", "testing").Check();
            git_config_set_bool(repoCfg, "xenoatom.flag", 0).Check();
            git_config_set_int32(repoCfg, "xenoatom.level", -7).Check();

            git_config_snapshot(out repoSnap, repoCfg).Check();
            git_config_get_string(out string? mode, repoSnap, "xenoatom.mode").Check();
            git_config_get_bool(out int flag, repoSnap, "xenoatom.flag").Check();
            git_config_get_int32(out int level, repoSnap, "xenoatom.level").Check();

            Assert.AreEqual("testing", mode);
            Assert.AreEqual(0, flag);
            Assert.AreEqual(-7, level);
        }
        finally
        {
            if (repoSnap.Handle != 0) git_config_free(repoSnap);
            if (repoCfg.Handle != 0) git_config_free(repoCfg);
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }

    [TestMethod]
    public unsafe void BlobsOidsAndTreeBuilder()
    {
        var repoDir = CreateTempFolder("objects");
        git_repository repo = default;
        git_blob textBlob = default;
        git_blob binaryBlob = default;
        git_treebuilder subBuilder = default;
        git_treebuilder rootBuilder = default;
        git_tree rootTree = default;
        git_tree_entry nestedEntry = default;

        try
        {
            repo = InitRepository(repoDir);

            // Well-known Git SHA-1 of "hello world\n"
            byte[] textBytes = Encoding.UTF8.GetBytes("hello world\n");
            git_blob_create_from_buffer(out var textOid, repo, textBytes).Check();
            Assert.AreEqual("3b18e512dba79e4c8300dd08aeb37f8e728b8dad", textOid.ToString());

            // Binary blob containing NUL bytes
            byte[] binaryBytes = [0x89, 0x50, 0x4E, 0x47, 0x00, 0x01, 0x02, 0xFF];
            git_blob_create_from_buffer(out var binaryOid, repo, binaryBytes).Check();

            // Lookup blobs and inspect rawcontent, rawsize, is_binary
            git_blob_lookup(out textBlob, repo, in textOid).Check();
            Assert.AreEqual((ulong)textBytes.Length, (ulong)git_blob_rawsize(textBlob));
            Assert.AreEqual(0, git_blob_is_binary(textBlob));
            Assert.AreEqual(0, git_blob_data_is_binary(textBytes));
            var rawTextSpan = new ReadOnlySpan<byte>(git_blob_rawcontent(textBlob), (int)(ulong)git_blob_rawsize(textBlob));
            Assert.IsTrue(rawTextSpan.SequenceEqual(textBytes));

            git_blob_lookup(out binaryBlob, repo, in binaryOid).Check();
            Assert.AreEqual((ulong)binaryBytes.Length, (ulong)git_blob_rawsize(binaryBlob));
            Assert.AreEqual(1, git_blob_is_binary(binaryBlob));
            Assert.AreEqual(1, git_blob_data_is_binary(binaryBytes));
            var rawBinSpan = new ReadOnlySpan<byte>(git_blob_rawcontent(binaryBlob), (int)(ulong)git_blob_rawsize(binaryBlob));
            Assert.IsTrue(rawBinSpan.SequenceEqual(binaryBytes));

            // OID operations: fromstr, tostr, cmp, equal, streq, is_zero
            Assert.AreEqual(0, git_oid_fromstr(out var parsedOid, "3b18e512dba79e4c8300dd08aeb37f8e728b8dad"));
            Assert.AreEqual(1, git_oid_equal(in textOid, in parsedOid));
            Assert.AreEqual(0, git_oid_cmp(in textOid, in parsedOid));
            Assert.AreEqual(0, git_oid_streq(in parsedOid, "3b18e512dba79e4c8300dd08aeb37f8e728b8dad"));
            Assert.AreEqual(0, git_oid_is_zero(in parsedOid));
            Assert.AreEqual(1, git_oid_is_zero(default(git_oid)));

            Assert.AreEqual(0, git_oid_equal(in textOid, in binaryOid));
            Assert.AreNotEqual(0, git_oid_cmp(in textOid, in binaryOid));
            Assert.IsTrue(textOid == parsedOid);
            Assert.IsTrue(textOid != binaryOid);
            Assert.AreEqual(textOid.GetHashCode(), parsedOid.GetHashCode());

            byte* hexBuf = stackalloc byte[41];
            var strPtr = git_oid_tostr(hexBuf, 41, in parsedOid);
            Assert.AreEqual("3b18e512dba79e4c8300dd08aeb37f8e728b8dad", LibGit2Helper.UnmanagedUtf8StringToString(strPtr));

            // Truncated tostr (e.g., 8 bytes -> 7 hex chars + NUL)
            var shortPtr = git_oid_tostr(hexBuf, 8, in parsedOid);
            Assert.AreEqual("3b18e51", LibGit2Helper.UnmanagedUtf8StringToString(shortPtr));

            // TreeBuilder: build a nested subtree and a root tree
            git_treebuilder_new(out subBuilder, repo, default).Check();
            git_treebuilder_insert(out _, subBuilder, "data.bin", in binaryOid, GIT_FILEMODE_BLOB).Check();
            Assert.AreEqual((nuint)1, git_treebuilder_entrycount(subBuilder));
            git_treebuilder_write(out var subTreeOid, subBuilder).Check();

            git_treebuilder_new(out rootBuilder, repo, default).Check();
            git_treebuilder_insert(out _, rootBuilder, "hello.txt", in textOid, GIT_FILEMODE_BLOB).Check();
            git_treebuilder_insert(out _, rootBuilder, "run.sh", in textOid, GIT_FILEMODE_BLOB_EXECUTABLE).Check();
            git_treebuilder_insert(out _, rootBuilder, "temp.txt", in textOid, GIT_FILEMODE_BLOB).Check();
            git_treebuilder_insert(out _, rootBuilder, "assets", in subTreeOid, GIT_FILEMODE_TREE).Check();
            Assert.AreEqual((nuint)4, git_treebuilder_entrycount(rootBuilder));

            git_treebuilder_remove(rootBuilder, "temp.txt").Check();
            Assert.AreEqual((nuint)3, git_treebuilder_entrycount(rootBuilder));
            Assert.AreEqual(0, git_treebuilder_get(rootBuilder, "temp.txt").Handle);

            git_treebuilder_write(out var rootTreeOid, rootBuilder).Check();
            git_tree_lookup(out rootTree, repo, in rootTreeOid).Check();
            Assert.AreEqual((nuint)3, git_tree_entrycount(rootTree));

            // Inspect entries via git_tree_entry_byname
            var helloEntry = git_tree_entry_byname(rootTree, "hello.txt");
            Assert.AreNotEqual(0, helloEntry.Handle);
            Assert.AreEqual("hello.txt", git_tree_entry_name(helloEntry));
            Assert.AreEqual(GIT_OBJECT_BLOB, git_tree_entry_type(helloEntry));
            Assert.AreEqual(GIT_FILEMODE_BLOB, git_tree_entry_filemode(helloEntry));
            Assert.AreEqual(textOid, *git_tree_entry_id(helloEntry));

            var scriptEntry = git_tree_entry_byname(rootTree, "run.sh");
            Assert.AreEqual(GIT_FILEMODE_BLOB_EXECUTABLE, git_tree_entry_filemode(scriptEntry));

            var assetsEntry = git_tree_entry_byname(rootTree, "assets");
            Assert.AreEqual(GIT_OBJECT_TREE, git_tree_entry_type(assetsEntry));
            Assert.AreEqual(subTreeOid, *git_tree_entry_id(assetsEntry));

            // Lookup nested entry by path (must be freed!)
            Assert.AreEqual(0, git_tree_entry_bypath(out nestedEntry, rootTree, "assets/data.bin"));
            Assert.AreEqual("data.bin", git_tree_entry_name(nestedEntry));
            Assert.AreEqual(binaryOid, *git_tree_entry_id(nestedEntry));
        }
        finally
        {
            if (nestedEntry.Handle != 0) git_tree_entry_free(nestedEntry);
            if (rootTree.Handle != 0) git_tree_free(rootTree);
            if (rootBuilder.Handle != 0) git_treebuilder_free(rootBuilder);
            if (subBuilder.Handle != 0) git_treebuilder_free(subBuilder);
            if (binaryBlob.Handle != 0) git_blob_free(binaryBlob);
            if (textBlob.Handle != 0) git_blob_free(textBlob);
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }
}

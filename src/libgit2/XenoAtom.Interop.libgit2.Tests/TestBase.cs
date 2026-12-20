// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Collections.Generic;
using static XenoAtom.Interop.libgit2;

// Tests mutate process-global state (Environment.CurrentDirectory, git_libgit2_opts, and
// ref-counted git_libgit2_init/shutdown), so execution must remain serialized.
[assembly: DoNotParallelize]

namespace XenoAtom.Interop.Tests;

public abstract class TestBase
{
    private string _previousCurrentDirectory = string.Empty;
    private readonly List<string> _tempFolders = new();

    public TestContext? TestContext { get; set; }

    public string? CurrentTestFolder { get; private set; }

    [TestInitialize]
    public void Initialize()
    {
        _previousCurrentDirectory = Environment.CurrentDirectory;
        var status = git_libgit2_init();
        Assert.IsTrue(status.Success, "Failed to initialize libgit2");
    }

    /// <summary>
    /// Creates an isolated temporary folder for the current test and sets it as the current directory.
    /// </summary>
    public string SetupTestFolder()
    {
        var prefix = TestContext?.TestName ?? "libgit2";
        var folder = CreateTempFolder(prefix);
        CurrentTestFolder = folder;
        Directory.SetCurrentDirectory(folder);
        return folder;
    }

    /// <summary>
    /// Creates an additional isolated temporary folder that will be automatically deleted during test cleanup.
    /// </summary>
    protected string CreateTempFolder(string suffix = "tmp")
    {
        var folder = TestPlatform.CreateTempDirectory($"libgit2-{suffix}");
        _tempFolders.Add(folder);
        return folder;
    }

    /// <summary>
    /// Initializes a repository with explicit <c>user.name</c>, <c>user.email</c>, and
    /// <c>core.autocrlf=false</c> config entries, optionally pinning the initial branch name.
    /// </summary>
    protected static git_repository InitRepository(string path, bool bare = false, string? initialHead = null)
    {
        git_repository repo;
        if (initialHead is null)
        {
            git_repository_init(out repo, path, bare ? 1u : 0u).Check();
        }
        else
        {
            git_repository_init_options_init(out var initOpts, GIT_REPOSITORY_INIT_OPTIONS_VERSION).Check();
            initOpts.flags = GIT_REPOSITORY_INIT_MKPATH | (bare ? GIT_REPOSITORY_INIT_BARE : 0);
            initOpts.initial_head_string = initialHead;
            try
            {
                git_repository_init_ext(out repo, path, in initOpts).Check();
            }
            finally
            {
                initOpts.Dispose();
            }
        }

        try
        {
            git_config config = default;
            try
            {
                git_repository_config(out config, repo).Check();
                git_config_set_string(config, "user.name", "Test User").Check();
                git_config_set_string(config, "user.email", "test@example.com").Check();
                git_config_set_bool(config, "core.autocrlf", 0).Check();
            }
            finally
            {
                if (config.Handle != 0)
                {
                    git_config_free(config);
                }
            }

            return repo;
        }
        catch
        {
            git_repository_free(repo);
            throw;
        }
    }

    /// <summary>
    /// Writes a file in the repository working directory (creating parent directories if needed) and stages it in the index.
    /// </summary>
    protected static void WriteAndStageFile(git_repository repo, string repoRoot, string relativePath, string content)
    {
        var fullPath = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(fullPath, content);

        git_index index = default;
        try
        {
            git_repository_index(out index, repo).Check();
            git_index_add_bypath(index, relativePath).Check();
            git_index_write(index).Check();
        }
        finally
        {
            if (index.Handle != 0)
            {
                git_index_free(index);
            }
        }
    }

    /// <summary>
    /// Commits the current index tree to the given reference (defaults to HEAD) with optional explicit parents and timestamp.
    /// </summary>
    protected static unsafe git_oid CommitIndex(
        git_repository repo,
        string message,
        string authorName = "Test Author",
        string authorEmail = "author@example.com",
        long? unixTimeSeconds = null,
        string? updateRef = "HEAD",
        ReadOnlySpan<git_oid> parentOids = default,
        bool useHeadAsParent = true)
    {
        git_index index = default;
        git_tree tree = default;
        git_signature* sig = null;
        git_reference headRef = default;
        var parentCommits = new List<git_commit>();

        try
        {
            git_repository_index(out index, repo).Check();
            git_index_write_tree(out var treeOid, index).Check();
            git_tree_lookup(out tree, repo, in treeOid).Check();

            if (unixTimeSeconds.HasValue)
            {
                git_signature_new(out sig, authorName, authorEmail, unixTimeSeconds.Value, 0).Check();
            }
            else
            {
                git_signature_now(out sig, authorName, authorEmail).Check();
            }

            if (!parentOids.IsEmpty)
            {
                foreach (var pOid in parentOids)
                {
                    git_commit_lookup(out var pCommit, repo, in pOid).Check();
                    parentCommits.Add(pCommit);
                }
            }
            else if (useHeadAsParent && git_repository_head(out headRef, repo).Success)
            {
                var headTarget = git_reference_target(headRef);
                if (headTarget != null)
                {
                    git_commit_lookup(out var headCommit, repo, in *headTarget).Check();
                    parentCommits.Add(headCommit);
                }
            }

            var parentsArray = parentCommits.ToArray();
            git_oid commitOid;
            fixed (git_commit* parentsPtr = parentsArray)
            {
                ReadOnlySpan<char> refSpan = updateRef is null ? ReadOnlySpan<char>.Empty : updateRef.AsSpan();
                git_commit_create(out commitOid, repo, refSpan, in *sig, in *sig, "UTF-8", message, tree, (nuint)parentsArray.Length, parentsPtr).Check();
            }

            return commitOid;
        }
        finally
        {
            foreach (var pCommit in parentCommits)
            {
                if (pCommit.Handle != 0)
                {
                    git_commit_free(pCommit);
                }
            }

            if (headRef.Handle != 0)
            {
                git_reference_free(headRef);
            }

            if (sig != null)
            {
                git_signature_free(sig);
            }

            if (tree.Handle != 0)
            {
                git_tree_free(tree);
            }

            if (index.Handle != 0)
            {
                git_index_free(index);
            }
        }
    }

    protected static (int Major, int Minor, int Rev) GetRuntimeVersion()
    {
        git_libgit2_version(out int major, out int minor, out int rev).Check();
        return (major, minor, rev);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try
        {
            if (!string.IsNullOrEmpty(_previousCurrentDirectory) && Directory.Exists(_previousCurrentDirectory))
            {
                Directory.SetCurrentDirectory(_previousCurrentDirectory);
            }
        }
        finally
        {
            CurrentTestFolder = null;

            foreach (var folder in _tempFolders)
            {
                RecursiveDelete(folder);
            }

            _tempFolders.Clear();

            var status = git_libgit2_shutdown();
            Assert.IsTrue(status.Success, "Failed to shutdown libgit2");
        }
    }

    protected static void RecursiveDelete(string folder)
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var fileInfo = new FileInfo(file);
                if (fileInfo.Attributes != FileAttributes.Normal)
                {
                    fileInfo.Attributes = FileAttributes.Normal;
                }

                fileInfo.Delete();
            }

            foreach (var subFolder in Directory.EnumerateDirectories(folder))
            {
                RecursiveDelete(subFolder);
            }

            Directory.Delete(folder);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Warning: failed to clean up temporary directory '{folder}': {ex.Message}");
        }
    }
}

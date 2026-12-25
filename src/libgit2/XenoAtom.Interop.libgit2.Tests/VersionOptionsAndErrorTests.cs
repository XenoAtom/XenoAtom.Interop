// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using static XenoAtom.Interop.libgit2;

namespace XenoAtom.Interop.Tests;

[TestClass]
public class VersionOptionsAndErrorTests : TestBase
{
    /// <summary>
    /// The library of Alpine has the ABI of the binding, which is the one of a minor version. Its patch version can be another one: Alpine updates it at any time.
    /// </summary>
    [TestMethod]
    public void VersionAndPrerelease()
    {
        var bindingVersion = Version.Parse(LIBGIT2_VERSION);
        var (major, minor, rev) = GetRuntimeVersion();
        Assert.AreEqual(bindingVersion.Major, major, $"The binding is for libgit2 {LIBGIT2_VERSION}, got {major}.{minor}.{rev}");
        Assert.IsTrue(rev >= 0);

        if (TestPlatform.IsAlpineTestEnvironment)
        {
            Assert.AreEqual(bindingVersion.Minor, minor, $"The binding is for libgit2 {LIBGIT2_VERSION}, got {major}.{minor}.{rev}");
        }
        else
        {
            // LibGit2Sharp.NativeBinaries has an older version than the binding
            Assert.IsTrue(minor >= 8, $"Expected libgit2 minor version >= 8, got {major}.{minor}.{rev}");
        }

        // Stable release builds return null from git_libgit2_prerelease
        var prerelease = git_libgit2_prerelease();
        Assert.IsNull(prerelease);
    }

    [TestMethod]
    public void FeaturesAndFeatureBackends()
    {
        var features = git_libgit2_features();
        Assert.IsTrue(features.HasFlag(GIT_FEATURE_THREADS), $"Expected GIT_FEATURE_THREADS in {features}");

        var (major, minor, rev) = GetRuntimeVersion();
        bool isLibgit2_1_9_OrNewer = major > 1 || (major == 1 && minor >= 9);
        if (TestPlatform.IsAlpineTestEnvironment)
        {
            Assert.IsTrue(isLibgit2_1_9_OrNewer, $"Expected libgit2 >= 1.9 on Alpine, got {major}.{minor}.{rev}");
        }

        if (isLibgit2_1_9_OrNewer)
        {
            Assert.IsTrue(features.HasFlag(GIT_FEATURE_SHA1), $"Expected GIT_FEATURE_SHA1 in {features}");
            Assert.IsTrue(features.HasFlag(GIT_FEATURE_COMPRESSION), $"Expected GIT_FEATURE_COMPRESSION in {features}");
            Assert.IsTrue(features.HasFlag(GIT_FEATURE_HTTP_PARSER), $"Expected GIT_FEATURE_HTTP_PARSER in {features}");
            Assert.IsTrue(features.HasFlag(GIT_FEATURE_REGEX), $"Expected GIT_FEATURE_REGEX in {features}");

            var sha1Backend = git_libgit2_feature_backend(GIT_FEATURE_SHA1);
            Assert.IsFalse(string.IsNullOrEmpty(sha1Backend), "Expected non-empty SHA1 feature backend");

            var compressionBackend = git_libgit2_feature_backend(GIT_FEATURE_COMPRESSION);
            Assert.IsFalse(string.IsNullOrEmpty(compressionBackend), "Expected non-empty compression feature backend");

            if (features.HasFlag(GIT_FEATURE_HTTPS))
            {
                var httpsBackend = git_libgit2_feature_backend(GIT_FEATURE_HTTPS);
                Assert.IsFalse(string.IsNullOrEmpty(httpsBackend), "Expected non-empty HTTPS feature backend");
            }
        }
    }

    [TestMethod]
    public void GlobalOptionsMWindowSize()
    {
        git_libgit2_opts(GIT_OPT_GET_MWINDOW_SIZE, out nuint originalMWindowSize).Check();
        Assert.IsTrue(originalMWindowSize > 0, "Expected default mwindow size > 0");

        const nuint customMWindowSize = 4 * 1024 * 1024;
        try
        {
            git_libgit2_opts(GIT_OPT_SET_MWINDOW_SIZE, customMWindowSize).Check();
            git_libgit2_opts(GIT_OPT_GET_MWINDOW_SIZE, out nuint updatedMWindowSize).Check();
            Assert.AreEqual(customMWindowSize, updatedMWindowSize);
        }
        finally
        {
            git_libgit2_opts(GIT_OPT_SET_MWINDOW_SIZE, originalMWindowSize).Check();
        }

        git_libgit2_opts(GIT_OPT_GET_MWINDOW_SIZE, out nuint restoredMWindowSize).Check();
        Assert.AreEqual(originalMWindowSize, restoredMWindowSize);
    }

    [TestMethod]
    public void GlobalOptionsUserAgentAndProduct()
    {
        git_buf originalAgentBuf = default;
        string? originalAgent;
        try
        {
            git_libgit2_opts(GIT_OPT_GET_USER_AGENT, out originalAgentBuf).Check();
            originalAgent = originalAgentBuf.AsString();
            Assert.IsFalse(string.IsNullOrEmpty(originalAgent));
        }
        finally
        {
            git_buf_dispose(ref originalAgentBuf);
        }

        const string customAgent = "XenoAtom.Interop.libgit2.Tests/1.0";
        try
        {
            git_libgit2_opts(GIT_OPT_SET_USER_AGENT, customAgent).Check();
            git_buf updatedAgentBuf = default;
            try
            {
                git_libgit2_opts(GIT_OPT_GET_USER_AGENT, out updatedAgentBuf).Check();
                Assert.AreEqual(customAgent, updatedAgentBuf.AsString());
            }
            finally
            {
                git_buf_dispose(ref updatedAgentBuf);
            }
        }
        finally
        {
            // Passing NULL (empty span) resets user agent to libgit2's default and avoids
            // leaving a heap-allocated override across git_libgit2_shutdown()/init() cycles.
            git_libgit2_opts(GIT_OPT_SET_USER_AGENT, ReadOnlySpan<char>.Empty).Check();
        }

        git_buf restoredAgentBuf = default;
        try
        {
            git_libgit2_opts(GIT_OPT_GET_USER_AGENT, out restoredAgentBuf).Check();
            Assert.AreEqual(originalAgent, restoredAgentBuf.AsString());
        }
        finally
        {
            git_buf_dispose(ref restoredAgentBuf);
        }

        // GIT_OPT_GET_USER_AGENT_PRODUCT is available in both 1.8.4 and 1.9.7
        git_buf productBuf = default;
        try
        {
            git_libgit2_opts(GIT_OPT_GET_USER_AGENT_PRODUCT, out productBuf).Check();
            Assert.IsFalse(string.IsNullOrEmpty(productBuf.AsString()));
        }
        finally
        {
            git_buf_dispose(ref productBuf);
        }
    }

    [TestMethod]
    public void GlobalOptionsCachedMemoryAndSearchPath()
    {
        git_libgit2_opts(GIT_OPT_GET_CACHED_MEMORY, out nint currentCached, out nint allowedCached).Check();
        Assert.IsTrue(currentCached >= 0);
        Assert.IsTrue(allowedCached > 0);

        git_buf searchPathBuf = default;
        try
        {
            git_libgit2_opts(GIT_OPT_GET_SEARCH_PATH, GIT_CONFIG_LEVEL_GLOBAL, out searchPathBuf).Check();
            Assert.IsNotNull(searchPathBuf.AsString());
        }
        finally
        {
            git_buf_dispose(ref searchPathBuf);
        }
    }

    [TestMethod]
    public void GlobalOptionsExtensionsOwnerValidationAndTimeouts()
    {
        git_strarray extensions = default;
        try
        {
            git_libgit2_opts(GIT_OPT_GET_EXTENSIONS, out extensions).Check();
            Assert.IsTrue(extensions.count > 0, "Expected built-in Git extensions to be reported");
            var extList = extensions.ToArray();
            CollectionAssert.Contains(extList, "noop");
        }
        finally
        {
            git_strarray_dispose(ref extensions);
        }

        git_libgit2_opts(GIT_OPT_GET_OWNER_VALIDATION, out int ownerValidation).Check();
        Assert.IsTrue(ownerValidation == 0 || ownerValidation == 1);

        git_libgit2_opts(GIT_OPT_GET_SERVER_CONNECT_TIMEOUT, out int originalTimeout).Check();
        try
        {
            git_libgit2_opts(GIT_OPT_SET_SERVER_CONNECT_TIMEOUT, 4321).Check();
            git_libgit2_opts(GIT_OPT_GET_SERVER_CONNECT_TIMEOUT, out int updatedTimeout).Check();
            Assert.AreEqual(4321, updatedTimeout);
        }
        finally
        {
            git_libgit2_opts(GIT_OPT_SET_SERVER_CONNECT_TIMEOUT, originalTimeout).Check();
        }
    }

    [TestMethod]
    public unsafe void GlobalOptionsWithTwoArguments()
    {
        // An int, then a string
        var originalPath = GetGlobalSearchPath();
        try
        {
            var span = CreateTempFolder("search-span").Replace('\\', '/');
            git_libgit2_opts(GIT_OPT_SET_SEARCH_PATH, GIT_CONFIG_LEVEL_GLOBAL, span).Check();
            Assert.AreEqual(span, GetGlobalSearchPath());

            fixed (byte* pointer = "/search/pointer"u8)
            {
                git_libgit2_opts(GIT_OPT_SET_SEARCH_PATH, (int)GIT_CONFIG_LEVEL_GLOBAL, pointer).Check();
            }
            Assert.AreEqual("/search/pointer", GetGlobalSearchPath());
        }
        finally
        {
            git_libgit2_opts(GIT_OPT_SET_SEARCH_PATH, GIT_CONFIG_LEVEL_GLOBAL, originalPath).Check();
        }

        // An array, then its length
        try
        {
            fixed (byte* first = "first-extension"u8, second = "second-extension"u8)
            {
                var names = stackalloc byte*[] { first, second };
                git_libgit2_opts(GIT_OPT_SET_EXTENSIONS, names, 1).Check();
            }

            git_libgit2_opts(GIT_OPT_GET_EXTENSIONS, out git_strarray extensions).Check();
            var extensionNames = extensions.ToArray();
            git_strarray_dispose(ref extensions);
            CollectionAssert.Contains(extensionNames, "first-extension");
            CollectionAssert.DoesNotContain(extensionNames, "second-extension");
        }
        finally
        {
            git_libgit2_opts(GIT_OPT_SET_EXTENSIONS, null, 0).Check();
        }

        // An enum, then a size: 0 is the default of the blobs
        git_libgit2_opts(GIT_OPT_SET_CACHE_OBJECT_LIMIT, GIT_OBJECT_BLOB, 0).Check();
        Assert.IsTrue(git_libgit2_opts(GIT_OPT_SET_CACHE_OBJECT_LIMIT, (git_object_t)100, 0).Failure, "Expected the type to be out of range");

        // Two strings: no TLS backend can load a file that does not exist
        var missingFile = Path.Combine(CreateTempFolder("certificates"), "missing.pem");
        Assert.IsTrue(git_libgit2_opts(GIT_OPT_SET_SSL_CERT_LOCATIONS, missingFile, default(ReadOnlySpan<char>)).Failure);
    }

    [TestMethod]
    public void GlobalOptionsCacheMaxSize()
    {
        git_libgit2_opts(GIT_OPT_GET_CACHED_MEMORY, out nint _, out nint originalMaxSize).Check();
        const nint customMaxSize = 32 * 1024 * 1024;
        try
        {
            git_libgit2_opts(GIT_OPT_SET_CACHE_MAX_SIZE, customMaxSize).Check();
            git_libgit2_opts(GIT_OPT_GET_CACHED_MEMORY, out nint _, out nint updatedMaxSize).Check();
            Assert.AreEqual(customMaxSize, updatedMaxSize);
        }
        finally
        {
            git_libgit2_opts(GIT_OPT_SET_CACHE_MAX_SIZE, originalMaxSize).Check();
        }
    }

    [TestMethod]
    public void GlobalOptionsLibgit2_1_9_5_PackMaxObjectSize()
    {
        // GIT_OPT_GET_PACK_MAX_OBJECT_SIZE / GIT_OPT_SET_PACK_MAX_OBJECT_SIZE were introduced in libgit2 1.9.5
        var (major, minor, rev) = GetRuntimeVersion();
        bool hasPackMaxObjectSize = major > 1 || (major == 1 && (minor > 9 || (minor == 9 && rev >= 5)));
        if (TestPlatform.IsAlpineTestEnvironment)
        {
            Assert.IsTrue(hasPackMaxObjectSize, $"Expected libgit2 >= 1.9.5 on Alpine, got {major}.{minor}.{rev}");
        }

        if (!hasPackMaxObjectSize)
        {
            return;
        }

        git_libgit2_opts(GIT_OPT_GET_PACK_MAX_OBJECT_SIZE, out nuint originalPackMaxObjSize).Check();
        const nuint customPackMaxObjSize = 64 * 1024 * 1024;
        try
        {
            git_libgit2_opts(GIT_OPT_SET_PACK_MAX_OBJECT_SIZE, customPackMaxObjSize).Check();
            git_libgit2_opts(GIT_OPT_GET_PACK_MAX_OBJECT_SIZE, out nuint updatedPackMaxObjSize).Check();
            Assert.AreEqual(customPackMaxObjSize, updatedPackMaxObjSize);
        }
        finally
        {
            git_libgit2_opts(GIT_OPT_SET_PACK_MAX_OBJECT_SIZE, originalPackMaxObjSize).Check();
        }
    }

    [TestMethod]
    public void GlobalOptionsRejectsMismatchedOverloadSignature()
    {
        // Ensure mismatched variadic signatures are rejected in managed code before crossing into native ABI
        Assert.Throws<ArgumentException>(() => git_libgit2_opts(GIT_OPT_GET_MWINDOW_SIZE, out int _));
        Assert.Throws<ArgumentException>(() => git_libgit2_opts(GIT_OPT_SET_MWINDOW_SIZE, 1024));
        Assert.Throws<ArgumentException>(() => git_libgit2_opts(GIT_OPT_GET_OWNER_VALIDATION, out nuint _));
        Assert.Throws<ArgumentException>(() => git_libgit2_opts(GIT_OPT_GET_MWINDOW_SIZE, out git_buf _));
        Assert.Throws<ArgumentException>(() => git_libgit2_opts(GIT_OPT_GET_USER_AGENT, "not-a-setter"));
    }

    [TestMethod]
    public unsafe void ErrorLastAndCheckExceptionMetadata()
    {
        // 1. Opening a nonexistent repository -> GIT_ENOTFOUND
        var missingPath = Path.Combine(CreateTempFolder("missing"), "does-not-exist-repo");
        var openResult = git_repository_open(out var missingRepo, missingPath);
        Assert.IsTrue(openResult.Failure);
        Assert.AreEqual(GIT_ENOTFOUND, openResult.ErrorCode);
        Assert.AreEqual(0, missingRepo.Handle);

        var lastErr = git_error_last();
        Assert.IsTrue(lastErr != null, "Expected git_error_last() to be non-null after failure");
        Assert.IsTrue(lastErr->message != null, "Expected non-null error message pointer");
        var lastErrText = lastErr->ToString();
        Assert.IsFalse(string.IsNullOrEmpty(lastErrText));
        Assert.AreNotEqual((int)GIT_ERROR_NONE, lastErr->klass);

        var exNotFound = Assert.Throws<LibGit2Exception>(() => openResult.Check());
        Assert.AreEqual(GIT_ENOTFOUND, exNotFound.ErrorCode);
        Assert.AreEqual(lastErr->klass, exNotFound.ErrorClass);
        Assert.AreEqual(lastErrText, exNotFound.Message);
        StringAssert.Contains(exNotFound.ToString(), nameof(GIT_ENOTFOUND));

        // 2. Unborn HEAD on an empty repository -> GIT_EUNBORNBRANCH & GIT_ERROR_REFERENCE
        var repoDir = CreateTempFolder("unborn");
        git_repository repo = default;
        try
        {
            git_repository_init(out repo, repoDir, 0).Check();
            var exUnborn = Assert.Throws<LibGit2Exception>(() => git_repository_head(out _, repo).Check());
            Assert.AreEqual(GIT_EUNBORNBRANCH, exUnborn.ErrorCode);
            Assert.AreEqual((int)GIT_ERROR_REFERENCE, exUnborn.ErrorClass);
            Assert.IsFalse(string.IsNullOrEmpty(exUnborn.Message));

            // 3. Invalid reference name -> GIT_EINVALIDSPEC & GIT_ERROR_REFERENCE
            git_oid dummyOid = default;
            var exInvalidSpec = Assert.Throws<LibGit2Exception>(() =>
                git_reference_create(out _, repo, "refs/heads/invalid..name", in dummyOid, 0, "bad ref").Check());
            Assert.AreEqual(GIT_EINVALIDSPEC, exInvalidSpec.ErrorCode);
            Assert.AreEqual((int)GIT_ERROR_REFERENCE, exInvalidSpec.ErrorClass);
        }
        finally
        {
            if (repo.Handle != 0) git_repository_free(repo);
        }
    }

    private static string GetGlobalSearchPath()
    {
        git_libgit2_opts(GIT_OPT_GET_SEARCH_PATH, GIT_CONFIG_LEVEL_GLOBAL, out git_buf buffer).Check();
        try
        {
            return buffer.AsString() ?? string.Empty;
        }
        finally
        {
            git_buf_dispose(ref buffer);
        }
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.musl;

[TestClass]
public class BasicTests
{
    [TestMethod]
    public void SmokeTestMkdirAndErrno()
    {
        TestPlatform.RequireMusl();

        var tempDir = TestPlatform.CreateTempDirectory("musl-smoke");
        try
        {
            var subDir = Path.Combine(tempDir, "nested");
            Assert.AreEqual(0, mkdir(subDir, S_IRWXU | S_IRWXG | S_IRWXO));

            // Creating the same directory again must fail with EEXIST.
            Assert.AreEqual(-1, mkdir(subDir, S_IRWXU));
            var err = errno;
            Assert.AreEqual(EEXIST, err);
            Assert.IsFalse(string.IsNullOrEmpty(strerror(err)));

            Assert.AreEqual(0, rmdir(subDir));
        }
        finally
        {
            TestPlatform.TryDeleteDirectory(tempDir);
        }
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.accesskit;

[TestClass]
public class NativeLibraryTests
{
    [TestMethod]
    public void TryLoad_FindsTheLibraryOfThisSystem() => Assert.IsTrue(TryLoad());

    [TestMethod]
    public void Files_HaveTheHashesOfTheList() => TestPlatform.CheckNativeFiles(9);

    [TestMethod]
    [Timeout(60_000)]
    public void Adapter_GivesTheTreeToTheSystem()
    {
        var startInfo = new ProcessStartInfo(Environment.ProcessPath is { } path && Path.GetFileNameWithoutExtension(path) == "dotnet" ? path : "dotnet")
        {
            ArgumentList = { Path.Combine(AppContext.BaseDirectory, "XenoAtom.Interop.accesskit.AdapterCheck.dll") },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(startInfo)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        Assert.AreEqual("ok", output.Trim(), error.Result);
        Assert.AreEqual(0, process.ExitCode);
    }
}

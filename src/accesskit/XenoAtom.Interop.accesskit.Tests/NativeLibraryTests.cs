// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;
using System.Security.Cryptography;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.accesskit;

[TestClass]
public class NativeLibraryTests
{
    [TestMethod]
    public void TryLoad_FindsTheLibraryOfThisSystem() => Assert.IsTrue(TryLoad());

    [TestMethod]
    public void Files_HaveTheHashesOfTheList()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "package");
        var entries = File.ReadAllText(Path.Combine(folder, "native-files.txt")).ReplaceLineEndings("\n").Split("\n\n").Skip(2).ToList();
        Assert.HasCount(9, entries);
        Assert.HasCount(9, Directory.GetFiles(Path.Combine(folder, "runtimes"), "*", SearchOption.AllDirectories));

        foreach (var entry in entries)
        {
            var lines = entry.Trim().Split('\n').Select(x => x.Trim()).ToArray();
            var package = GetValue(lines, "package ");
            var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, lines[0]))));
            Assert.AreEqual(package == "the same" ? GetValue(lines, "release ") : package.Split(',')[0], hash, lines[0]);
        }
    }

    private static string GetValue(string[] lines, string name) => lines.Single(x => x.StartsWith(name, StringComparison.Ordinal))[name.Length..];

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

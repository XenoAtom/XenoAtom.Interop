// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.accesskit;

[TestClass]
public class NativeLibraryTests
{
    /// <summary>
    /// The systems that the release has no file for.
    /// </summary>
    internal static bool IsSupported => !OperatingSystem.IsLinux() || (RuntimeInformation.ProcessArchitecture == Architecture.X64 && !TestPlatform.IsMuslLinux);

    internal static void RequireLibrary()
    {
        if (!IsSupported)
        {
            Assert.Inconclusive("AccessKit has no library for this system.");
        }
    }

    [TestMethod]
    public void TryLoad_FindsTheLibraryOfEachSupportedSystem() => Assert.AreEqual(IsSupported, TryLoad());

    [TestMethod]
    public void Files_HaveTheHashesOfTheList()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "package");
        var entries = File.ReadAllText(Path.Combine(folder, "native-files.txt")).ReplaceLineEndings("\n").Split("\n\n").Skip(2).ToList();
        Assert.HasCount(6, entries);
        Assert.HasCount(6, Directory.GetFiles(Path.Combine(folder, "runtimes"), "*", SearchOption.AllDirectories));

        foreach (var entry in entries)
        {
            var lines = entry.Trim().Split('\n').Select(x => x.Trim()).ToArray();
            var release = lines[2]["release ".Length..];
            var package = lines[3]["package ".Length..];
            var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, lines[0]))));
            Assert.AreEqual(package == "the same" ? release : package.Split(',')[0], hash, lines[0]);
        }
    }

    [TestMethod]
    [Timeout(60_000)]
    public void Adapter_GivesTheTreeToTheSystem()
    {
        RequireLibrary();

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

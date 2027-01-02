// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen;

/// <summary>
/// Runs Docker, to make the native binaries that a release doesn't have.
/// </summary>
internal static class Docker
{
    /// <summary>
    /// Runs a script in a new container. The files are its standard input and output: Docker doesn't see all folders of the computer.
    /// </summary>
    public static Task Run(string platform, string image, string script, string source, string destination)
        => RunWithFiles(new("docker", ["run", "--rm", "-i", "--platform", platform, image, "sh", "-c", script]), source, destination);

    /// <summary>
    /// Runs a program with a file as its standard input, and another one as its standard output.
    /// </summary>
    public static async Task RunWithFiles(ProcessStartInfo startInfo, string source, string destination)
    {
        startInfo.RedirectStandardInput = startInfo.RedirectStandardOutput = true;
        using var process = Process.Start(startInfo)!;
        await using (var output = File.Create(destination))
        {
            var copy = process.StandardOutput.BaseStream.CopyToAsync(output);
            await using (var input = File.OpenRead(source))
            {
                await input.CopyToAsync(process.StandardInput.BaseStream);
            }
            process.StandardInput.Close();
            await copy;
        }

        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            File.Delete(destination);
            throw new InvalidOperationException($"{startInfo.FileName} failed with the exit code {process.ExitCode}");
        }
    }
}

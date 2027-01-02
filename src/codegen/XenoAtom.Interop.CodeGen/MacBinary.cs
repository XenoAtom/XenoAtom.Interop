// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen;

/// <summary>
/// Reads the native binaries of a release for macOS, on any system, and builds the ones that a release doesn't have.
/// </summary>
internal static class MacBinary
{
    /// <summary>
    /// The environment variable with the Mac to build on when this is another system, as <c>user@host</c> for ssh.
    /// </summary>
    private const string HostVariable = "XENOATOM_INTEROP_MAC";

    /// <summary>
    /// Runs a script on macOS: here, or on the computer of <see cref="HostVariable"/>. The files are its standard input and output, as for <see cref="Docker.Run"/>.
    /// </summary>
    public static Task RunScript(string script, string source, string destination)
    {
        if (OperatingSystem.IsMacOS())
        {
            return Docker.RunWithFiles(new("sh", ["-c", script]), source, destination);
        }

        var host = Environment.GetEnvironmentVariable(HostVariable) ?? throw new InvalidOperationException($"The files for macOS are built on a Mac: run the generator there, or set {HostVariable} to user@host");
        // The shell of the user can be another one
        return Docker.RunWithFiles(new("ssh", [host, $"sh -c '{script.Replace("'", "'\\''")}'"]), source, destination);
    }

    /// <summary>
    /// Extracts one file of a disk image (.dmg). macOS can do it, and the other systems need 7-Zip.
    /// </summary>
    /// <param name="diskImage">The disk image.</param>
    /// <param name="volume">The name of the volume in the disk image.</param>
    /// <param name="path">The path of the file in the volume.</param>
    /// <param name="folder">The folder that receives the file.</param>
    /// <returns>The path of the extracted file.</returns>
    public static async Task<string> ExtractFromDiskImage(string diskImage, string volume, string path, string folder)
    {
        var destination = Path.Combine(folder, Path.GetFileName(path));
        File.Delete(destination);

        if (OperatingSystem.IsMacOS())
        {
            var mountPoint = Directory.CreateTempSubdirectory("xenoatom-interop-").FullName;
            await Run(["hdiutil"], "attach", "-readonly", "-nobrowse", "-mountpoint", mountPoint, diskImage);
            try
            {
                File.Copy(Path.Combine(mountPoint, path), destination);
            }
            finally
            {
                await Run(["hdiutil"], "detach", mountPoint);
                Directory.Delete(mountPoint);
            }
        }
        else
        {
            await Run(["7z", "7zz", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7z.exe")], "e", "-y", $"-o{folder}", diskImage, $"{volume}/{path}");
        }

        return File.Exists(destination) ? destination : throw new FileNotFoundException($"{diskImage} doesn't have the file {path}");
    }

    /// <summary>
    /// Copies the part of a universal file for one architecture, as <c>lipo -thin</c> does. It is a complete file, with its own signature.
    /// </summary>
    public static void ExtractArchitecture(string universalFile, string architecture, string destination)
    {
        const uint universalMagic = 0xCAFEBABE;
        const int headerSize = 8;
        const int partSize = 20;

        var cpuType = architecture switch
        {
            "x86_64" => 0x01000007u,
            "arm64" => 0x0100000Cu,
            _ => throw new ArgumentOutOfRangeException(nameof(architecture), architecture, null)
        };

        ReadOnlySpan<byte> bytes = File.ReadAllBytes(universalFile);
        if (BinaryPrimitives.ReadUInt32BigEndian(bytes) != universalMagic)
        {
            throw new InvalidDataException($"{universalFile} is not a universal file");
        }

        // The header is a number of parts. Each part has a type, a subtype, an offset, a size and an alignment.
        var count = BinaryPrimitives.ReadInt32BigEndian(bytes[4..]);
        for (var i = 0; i < count; i++)
        {
            var part = bytes.Slice(headerSize + i * partSize, partSize);
            if (BinaryPrimitives.ReadUInt32BigEndian(part) == cpuType)
            {
                var offset = BinaryPrimitives.ReadInt32BigEndian(part[8..]);
                var size = BinaryPrimitives.ReadInt32BigEndian(part[12..]);
                File.WriteAllBytes(destination, bytes.Slice(offset, size));
                return;
            }
        }

        throw new InvalidDataException($"{universalFile} has no part for {architecture}");
    }

    /// <summary>
    /// Splits a signed universal library and checks the signature when the Apple tools are available.
    /// </summary>
    public static async Task ExtractSignedArchitecture(string universalFile, string architecture, string destination)
    {
        if (OperatingSystem.IsMacOS())
        {
            await Run(["lipo"], universalFile, "-thin", architecture, "-output", destination);
            await Run(["codesign"], "-v", destination);
        }
        else
        {
            ExtractArchitecture(universalFile, architecture, destination);
        }
    }

    /// <summary>
    /// Runs the first of these programs that exists.
    /// </summary>
    private static async Task Run(string[] fileNames, params IEnumerable<string> arguments)
    {
        foreach (var fileName in fileNames)
        {
            Process process;
            try
            {
                process = Process.Start(new ProcessStartInfo(fileName, arguments) { RedirectStandardOutput = true })!;
            }
            catch (Win32Exception)
            {
                continue;
            }

            using (process)
            {
                var output = await process.StandardOutput.ReadToEndAsync();
                await process.WaitForExitAsync();
                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException($"{fileName} failed with the exit code {process.ExitCode}: {output}");
                }
                return;
            }
        }

        throw new InvalidOperationException($"This needs one of these programs: {string.Join(", ", fileNames)}");
    }
}

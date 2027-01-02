// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;

namespace XenoAtom.Interop.Tests;

/// <summary>
/// Reads the public symbols of a native file of any system. All of them are little endian, but for the index of some static libraries.
/// </summary>
internal static class NativeFileReader
{
    public static HashSet<string> GetPublicSymbols(byte[] data) => (data[0], data[1]) switch
    {
        ((byte)'!', (byte)'<') => ReadArchive(data),
        ((byte)'M', (byte)'Z') => ReadPortableExecutable(data),
        (0x7F, (byte)'E') => ReadElf(data),
        (0xCF, 0xFA) => ReadMachO(data),
        _ => throw new InvalidDataException("Unknown format")
    };

    /// <summary>
    /// A static library starts with an index of its symbols.
    /// </summary>
    private static HashSet<string> ReadArchive(byte[] data)
    {
        const int start = 8, headerSize = 60;
        var name = Encoding.ASCII.GetString(data, start, 16).TrimEnd();
        var content = start + headerSize;
        var symbols = new HashSet<string>();
        if (name == "/")
        {
            // Windows and Linux: the number of symbols, a position for each one, and the names
            var count = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(content));
            var position = content + 4 + 4 * count;
            for (var i = 0; i < count; i++)
            {
                var symbol = ReadString(data, position);
                symbols.Add(symbol);
                position += symbol.Length + 1;
            }
        }
        else
        {
            // macOS: the name of the index follows the header. Then the size of the entries, the entries, the size of the names, and the names.
            Assert.StartsWith("#1/", name);
            var entries = content + int.Parse(name.AsSpan(3)) + 4;
            var size = ReadInt32(data, entries - 4);
            for (var i = 0; i < size; i += 8)
            {
                symbols.Add(ReadString(data, entries + size + 4 + ReadInt32(data, entries + i)));
            }
        }
        return symbols;
    }

    private static HashSet<string> ReadPortableExecutable(byte[] data)
    {
        var header = ReadInt32(data, 0x3C);
        var optionalHeader = header + 24;
        var sections = optionalHeader + BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(header + 20));
        var is64Bit = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(optionalHeader)) == 0x20B;
        var exports = ToPosition(ReadInt32(data, optionalHeader + (is64Bit ? 112 : 96)));
        var names = ToPosition(ReadInt32(data, exports + 32));
        return Enumerable.Range(0, ReadInt32(data, exports + 24)).Select(i => ReadString(data, ToPosition(ReadInt32(data, names + 4 * i)))).ToHashSet();

        int ToPosition(int address)
        {
            for (var section = sections;; section += 40)
            {
                var offset = address - ReadInt32(data, section + 12);
                if (offset >= 0 && offset < ReadInt32(data, section + 8))
                {
                    return offset + ReadInt32(data, section + 20);
                }
            }
        }
    }

    private static HashSet<string> ReadElf(byte[] data)
    {
        const int dynamicSymbols = 11, sectionSize = 64, symbolSize = 24;
        var sections = ReadInt32(data, 0x28);
        var table = sections;
        while (ReadInt32(data, table + 4) != dynamicSymbols)
        {
            table += sectionSize;
        }
        var names = ReadInt32(data, sections + sectionSize * ReadInt32(data, table + 40) + 24);

        var symbols = new HashSet<string>();
        for (var i = 0; i < ReadInt32(data, table + 32); i += symbolSize)
        {
            var symbol = ReadInt32(data, table + 24) + i;
            // The ones without a section are in another library
            if (BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(symbol + 6)) != 0)
            {
                symbols.Add(ReadString(data, names + ReadInt32(data, symbol)));
            }
        }
        return symbols;
    }

    private static HashSet<string> ReadMachO(byte[] data)
    {
        const int symbolTable = 2, headerSize = 32, symbolSize = 16;
        var command = headerSize;
        while (ReadInt32(data, command) != symbolTable)
        {
            command += ReadInt32(data, command + 4);
        }

        var symbols = new HashSet<string>();
        for (var i = 0; i < ReadInt32(data, command + 12); i++)
        {
            var symbol = ReadInt32(data, command + 8) + symbolSize * i;
            // External and in a section, but not private to the library
            if ((data[symbol + 4] & 0x1F) == 0x0F)
            {
                symbols.Add(ReadString(data, ReadInt32(data, command + 16) + ReadInt32(data, symbol)));
            }
        }
        return symbols;
    }

    private static int ReadInt32(byte[] data, int position) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(position));

    private static string ReadString(byte[] data, int position)
    {
        var text = data.AsSpan(position);
        return Encoding.ASCII.GetString(text[..text.IndexOf((byte)0)]);
    }
}

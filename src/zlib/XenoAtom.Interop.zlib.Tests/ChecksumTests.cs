// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.zlib;

[TestClass]
public class ChecksumTests
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong MakeDirty64(uint low) => 0xDEAD_BEEF_0000_0000UL | low;

    private static byte[] CreateDeterministicBytes(int length, int seed = 1337)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    [TestMethod]
    public unsafe void TestCrc32StandardVectors()
    {
        // Initial CRC value for null buffer is 0.
        Assert.AreEqual(0u, crc32(0, null, 0));
        Assert.AreEqual(0u, crc32_z(0, null, 0));
        Assert.AreEqual((nuint)0, crc32(new CULong(0u), null, 0).Value);
        Assert.AreEqual((nuint)0, crc32_z(new CULong(0u), null, 0).Value);

        // Standard IEEE 802.3 CRC-32 check value: CRC32("123456789") == 0xCBF43926.
        var vec = Encoding.ASCII.GetBytes("123456789");
        fixed (byte* ptr = vec)
        {
            uint c1 = crc32(0, ptr, (uint)vec.Length);
            uint c2 = crc32_z(0, ptr, (nuint)vec.Length);
            uint c2Compat = crc32_z(0, ptr, new CULong((uint)vec.Length));
            var c3 = crc32(new CULong(0u), ptr, (uint)vec.Length);
            var c4 = crc32_z(new CULong(0u), ptr, (nuint)vec.Length);

            Assert.AreEqual(0xCBF43926u, c1);
            Assert.AreEqual(0xCBF43926u, c2);
            Assert.AreEqual(0xCBF43926u, c2Compat);
            Assert.AreEqual((nuint)0xCBF43926u, c3.Value);
            Assert.AreEqual((nuint)0xCBF43926u, c4.Value);

            // Passing zero length preserves the running CRC.
            Assert.AreEqual(0xCBF43926u, crc32(c1, ptr, 0));
            Assert.AreEqual(0xCBF43926u, crc32_z(c1, ptr, 0));
        }
    }

    [TestMethod]
    public unsafe void TestAdler32StandardVectors()
    {
        // Initial Adler-32 value for null buffer is 1.
        Assert.AreEqual(1u, adler32(0, null, 0));
        Assert.AreEqual(1u, adler32_z(0, null, 0));
        Assert.AreEqual((nuint)1, adler32(new CULong(0u), null, 0).Value);
        Assert.AreEqual((nuint)1, adler32_z(new CULong(0u), null, 0).Value);

        // Standard Adler-32 test vectors:
        // Adler32("Wikipedia") == 0x11E60398
        // Adler32("123456789") == 0x091E01DE
        var wiki = Encoding.ASCII.GetBytes("Wikipedia");
        fixed (byte* ptr = wiki)
        {
            uint a1 = adler32(1, ptr, (uint)wiki.Length);
            uint a2 = adler32_z(1, ptr, (nuint)wiki.Length);
            uint a2Compat = adler32_z(1, ptr, new CULong((uint)wiki.Length));
            var a3 = adler32(new CULong(1u), ptr, (uint)wiki.Length);
            var a4 = adler32_z(new CULong(1u), ptr, (nuint)wiki.Length);

            Assert.AreEqual(0x11E60398u, a1);
            Assert.AreEqual(0x11E60398u, a2);
            Assert.AreEqual(0x11E60398u, a2Compat);
            Assert.AreEqual((nuint)0x11E60398u, a3.Value);
            Assert.AreEqual((nuint)0x11E60398u, a4.Value);

            // Passing zero length preserves the running Adler-32.
            Assert.AreEqual(0x11E60398u, adler32(a1, ptr, 0));
            Assert.AreEqual(0x11E60398u, adler32_z(a1, ptr, 0));
        }

        var digits = Encoding.ASCII.GetBytes("123456789");
        fixed (byte* ptr = digits)
        {
            Assert.AreEqual(0x091E01DEu, adler32(1, ptr, (uint)digits.Length));
            Assert.AreEqual(0x091E01DEu, adler32_z(1, ptr, (nuint)digits.Length));
        }
    }

    [TestMethod]
    public unsafe void TestIncrementalChunkingMatchesSinglePass()
    {
        var data = CreateDeterministicBytes(1_100_000, seed: 777);

        uint singleCrc;
        uint singleCrcZ;
        uint singleAdler;
        uint singleAdlerZ;

        fixed (byte* ptr = data)
        {
            singleCrc = crc32(0, ptr, (uint)data.Length);
            singleCrcZ = crc32_z(0, ptr, (nuint)data.Length);
            singleAdler = adler32(1, ptr, (uint)data.Length);
            singleAdlerZ = adler32_z(1, ptr, (nuint)data.Length);
        }

        Assert.AreEqual(singleCrc, singleCrcZ);
        Assert.AreEqual(singleAdler, singleAdlerZ);

        // Chunk with irregular prime sizes (1, 17, 251, 4093, 65521)
        int[] chunkSizes = [1, 17, 251, 4093, 65521];
        uint runningCrc = crc32(0, null, 0);
        uint runningCrcZ = crc32_z(0, null, 0);
        uint runningAdler = adler32(0, null, 0);
        uint runningAdlerZ = adler32_z(0, null, 0);

        fixed (byte* ptr = data)
        {
            int offset = 0;
            int step = 0;
            while (offset < data.Length)
            {
                int chunk = Math.Min(chunkSizes[step % chunkSizes.Length], data.Length - offset);
                runningCrc = crc32(runningCrc, ptr + offset, (uint)chunk);
                runningCrcZ = crc32_z(runningCrcZ, ptr + offset, (nuint)chunk);
                runningAdler = adler32(runningAdler, ptr + offset, (uint)chunk);
                runningAdlerZ = adler32_z(runningAdlerZ, ptr + offset, (nuint)chunk);
                offset += chunk;
                step++;
            }
        }

        Assert.AreEqual(singleCrc, runningCrc);
        Assert.AreEqual(singleCrc, runningCrcZ);
        Assert.AreEqual(singleAdler, runningAdler);
        Assert.AreEqual(singleAdler, runningAdlerZ);
    }

    [TestMethod]
    public unsafe void TestCrc32CombineAndGenOp()
    {
        var data = CreateDeterministicBytes(1_200_000, seed: 2025);
        int[] splits = [0, 1, 17, 1024, data.Length / 2, data.Length - 1, data.Length];

        fixed (byte* ptr = data)
        {
            uint fullCrc = crc32(0, ptr, (uint)data.Length);

            foreach (var split in splits)
            {
                int len1 = split;
                int len2 = data.Length - split;
                uint crc1 = len1 == 0 ? 0u : crc32(0, ptr, (uint)len1);
                uint crc2 = len2 == 0 ? 0u : crc32(0, ptr + len1, (uint)len2);

                uint combined = crc32_combine(crc1, crc2, len2);
                Assert.AreEqual(fullCrc, combined, $"crc32_combine failed at split {split}");

                var combinedRaw = crc32_combine(new CULong(crc1), new CULong(crc2), new CLong(len2));
                Assert.AreEqual((nuint)fullCrc, combinedRaw.Value, $"raw crc32_combine failed at split {split}");

                uint op = crc32_combine_gen(len2);
                uint combinedOp = crc32_combine_op(crc1, crc2, op);
                Assert.AreEqual(fullCrc, combinedOp, $"crc32_combine_op failed at split {split}");

                var opRaw = crc32_combine_gen(new CLong(len2));
                var combinedOpRaw = crc32_combine_op(new CULong(crc1), new CULong(crc2), opRaw);
                Assert.AreEqual((nuint)fullCrc, combinedOpRaw.Value);
            }

            // 3-way split combine
            int s1 = 123_456;
            int s2 = 543_210;
            int lenA = s1;
            int lenB = s2 - s1;
            int lenC = data.Length - s2;
            uint cA = crc32(0, ptr, (uint)lenA);
            uint cB = crc32(0, ptr + s1, (uint)lenB);
            uint cC = crc32(0, ptr + s2, (uint)lenC);
            Assert.AreEqual(fullCrc, crc32_combine(crc32_combine(cA, cB, lenB), cC, lenC));
        }
    }

    [TestMethod]
    public unsafe void TestAdler32Combine()
    {
        var data = CreateDeterministicBytes(1_200_000, seed: 3030);
        int[] splits = [0, 1, 17, 1024, data.Length / 2, data.Length - 1, data.Length];

        fixed (byte* ptr = data)
        {
            uint fullAdler = adler32(1, ptr, (uint)data.Length);

            foreach (var split in splits)
            {
                int len1 = split;
                int len2 = data.Length - split;
                uint a1 = len1 == 0 ? 1u : adler32(1, ptr, (uint)len1);
                uint a2 = len2 == 0 ? 1u : adler32(1, ptr + len1, (uint)len2);

                uint combined = adler32_combine(a1, a2, len2);
                Assert.AreEqual(fullAdler, combined, $"adler32_combine failed at split {split}");

                var combinedRaw = adler32_combine(new CULong(a1), new CULong(a2), new CLong(len2));
                Assert.AreEqual((nuint)fullAdler, combinedRaw.Value, $"raw adler32_combine failed at split {split}");
            }

            // 3-way split combine
            int s1 = 234_567;
            int s2 = 765_432;
            int lenA = s1;
            int lenB = s2 - s1;
            int lenC = data.Length - s2;
            uint aA = adler32(1, ptr, (uint)lenA);
            uint aB = adler32(1, ptr + s1, (uint)lenB);
            uint aC = adler32(1, ptr + s2, (uint)lenC);
            Assert.AreEqual(fullAdler, adler32_combine(adler32_combine(aA, aB, lenB), aC, lenC));
        }
    }

    [TestMethod]
    public void TestCombineNegativeLengthAbiRegression()
    {
        // On LP64 Linux (x64/arm64), z_off_t is 64-bit signed long (CLong).
        // Passing negative len2 must sign-extend to 64-bit negative (not zero-extend to 0xFFFFFFFF).
        uint crcA = 0x12345678u;
        uint crcB = 0x9ABCDEF0u;
        uint adlerA = 0x11E60398u;
        uint adlerB = 0x091E01DEu;

        // zlib implementation returns 0xffffffff for negative len2 in adler32_combine (both 1.2.13 and 1.4).
        Assert.AreEqual(0xFFFFFFFFu, adler32_combine(adlerA, adlerB, -1));
        Assert.AreEqual((nuint)0xFFFFFFFFu, adler32_combine(new CULong(adlerA), new CULong(adlerB), new CLong(-1)).Value);

        // Upstream zlib < 1.3.2's x2nmodp() loops forever on negative len2; fixed in zlib >= 1.3.2 (including Alpine 1.4).
        bool supportsNegativeCrcCombine = VersionAndFlagsTests.IsZlibVersionAtLeast(1, 3, 2);
        if (TestPlatform.IsAlpineTestEnvironment)
        {
            Assert.IsTrue(supportsNegativeCrcCombine);
        }

        if (supportsNegativeCrcCombine)
        {
            Assert.AreEqual(0u, crc32_combine(crcA, crcB, -1));
            Assert.AreEqual((nuint)0u, crc32_combine(new CULong(crcA), new CULong(crcB), new CLong(-1)).Value);
            Assert.AreEqual(0u, crc32_combine_gen(-1));
            Assert.AreEqual((nuint)0u, crc32_combine_gen(new CLong(-1)).Value);
        }

        // Zero-length operator for crc32_combine_gen is identity (0x80000000).
        uint zeroOp = crc32_combine_gen(0);
        Assert.AreEqual(0x80000000u, zeroOp);
        Assert.AreEqual(crcA, crc32_combine_op(crcA, 0u, zeroOp));

        // On LP64 platforms where sizeof(CLong) == 8, verify allocation-free 64-bit z_off_t > 4 GiB math!
        if (Unsafe.SizeOf<CLong>() == 8)
        {
            long halfLenVal = 2_500_000_000L;
            long fullLenVal = 5_000_000_000L;
            nint halfLen = checked((nint)halfLenVal);
            nint fullLen = checked((nint)fullLenVal);
            var crcHalf = crc32_combine(new CULong(crcA), new CULong(0u), new CLong(halfLen));
            var crcTwoHalves = crc32_combine(crcHalf, new CULong(0u), new CLong(halfLen));
            var crcDirect = crc32_combine(new CULong(crcA), new CULong(0u), new CLong(fullLen));
            Assert.AreEqual(crcDirect.Value, crcTwoHalves.Value);

            var opFull = crc32_combine_gen(new CLong(fullLen));
            Assert.AreEqual(crcDirect.Value, crc32_combine_op(new CULong(crcA), new CULong(0u), opFull).Value);

            var adlerHalf = adler32_combine(new CULong(adlerA), new CULong(1u), new CLong(halfLen));
            var adlerTwoHalves = adler32_combine(adlerHalf, new CULong(1u), new CLong(halfLen));
            var adlerDirect = adler32_combine(new CULong(adlerA), new CULong(1u), new CLong(fullLen));
            Assert.AreEqual(adlerDirect.Value, adlerTwoHalves.Value);
        }
    }

    [TestMethod]
    public unsafe void TestDirtyUpperBitsAbiRegression()
    {
        var part1 = Encoding.ASCII.GetBytes("12345");
        var part2 = Encoding.ASCII.GetBytes("6789");

        fixed (byte* p1 = part1)
        fixed (byte* p2 = part2)
        {
            uint dirtyZero = (uint)MakeDirty64(0u);
            uint dirtyOne = (uint)MakeDirty64(1u);

            uint c1 = crc32(dirtyZero, p1, (uint)part1.Length);
            uint c2 = crc32(dirtyZero, p2, (uint)part2.Length);
            uint op = crc32_combine_gen(part2.Length);

            uint combinedViaOp = crc32_combine_op((uint)MakeDirty64(c1), (uint)MakeDirty64(c2), (uint)MakeDirty64(op));
            Assert.AreEqual(0xCBF43926u, combinedViaOp);

            uint combined = crc32_combine((uint)MakeDirty64(c1), (uint)MakeDirty64(c2), part2.Length);
            Assert.AreEqual(0xCBF43926u, combined);

            uint a1 = adler32(dirtyOne, p1, (uint)part1.Length);
            uint a2 = adler32(dirtyOne, p2, (uint)part2.Length);
            uint aCombined = adler32_combine((uint)MakeDirty64(a1), (uint)MakeDirty64(a2), part2.Length);
            Assert.AreEqual(0x091E01DEu, aCombined);
        }
    }
}

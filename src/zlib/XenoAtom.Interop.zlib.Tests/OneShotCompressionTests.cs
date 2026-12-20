// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.zlib;

[TestClass]
public class OneShotCompressionTests
{
    private static byte[] CreateCompressibleData(int length)
    {
        var pattern = Encoding.UTF8.GetBytes("{\"library\":\"XenoAtom.Interop.zlib\",\"platform\":\"cross-platform\",\"counter\":1234567890}\n");
        var data = new byte[length];
        int offset = 0;
        while (offset < length)
        {
            int copy = Math.Min(pattern.Length, length - offset);
            Buffer.BlockCopy(pattern, 0, data, offset, copy);
            offset += copy;
        }
        return data;
    }

    private static byte[] CreateIncompressibleData(int length, int seed = 42)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong MakeDirty64(uint low) => 0xDEAD_BEEF_0000_0000UL | low;

    [TestMethod]
    public void TestCompressBound()
    {
        uint[] lengths = [0u, 1u, 16u, 1024u, 65536u, 1_048_576u, 16_777_216u];
        uint prev = 0;

        foreach (var len in lengths)
        {
            uint bound = compressBound(len);
            var boundCLong = compressBound(new CULong(len));

            Assert.AreEqual((nuint)bound, boundCLong.Value);
            Assert.IsGreaterThan(len, bound, $"compressBound({len}) must exceed input length.");
            if (len > 0)
            {
                Assert.IsGreaterThan(prev, bound, "compressBound must be strictly monotonic.");
            }

            // Verify LP64 ABI safety when upper 32 bits of register were dirty prior to uint truncation.
            uint fromDirty = compressBound((uint)MakeDirty64(len));
            Assert.AreEqual(bound, fromDirty);

            prev = bound;
        }

        // On LP64 platforms where sizeof(CULong) == 8, verify bounds > 4 GiB without allocation
        // and verify compressBound(uint) throws OverflowException rather than silently truncating!
        if (Unsafe.SizeOf<CULong>() == 8)
        {
            var maxUintBound = compressBound(new CULong(uint.MaxValue)).Value;
            Assert.IsGreaterThan((nuint)uint.MaxValue, maxUintBound);
            Assert.ThrowsExactly<OverflowException>(() => compressBound(uint.MaxValue));

            ulong fiveGiBVal = 5_000_000_000UL;
            nuint fiveGiB = checked((nuint)fiveGiBVal);
            var largeBound = compressBound(new CULong(fiveGiB)).Value;
            Assert.IsGreaterThan(fiveGiB, largeBound);
        }
    }

    [TestMethod]
    public void TestCompressUncompressEmptyInput()
    {
        var dest = new byte[compressBound(0u)];
        var ret = compress(dest, out var compressedLen, ReadOnlySpan<byte>.Empty);
        Assert.AreEqual(Z_OK, ret);
        Assert.IsGreaterThan(0u, compressedLen);
        Assert.IsLessThanOrEqualTo((uint)dest.Length, compressedLen);

        var outBuf = new byte[16];
        ret = uncompress(outBuf, out var decompressedLen, dest.AsSpan(0, (int)compressedLen));
        Assert.AreEqual(Z_OK, ret);
        Assert.AreEqual(0u, decompressedLen);

        // Also test uncompress into an empty destination span.
        ret = uncompress2(Span<byte>.Empty, out decompressedLen, dest.AsSpan(0, (int)compressedLen), out var consumed);
        Assert.AreEqual(Z_OK, ret);
        Assert.AreEqual(0u, decompressedLen);
        Assert.AreEqual(compressedLen, consumed);
    }

    [TestMethod]
    public void TestCompressUncompressSmallAndLargePayloads()
    {
        byte[][] payloads =
        [
            [0x42],
            Encoding.UTF8.GetBytes("The quick brown fox jumps over the lazy dog. 0123456789!"),
            CreateCompressibleData(1_500_000),
            CreateIncompressibleData(1_200_000, seed: 2026),
        ];

        for (int i = 0; i < payloads.Length; i++)
        {
            var payload = payloads[i];
            uint bound = compressBound((uint)payload.Length);
            var compressed = new byte[bound];

            var ret = compress(compressed, out var compressedLen, payload);
            Assert.AreEqual(Z_OK, ret, $"compress failed for payload #{i}");
            Assert.IsGreaterThan(0u, compressedLen);
            Assert.IsLessThanOrEqualTo(bound, compressedLen);

            if (i == 2)
            {
                // 1.5 MB highly repetitive JSON should achieve > 95% compression.
                Assert.IsLessThan((uint)(payload.Length / 20), compressedLen);
            }

            var decompressed = new byte[payload.Length];
            ret = uncompress(decompressed, out var decompressedLen, compressed.AsSpan(0, (int)compressedLen));
            Assert.AreEqual(Z_OK, ret, $"uncompress failed for payload #{i}");
            Assert.AreEqual((uint)payload.Length, decompressedLen);
            CollectionAssert.AreEqual(payload, decompressed);
        }
    }

    [TestMethod]
    public void TestCompress2AllLevels()
    {
        var payload = CreateCompressibleData(128 * 1024);
        int[] levels =
        [
            Z_NO_COMPRESSION,
            Z_BEST_SPEED,
            2, 3, 4, 5, 6, 7, 8,
            Z_BEST_COMPRESSION,
            Z_DEFAULT_COMPRESSION,
        ];

        uint bound = compressBound((uint)payload.Length);
        var compressed = new byte[bound];
        var decompressed = new byte[payload.Length];
        uint noCompressionLen = 0;
        uint bestSpeedLen = 0;
        uint bestCompressionLen = 0;

        foreach (var level in levels)
        {
            var ret = compress2(compressed, out var compressedLen, payload, level);
            Assert.AreEqual(Z_OK, ret, $"compress2 failed for level {level}");
            Assert.IsLessThanOrEqualTo(bound, compressedLen);

            ret = uncompress2(decompressed, out var decompressedLen, compressed.AsSpan(0, (int)compressedLen), out var consumed);
            Assert.AreEqual(Z_OK, ret, $"uncompress2 failed for level {level}");
            Assert.AreEqual((uint)payload.Length, decompressedLen);
            Assert.AreEqual(compressedLen, consumed);
            CollectionAssert.AreEqual(payload, decompressed);

            if (level == Z_NO_COMPRESSION) noCompressionLen = compressedLen;
            else if (level == Z_BEST_SPEED) bestSpeedLen = compressedLen;
            else if (level == Z_BEST_COMPRESSION) bestCompressionLen = compressedLen;
        }

        Assert.IsGreaterThan((uint)payload.Length, noCompressionLen);
        Assert.IsLessThan(noCompressionLen, bestSpeedLen);
        Assert.IsLessThanOrEqualTo(bestSpeedLen, bestCompressionLen);

        // Invalid compression levels should return Z_STREAM_ERROR.
        Assert.AreEqual(Z_STREAM_ERROR, compress2(compressed, out _, payload, -2));
        Assert.AreEqual(Z_STREAM_ERROR, compress2(compressed, out _, payload, 10));
    }

    [TestMethod]
    public void TestUncompress2ReportsExactSourceBytesConsumedWithTrailingData()
    {
        var payload = Encoding.UTF8.GetBytes("Payload followed by trailing non-zlib metadata bytes.");
        var compressed = new byte[compressBound((uint)payload.Length)];
        Assert.AreEqual(Z_OK, compress(compressed, out var compressedLen, payload));

        var withTrailing = new byte[compressedLen + 64];
        Buffer.BlockCopy(compressed, 0, withTrailing, 0, (int)compressedLen);
        for (int i = 0; i < 64; i++)
        {
            withTrailing[compressedLen + i] = (byte)(0xA0 + (i & 0x0F));
        }

        var decompressed = new byte[payload.Length];
        var ret = uncompress2(decompressed, out var decompressedLen, withTrailing, out var consumed);
        Assert.AreEqual(Z_OK, ret);
        Assert.AreEqual((uint)payload.Length, decompressedLen);
        Assert.AreEqual(compressedLen, consumed);
        CollectionAssert.AreEqual(payload, decompressed);
    }

    [TestMethod]
    public void TestOneShotBufferTooSmallAndCorruptedData()
    {
        var payload = CreateIncompressibleData(4096, seed: 99);
        var compressed = new byte[compressBound((uint)payload.Length)];
        Assert.AreEqual(Z_OK, compress(compressed, out var compressedLen, payload));

        // Destination too small for compress / compress2 -> Z_BUF_ERROR.
        var tiny = new byte[16];
        Assert.AreEqual(Z_BUF_ERROR, compress(tiny, out _, payload));
        Assert.AreEqual(Z_BUF_ERROR, compress2(tiny, out _, payload, Z_BEST_COMPRESSION));

        // Destination too small for uncompress / uncompress2 -> Z_BUF_ERROR.
        var tooSmallOut = new byte[payload.Length - 1];
        Assert.AreEqual(Z_BUF_ERROR, uncompress(tooSmallOut, out _, compressed.AsSpan(0, (int)compressedLen)));
        Assert.AreEqual(Z_BUF_ERROR, uncompress2(tooSmallOut, out _, compressed.AsSpan(0, (int)compressedLen), out _));

        // Corrupted header -> Z_DATA_ERROR.
        var outBuf = new byte[payload.Length];
        var badHeader = compressed.AsSpan(0, (int)compressedLen).ToArray();
        badHeader[0] ^= 0xFF;
        Assert.AreEqual(Z_DATA_ERROR, uncompress(outBuf, out _, badHeader));

        // Corrupted compressed body -> Z_DATA_ERROR.
        var badBody = compressed.AsSpan(0, (int)compressedLen).ToArray();
        badBody[badBody.Length / 2] ^= 0x5A;
        Assert.AreEqual(Z_DATA_ERROR, uncompress(outBuf, out _, badBody));

        // Corrupted trailing Adler-32 checksum -> Z_DATA_ERROR.
        var badChecksum = compressed.AsSpan(0, (int)compressedLen).ToArray();
        badChecksum[^1] ^= 0x01;
        Assert.AreEqual(Z_DATA_ERROR, uncompress(outBuf, out _, badChecksum));

        // Truncated stream -> Z_DATA_ERROR (uncompress converts incomplete input to Z_DATA_ERROR).
        Assert.AreEqual(Z_DATA_ERROR, uncompress(outBuf, out _, compressed.AsSpan(0, (int)compressedLen / 2)));
    }

    [TestMethod]
    public unsafe void TestRawPointerOneShotOverloads()
    {
        var payload = CreateCompressibleData(32 * 1024);
        var bound = compressBound(new CULong((uint)payload.Length));
        var compressed = new byte[(int)bound.Value];
        var decompressed = new byte[payload.Length];

        fixed (byte* srcPtr = payload)
        fixed (byte* cmpPtr = compressed)
        fixed (byte* dstPtr = decompressed)
        {
            var cmpLen = bound;
            Assert.AreEqual(Z_OK, compress(cmpPtr, &cmpLen, srcPtr, new CULong((uint)payload.Length)));
            Assert.IsGreaterThan((nuint)0, cmpLen.Value);

            var dstLen = new CULong((uint)decompressed.Length);
            Assert.AreEqual(Z_OK, uncompress(dstPtr, &dstLen, cmpPtr, cmpLen));
            Assert.AreEqual((nuint)payload.Length, dstLen.Value);
        }

        CollectionAssert.AreEqual(payload, decompressed);
    }

    [TestMethod]
    public unsafe void TestZlib14SizeTOneShotApis()
    {
        bool supportsSizeTOneShot = VersionAndFlagsTests.IsZlibVersionAtLeast(1, 3, 2);
        if (TestPlatform.IsAlpineTestEnvironment)
        {
            Assert.IsTrue(supportsSizeTOneShot, "Alpine 3.25 ships zlib 1.4 which must support *_z one-shot APIs.");
        }

        if (!supportsSizeTOneShot)
        {
            return;
        }

        var payload = CreateCompressibleData(1_100_000);
        nuint bound = compressBound_z((nuint)payload.Length);
        Assert.AreEqual(compressBound(new CULong((uint)payload.Length)).Value, bound);

        // Allocation-free 64-bit length (> 4 GiB) test on 64-bit platforms.
        if (Environment.Is64BitProcess)
        {
            ulong fiveGiBVal = 5_000_000_000UL;
            nuint fiveGiB = checked((nuint)fiveGiBVal);
            nuint largeBound = compressBound_z(fiveGiB);
            Assert.IsGreaterThan(fiveGiB, largeBound);
        }

        var compressed = new byte[(int)bound];
        var decompressed = new byte[payload.Length];

        fixed (byte* srcPtr = payload)
        fixed (byte* cmpPtr = compressed)
        fixed (byte* dstPtr = decompressed)
        {
            nuint cmpLen = bound;
            Assert.AreEqual(Z_OK, compress_z(cmpPtr, ref cmpLen, srcPtr, (nuint)payload.Length));
            Assert.IsGreaterThan((nuint)0, cmpLen);

            nuint dstLen = (nuint)decompressed.Length;
            Assert.AreEqual(Z_OK, uncompress_z(dstPtr, ref dstLen, cmpPtr, cmpLen));
            Assert.AreEqual((nuint)payload.Length, dstLen);
            CollectionAssert.AreEqual(payload, decompressed);

            // compress2_z + uncompress2_z
            nuint cmp2Len = bound;
            Assert.AreEqual(Z_OK, compress2_z(cmpPtr, ref cmp2Len, srcPtr, (nuint)payload.Length, Z_BEST_COMPRESSION));

            Array.Clear(decompressed);
            nuint dst2Len = (nuint)decompressed.Length;
            nuint consumed = cmp2Len;
            Assert.AreEqual(Z_OK, uncompress2_z(dstPtr, ref dst2Len, cmpPtr, ref consumed));
            Assert.AreEqual((nuint)payload.Length, dst2Len);
            Assert.AreEqual(cmp2Len, consumed);
            CollectionAssert.AreEqual(payload, decompressed);

            // Error case: buffer too small -> Z_BUF_ERROR
            nuint tinyLen = 8;
            Assert.AreEqual(Z_BUF_ERROR, compress_z(cmpPtr, ref tinyLen, srcPtr, (nuint)payload.Length));
        }
    }
}

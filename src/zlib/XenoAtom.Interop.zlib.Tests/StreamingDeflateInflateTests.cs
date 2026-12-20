// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.zlib;

[TestClass]
public class StreamingDeflateInflateTests
{
    private static byte[] CreateTextPayload(int repeatCount)
    {
        var sb = new StringBuilder(repeatCount * 64);
        for (int i = 0; i < repeatCount; i++)
        {
            sb.Append("Line ").Append(i).Append(": XenoAtom.Interop.zlib streaming test payload! ");
            if ((i & 3) == 0)
            {
                sb.AppendLine("Compression works across Windows, Alpine x64, and Alpine arm64.");
            }
            else
            {
                sb.AppendLine();
            }
        }
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static unsafe byte[] DeflateChunked(
        ReadOnlySpan<byte> input,
        int windowBits,
        int level = Z_DEFAULT_COMPRESSION,
        int inputChunkSize = 4096,
        int outputChunkSize = 4096,
        z_flush_t? midFlush = null)
    {
        using var output = new MemoryStream();
        var outChunk = new byte[outputChunkSize];
        z_stream strm = default;
        Assert.AreEqual(Z_OK, deflateInit2(ref strm, level, (int)Z_DEFLATED, windowBits, 8, (int)Z_DEFAULT_STRATEGY));
        try
        {
            fixed (byte* inBase = input)
            fixed (byte* outPtr = outChunk)
            {
                int offset = 0;
                int chunkIndex = 0;
                while (offset < input.Length || input.Length == 0)
                {
                    int take = Math.Min(inputChunkSize, input.Length - offset);
                    bool isLast = offset + take >= input.Length;
                    strm.next_in = input.Length == 0 ? null : inBase + offset;
                    strm.avail_in = (uint)take;

                    z_flush_t flush = isLast
                        ? Z_FINISH
                        : (midFlush.HasValue && (chunkIndex % 3 == 2) ? midFlush.Value : Z_NO_FLUSH);

                    while (true)
                    {
                        strm.next_out = outPtr;
                        strm.avail_out = (uint)outChunk.Length;

                        var ret = deflate(ref strm, flush);
                        Assert.IsTrue(ret == Z_OK || ret == Z_STREAM_END || ret == Z_BUF_ERROR, $"Unexpected deflate result: {ret}");

                        int produced = outChunk.Length - (int)strm.avail_out;
                        if (produced > 0)
                        {
                            output.Write(outChunk, 0, produced);
                        }

                        if (ret == Z_STREAM_END)
                        {
                            break;
                        }

                        if (strm.avail_out != 0)
                        {
                            if (flush == Z_FINISH)
                            {
                                Assert.Fail($"Expected Z_STREAM_END on Z_FINISH, got {ret}");
                            }
                            break;
                        }
                    }

                    offset += take;
                    chunkIndex++;
                    if (input.Length == 0)
                    {
                        break;
                    }
                }

                Assert.AreEqual((nuint)input.Length, strm.total_in.Value);
                Assert.AreEqual((nuint)output.Length, strm.total_out.Value);
            }
        }
        finally
        {
            Assert.AreEqual(Z_OK, deflateEnd(ref strm));
        }

        return output.ToArray();
    }

    private static unsafe byte[] InflateChunked(
        ReadOnlySpan<byte> compressed,
        int windowBits,
        int inputChunkSize = 4096,
        int outputChunkSize = 4096,
        uint? expectedAdler = null)
    {
        using var output = new MemoryStream();
        var outChunk = new byte[outputChunkSize];
        z_stream strm = default;
        Assert.AreEqual(Z_OK, inflateInit2(ref strm, windowBits));
        try
        {
            fixed (byte* inBase = compressed)
            fixed (byte* outPtr = outChunk)
            {
                int offset = 0;
                z_result_t ret = Z_OK;
                while (ret != Z_STREAM_END)
                {
                    if (strm.avail_in == 0 && offset < compressed.Length)
                    {
                        int take = Math.Min(inputChunkSize, compressed.Length - offset);
                        strm.next_in = inBase + offset;
                        strm.avail_in = (uint)take;
                        offset += take;
                    }

                    strm.next_out = outPtr;
                    strm.avail_out = (uint)outChunk.Length;

                    ret = inflate(ref strm, Z_NO_FLUSH);
                    Assert.IsTrue(ret == Z_OK || ret == Z_STREAM_END, $"Unexpected inflate result: {ret} (msg={strm.msg_string})");

                    int produced = outChunk.Length - (int)strm.avail_out;
                    if (produced > 0)
                    {
                        output.Write(outChunk, 0, produced);
                    }
                }

                Assert.AreEqual((nuint)compressed.Length, strm.total_in.Value);
                Assert.AreEqual((nuint)output.Length, strm.total_out.Value);
                if (expectedAdler.HasValue)
                {
                    Assert.AreEqual((nuint)expectedAdler.Value, strm.adler.Value);
                }
            }
        }
        finally
        {
            Assert.AreEqual(Z_OK, inflateEnd(ref strm));
        }

        return output.ToArray();
    }

    [TestMethod]
    public unsafe void TestAllThreeFormatsAndAutoDetect()
    {
        var payload = CreateTextPayload(300);
        uint expectedAdler;
        uint expectedCrc;
        fixed (byte* ptr = payload)
        {
            expectedAdler = adler32(1, ptr, (uint)payload.Length);
            expectedCrc = crc32(0, ptr, (uint)payload.Length);
        }

        // 1. Zlib format (MAX_WBITS)
        var zlibData = DeflateChunked(payload, MAX_WBITS);
        CollectionAssert.AreEqual(payload, InflateChunked(zlibData, MAX_WBITS, expectedAdler: expectedAdler));

        // 2. Raw deflate format (-MAX_WBITS)
        var rawData = DeflateChunked(payload, -MAX_WBITS);
        CollectionAssert.AreEqual(payload, InflateChunked(rawData, -MAX_WBITS));

        // 3. Gzip format (16 + MAX_WBITS)
        var gzipData = DeflateChunked(payload, 16 + MAX_WBITS);
        Assert.AreEqual((byte)0x1F, gzipData[0]);
        Assert.AreEqual((byte)0x8B, gzipData[1]);
        CollectionAssert.AreEqual(payload, InflateChunked(gzipData, 16 + MAX_WBITS, expectedAdler: expectedCrc));

        // 4. Auto-detect zlib OR gzip (32 + MAX_WBITS)
        CollectionAssert.AreEqual(payload, InflateChunked(zlibData, 32 + MAX_WBITS, expectedAdler: expectedAdler));
        CollectionAssert.AreEqual(payload, InflateChunked(gzipData, 32 + MAX_WBITS, expectedAdler: expectedCrc));
    }

    [TestMethod]
    public unsafe void TestGzipHeaderSetAndGet()
    {
        var payload = CreateTextPayload(50);
        const string expectedName = "report-2026.txt";
        const string expectedComment = "Generated by XenoAtom.Interop.zlib tests";
        const uint expectedTime = 1_700_000_000u;
        const int expectedOs = 3; // Unix
        var extraBytes = new byte[] { 0x58, 0x41, 0x04, 0x00, 0xDE, 0xAD, 0xBE, 0xEF };
        var nameBytes = Encoding.UTF8.GetBytes(expectedName + "\0");
        var commentBytes = Encoding.UTF8.GetBytes(expectedComment + "\0");

        byte[] gzipCompressed;
        z_stream dStrm = default;
        Assert.AreEqual(Z_OK, deflateInit2(ref dStrm, Z_DEFAULT_COMPRESSION, (int)Z_DEFLATED, 16 + MAX_WBITS, 8, (int)Z_DEFAULT_STRATEGY));
        try
        {
            fixed (byte* extraPtr = extraBytes)
            fixed (byte* namePtr = nameBytes)
            fixed (byte* commentPtr = commentBytes)
            fixed (byte* inPtr = payload)
            {
                gz_header writeHeader = default;
                writeHeader.text = 1;
                writeHeader.time = new CULong(expectedTime);
                writeHeader.os = expectedOs;
                writeHeader.extra = extraPtr;
                writeHeader.extra_len = (uint)extraBytes.Length;
                writeHeader.name = namePtr;
                writeHeader.comment = commentPtr;
                writeHeader.hcrc = 1;

                Assert.AreEqual(Z_OK, deflateSetHeader(ref dStrm, ref writeHeader));

                var bound = (int)deflateBound(ref dStrm, new CULong((uint)payload.Length)).Value;
                var outBuf = new byte[bound];
                fixed (byte* outPtr = outBuf)
                {
                    dStrm.next_in = inPtr;
                    dStrm.avail_in = (uint)payload.Length;
                    dStrm.next_out = outPtr;
                    dStrm.avail_out = (uint)outBuf.Length;

                    Assert.AreEqual(Z_STREAM_END, deflate(ref dStrm, Z_FINISH));
                    gzipCompressed = outBuf.AsSpan(0, (int)dStrm.total_out.Value).ToArray();
                }
            }
        }
        finally
        {
            Assert.AreEqual(Z_OK, deflateEnd(ref dStrm));
        }

        // Inflate and inspect gz_header
        var readExtra = new byte[64];
        var readName = new byte[128];
        var readComment = new byte[256];
        var decompressed = new byte[payload.Length];

        z_stream iStrm = default;
        Assert.AreEqual(Z_OK, inflateInit2(ref iStrm, 16 + MAX_WBITS));
        try
        {
            fixed (byte* extraPtr = readExtra)
            fixed (byte* namePtr = readName)
            fixed (byte* commentPtr = readComment)
            fixed (byte* inPtr = gzipCompressed)
            fixed (byte* outPtr = decompressed)
            {
                gz_header readHeader = default;
                readHeader.extra = extraPtr;
                readHeader.extra_max = (uint)readExtra.Length;
                readHeader.name = namePtr;
                readHeader.name_max = (uint)readName.Length;
                readHeader.comment = commentPtr;
                readHeader.comm_max = (uint)readComment.Length;

                Assert.AreEqual(Z_OK, inflateGetHeader(ref iStrm, ref readHeader));
                Assert.AreEqual(0, readHeader.done, "done should be 0 before header bytes are processed.");

                iStrm.next_in = inPtr;
                iStrm.avail_in = (uint)gzipCompressed.Length;
                iStrm.next_out = outPtr;
                iStrm.avail_out = (uint)decompressed.Length;

                Assert.AreEqual(Z_STREAM_END, inflate(ref iStrm, Z_FINISH));

                Assert.AreEqual(1, readHeader.done);
                Assert.AreEqual(1, readHeader.text);
                Assert.AreEqual((nuint)expectedTime, readHeader.time.Value);
                Assert.AreEqual(expectedOs, readHeader.os);
                Assert.AreEqual(1, readHeader.hcrc);
                Assert.AreEqual((uint)extraBytes.Length, readHeader.extra_len);
                CollectionAssert.AreEqual(extraBytes, readExtra.AsSpan(0, (int)readHeader.extra_len).ToArray());
                Assert.AreEqual(expectedName, readHeader.name_string);
                Assert.AreEqual(expectedComment, readHeader.comment_string);
            }
        }
        finally
        {
            Assert.AreEqual(Z_OK, inflateEnd(ref iStrm));
        }

        CollectionAssert.AreEqual(payload, decompressed);

        // Verify inflateGetHeader sets done == -1 when decoding a zlib stream with auto-detect (32 + MAX_WBITS).
        var zlibCompressed = DeflateChunked(payload, MAX_WBITS);
        z_stream autoStrm = default;
        Assert.AreEqual(Z_OK, inflateInit2(ref autoStrm, 32 + MAX_WBITS));
        try
        {
            fixed (byte* inPtr = zlibCompressed)
            fixed (byte* outPtr = decompressed)
            {
                gz_header nonGzipHeader = default;
                Assert.AreEqual(Z_OK, inflateGetHeader(ref autoStrm, ref nonGzipHeader));

                autoStrm.next_in = inPtr;
                autoStrm.avail_in = (uint)zlibCompressed.Length;
                autoStrm.next_out = outPtr;
                autoStrm.avail_out = (uint)decompressed.Length;

                Assert.AreEqual(Z_STREAM_END, inflate(ref autoStrm, Z_FINISH));
                Assert.AreEqual(-1, nonGzipHeader.done);
            }
        }
        finally
        {
            Assert.AreEqual(Z_OK, inflateEnd(ref autoStrm));
        }
    }

    [TestMethod]
    public unsafe void TestGzipFileRoundTripOnDisk()
    {
        var tempDir = TestPlatform.CreateTempDirectory("zlib-gzip");
        try
        {
            var payload = CreateTextPayload(200);
            var zlibGzPath = Path.Combine(tempDir, "from-zlib.gz");
            var dotnetGzPath = Path.Combine(tempDir, "from-dotnet.gz");

            // 1. Write .gz file via XenoAtom.Interop.zlib (with gz_header)
            var nameBytes = Encoding.UTF8.GetBytes("payload.log\0");
            var commentBytes = Encoding.UTF8.GetBytes("disk round-trip\0");
            z_stream dStrm = default;
            Assert.AreEqual(Z_OK, deflateInit2(ref dStrm, Z_DEFAULT_COMPRESSION, (int)Z_DEFLATED, 16 + MAX_WBITS, 8, (int)Z_DEFAULT_STRATEGY));
            try
            {
                fixed (byte* namePtr = nameBytes)
                fixed (byte* commentPtr = commentBytes)
                fixed (byte* inPtr = payload)
                {
                    gz_header hdr = default;
                    hdr.name = namePtr;
                    hdr.comment = commentPtr;
                    hdr.time = new CULong(1_750_000_000u);
                    hdr.os = 3;
                    Assert.AreEqual(Z_OK, deflateSetHeader(ref dStrm, ref hdr));

                    using var fs = new FileStream(zlibGzPath, FileMode.Create, FileAccess.Write, FileShare.None);
                    var outBuf = new byte[1024];
                    fixed (byte* outPtr = outBuf)
                    {
                        dStrm.next_in = inPtr;
                        dStrm.avail_in = (uint)payload.Length;
                        while (true)
                        {
                            dStrm.next_out = outPtr;
                            dStrm.avail_out = (uint)outBuf.Length;
                            var ret = deflate(ref dStrm, Z_FINISH);
                            Assert.IsTrue(ret == Z_OK || ret == Z_STREAM_END);
                            int written = outBuf.Length - (int)dStrm.avail_out;
                            if (written > 0) fs.Write(outBuf, 0, written);
                            if (ret == Z_STREAM_END) break;
                        }
                    }
                }
            }
            finally
            {
                Assert.AreEqual(Z_OK, deflateEnd(ref dStrm));
            }

            // Read back with .NET GZipStream
            using (var fs = File.OpenRead(zlibGzPath))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            using (var ms = new MemoryStream())
            {
                gz.CopyTo(ms);
                CollectionAssert.AreEqual(payload, ms.ToArray());
            }

            // Read back with zlib and verify header
            var rawFileBytes = File.ReadAllBytes(zlibGzPath);
            var readName = new byte[64];
            var readComment = new byte[64];
            var inflated = new byte[payload.Length];
            z_stream iStrm = default;
            Assert.AreEqual(Z_OK, inflateInit2(ref iStrm, 16 + MAX_WBITS));
            try
            {
                fixed (byte* inPtr = rawFileBytes)
                fixed (byte* outPtr = inflated)
                fixed (byte* namePtr = readName)
                fixed (byte* commentPtr = readComment)
                {
                    gz_header hdr = default;
                    hdr.name = namePtr;
                    hdr.name_max = (uint)readName.Length;
                    hdr.comment = commentPtr;
                    hdr.comm_max = (uint)readComment.Length;
                    Assert.AreEqual(Z_OK, inflateGetHeader(ref iStrm, ref hdr));

                    iStrm.next_in = inPtr;
                    iStrm.avail_in = (uint)rawFileBytes.Length;
                    iStrm.next_out = outPtr;
                    iStrm.avail_out = (uint)inflated.Length;
                    Assert.AreEqual(Z_STREAM_END, inflate(ref iStrm, Z_FINISH));
                    Assert.AreEqual(1, hdr.done);
                    Assert.AreEqual("payload.log", hdr.name_string);
                    Assert.AreEqual("disk round-trip", hdr.comment_string);
                }
            }
            finally
            {
                Assert.AreEqual(Z_OK, inflateEnd(ref iStrm));
            }
            CollectionAssert.AreEqual(payload, inflated);

            // 2. Write .gz file via .NET GZipStream and read back via zlib
            using (var fs = File.Create(dotnetGzPath))
            using (var gz = new GZipStream(fs, CompressionLevel.SmallestSize))
            {
                gz.Write(payload, 0, payload.Length);
            }

            var dotnetFileBytes = File.ReadAllBytes(dotnetGzPath);
            CollectionAssert.AreEqual(payload, InflateChunked(dotnetFileBytes, 16 + MAX_WBITS, inputChunkSize: 64, outputChunkSize: 97));
        }
        finally
        {
            TestPlatform.TryDeleteDirectory(tempDir);
        }
    }

    [TestMethod]
    public unsafe void TestTinyChunkedStreamingAndFlushModes()
    {
        var payload = CreateTextPayload(80);
        int[] formats = [MAX_WBITS, -MAX_WBITS, 16 + MAX_WBITS];
        z_flush_t[] flushModes = [Z_NO_FLUSH, Z_PARTIAL_FLUSH, Z_SYNC_FLUSH, Z_FULL_FLUSH];

        foreach (var wbits in formats)
        {
            foreach (var midFlush in flushModes)
            {
                var compressed = DeflateChunked(payload, wbits, inputChunkSize: 17, outputChunkSize: 23, midFlush: midFlush);
                var decompressed = InflateChunked(compressed, wbits, inputChunkSize: 17, outputChunkSize: 23);
                CollectionAssert.AreEqual(payload, decompressed, $"Failed for windowBits={wbits}, flush={midFlush}");
            }
        }

        // Verify Z_SYNC_FLUSH allows immediate incremental decompression before Z_FINISH!
        var msg1 = Encoding.UTF8.GetBytes("First interactive packet before sync flush.");
        var msg2 = Encoding.UTF8.GetBytes("Second interactive packet before finish.");

        z_stream dStrm = default;
        z_stream iStrm = default;
        bool dInit = false;
        bool iInit = false;
        try
        {
            Assert.AreEqual(Z_OK, deflateInit(ref dStrm, Z_DEFAULT_COMPRESSION));
            dInit = true;
            Assert.AreEqual(Z_OK, inflateInit(ref iStrm));
            iInit = true;

            var wire = new byte[512];
            var decoded = new byte[512];

            fixed (byte* m1Ptr = msg1)
            fixed (byte* m2Ptr = msg2)
            fixed (byte* wirePtr = wire)
            fixed (byte* decPtr = decoded)
            {
                // Deflate packet 1 with Z_SYNC_FLUSH
                dStrm.next_in = m1Ptr;
                dStrm.avail_in = (uint)msg1.Length;
                dStrm.next_out = wirePtr;
                dStrm.avail_out = (uint)wire.Length;
                Assert.AreEqual(Z_OK, deflate(ref dStrm, Z_SYNC_FLUSH));
                uint packet1WireLen = (uint)wire.Length - dStrm.avail_out;
                Assert.IsGreaterThan(0u, packet1WireLen);

                // Inflate packet 1 immediately without Z_FINISH
                iStrm.next_in = wirePtr;
                iStrm.avail_in = packet1WireLen;
                iStrm.next_out = decPtr;
                iStrm.avail_out = (uint)decoded.Length;
                Assert.AreEqual(Z_OK, inflate(ref iStrm, Z_SYNC_FLUSH));
                uint decoded1Len = (uint)decoded.Length - iStrm.avail_out;
                Assert.AreEqual((uint)msg1.Length, decoded1Len);
                CollectionAssert.AreEqual(msg1, decoded.AsSpan(0, (int)decoded1Len).ToArray());

                // Deflate packet 2 with Z_FINISH
                dStrm.next_in = m2Ptr;
                dStrm.avail_in = (uint)msg2.Length;
                dStrm.next_out = wirePtr;
                dStrm.avail_out = (uint)wire.Length;
                Assert.AreEqual(Z_STREAM_END, deflate(ref dStrm, Z_FINISH));
                uint packet2WireLen = (uint)wire.Length - dStrm.avail_out;

                // Inflate packet 2 to Z_STREAM_END
                iStrm.next_in = wirePtr;
                iStrm.avail_in = packet2WireLen;
                iStrm.next_out = decPtr;
                iStrm.avail_out = (uint)decoded.Length;
                Assert.AreEqual(Z_STREAM_END, inflate(ref iStrm, Z_FINISH));
                uint decoded2Len = (uint)decoded.Length - iStrm.avail_out;
                Assert.AreEqual((uint)msg2.Length, decoded2Len);
                CollectionAssert.AreEqual(msg2, decoded.AsSpan(0, (int)decoded2Len).ToArray());

                Assert.AreEqual((nuint)(msg1.Length + msg2.Length), dStrm.total_in.Value);
                Assert.AreEqual((nuint)(msg1.Length + msg2.Length), iStrm.total_out.Value);
            }

            dInit = false;
            Assert.AreEqual(Z_OK, deflateEnd(ref dStrm));
            iInit = false;
            Assert.AreEqual(Z_OK, inflateEnd(ref iStrm));
        }
        finally
        {
            if (dInit) _ = deflateEnd(ref dStrm);
            if (iInit) _ = inflateEnd(ref iStrm);
        }
    }

    [TestMethod]
    public unsafe void TestDeflateBoundAndDeflateBoundZ()
    {
        var payload = new byte[65536];
        new Random(555).NextBytes(payload);
        int[] formats = [MAX_WBITS, -MAX_WBITS, 16 + MAX_WBITS];
        bool hasDeflateBoundZ = VersionAndFlagsTests.IsZlibVersionAtLeast(1, 3, 2);
        if (TestPlatform.IsAlpineTestEnvironment)
        {
            Assert.IsTrue(hasDeflateBoundZ);
        }

        foreach (var wbits in formats)
        {
            z_stream strm = default;
            Assert.AreEqual(Z_OK, deflateInit2(ref strm, Z_DEFAULT_COMPRESSION, (int)Z_DEFLATED, wbits, 8, (int)Z_DEFAULT_STRATEGY));
            try
            {
                var bound = deflateBound(ref strm, new CULong((uint)payload.Length)).Value;
                Assert.IsGreaterThan((nuint)payload.Length, bound);

                if (hasDeflateBoundZ)
                {
                    Assert.AreEqual(bound, deflateBound_z(ref strm, (nuint)payload.Length));

                    // Allocation-free 64-bit length (> 4 GiB) test on 64-bit platforms.
                    if (Environment.Is64BitProcess)
                    {
                        ulong fiveGiBVal = 5_000_000_000UL;
                        nuint fiveGiB = checked((nuint)fiveGiBVal);
                        nuint largeBoundZ = deflateBound_z(ref strm, fiveGiB);
                        Assert.IsGreaterThan(fiveGiB, largeBoundZ);
                        if (Unsafe.SizeOf<CULong>() == 8)
                        {
                            Assert.AreEqual(largeBoundZ, deflateBound(ref strm, new CULong(fiveGiB)).Value);
                        }
                    }
                }

                var outBuf = new byte[(int)bound];
                fixed (byte* inPtr = payload)
                fixed (byte* outPtr = outBuf)
                {
                    strm.next_in = inPtr;
                    strm.avail_in = (uint)payload.Length;
                    strm.next_out = outPtr;
                    strm.avail_out = (uint)outBuf.Length;
                    Assert.AreEqual(Z_STREAM_END, deflate(ref strm, Z_FINISH));
                    Assert.IsLessThanOrEqualTo(bound, strm.total_out.Value);
                }
            }
            finally
            {
                Assert.AreEqual(Z_OK, deflateEnd(ref strm));
            }
        }
    }

    [TestMethod]
    public unsafe void TestDeflateResetInflateResetAndInflateReset2()
    {
        z_stream dStrm = default;
        z_stream iStrm = default;
        bool dInit = false;
        bool iInit = false;
        try
        {
            Assert.AreEqual(Z_OK, deflateInit(ref dStrm, Z_DEFAULT_COMPRESSION));
            dInit = true;
            Assert.AreEqual(Z_OK, inflateInit(ref iStrm));
            iInit = true;

            for (int round = 0; round < 5; round++)
            {
                var payload = Encoding.UTF8.GetBytes($"Reset round #{round}: " + new string((char)('A' + round), 1000 + round * 137));
                var bound = (int)deflateBound(ref dStrm, new CULong((uint)payload.Length)).Value;
                var compressed = new byte[bound];
                var decompressed = new byte[payload.Length];

                fixed (byte* inPtr = payload)
                fixed (byte* cmpPtr = compressed)
                fixed (byte* outPtr = decompressed)
                {
                    dStrm.next_in = inPtr;
                    dStrm.avail_in = (uint)payload.Length;
                    dStrm.next_out = cmpPtr;
                    dStrm.avail_out = (uint)compressed.Length;
                    Assert.AreEqual(Z_STREAM_END, deflate(ref dStrm, Z_FINISH));
                    var cmpLen = (uint)dStrm.total_out.Value;

                    iStrm.next_in = cmpPtr;
                    iStrm.avail_in = cmpLen;
                    iStrm.next_out = outPtr;
                    iStrm.avail_out = (uint)decompressed.Length;
                    Assert.AreEqual(Z_STREAM_END, inflate(ref iStrm, Z_FINISH));
                    Assert.AreEqual((nuint)payload.Length, iStrm.total_out.Value);
                }

                CollectionAssert.AreEqual(payload, decompressed);
                Assert.AreEqual(Z_OK, deflateReset(ref dStrm));
                Assert.AreEqual((nuint)0, dStrm.total_in.Value);
                Assert.AreEqual((nuint)0, dStrm.total_out.Value);
                Assert.AreEqual(Z_OK, inflateReset(ref iStrm));
                Assert.AreEqual((nuint)0, iStrm.total_in.Value);
                Assert.AreEqual((nuint)0, iStrm.total_out.Value);
            }

            // Use inflateReset2 to switch a single inflate stream across zlib, raw deflate, and gzip!
            var sample = CreateTextPayload(30);
            int[] formats = [MAX_WBITS, -MAX_WBITS, 16 + MAX_WBITS];
            foreach (var wbits in formats)
            {
                var cmp = DeflateChunked(sample, wbits);
                var dec = new byte[sample.Length];
                Assert.AreEqual(Z_OK, inflateReset2(ref iStrm, wbits));
                fixed (byte* inPtr = cmp)
                fixed (byte* outPtr = dec)
                {
                    iStrm.next_in = inPtr;
                    iStrm.avail_in = (uint)cmp.Length;
                    iStrm.next_out = outPtr;
                    iStrm.avail_out = (uint)dec.Length;
                    Assert.AreEqual(Z_STREAM_END, inflate(ref iStrm, Z_FINISH));
                }
                CollectionAssert.AreEqual(sample, dec);
            }

            dInit = false;
            Assert.AreEqual(Z_OK, deflateEnd(ref dStrm));
            iInit = false;
            Assert.AreEqual(Z_OK, inflateEnd(ref iStrm));
        }
        finally
        {
            if (dInit) _ = deflateEnd(ref dStrm);
            if (iInit) _ = inflateEnd(ref iStrm);
        }
    }

    [TestMethod]
    public unsafe void TestDeflateCopyAndInflateCopy()
    {
        var prefix = Encoding.UTF8.GetBytes("Shared prefix text repeated many times for compression state! " + new string('P', 512));
        var suffixA = Encoding.UTF8.GetBytes("Branch A suffix data 1111111111.");
        var suffixB = Encoding.UTF8.GetBytes("Branch B completely different suffix 2222222222.");

        byte[] branchACompressed;
        byte[] branchBCompressed;

        // 1. deflateCopy mid-stream
        z_stream dOrig = default;
        z_stream dCopy = default;
        bool dCopyInit = false;
        Assert.AreEqual(Z_OK, deflateInit(ref dOrig, Z_DEFAULT_COMPRESSION));
        try
        {
            var bufA = new byte[4096];
            var bufB = new byte[4096];
            fixed (byte* pPtr = prefix)
            fixed (byte* aPtr = suffixA)
            fixed (byte* bPtr = suffixB)
            fixed (byte* outA = bufA)
            fixed (byte* outB = bufB)
            {
                dOrig.next_in = pPtr;
                dOrig.avail_in = (uint)prefix.Length;
                dOrig.next_out = outA;
                dOrig.avail_out = (uint)bufA.Length;
                Assert.AreEqual(Z_OK, deflate(ref dOrig, Z_SYNC_FLUSH));
                int prefixCompressedLen = (int)dOrig.total_out.Value;
                Buffer.BlockCopy(bufA, 0, bufB, 0, prefixCompressedLen);

                Assert.AreEqual(Z_OK, deflateCopy(ref dCopy, ref dOrig));
                dCopyInit = true;

                // Finish original with suffixA
                dOrig.next_in = aPtr;
                dOrig.avail_in = (uint)suffixA.Length;
                Assert.AreEqual(Z_STREAM_END, deflate(ref dOrig, Z_FINISH));
                branchACompressed = bufA.AsSpan(0, (int)dOrig.total_out.Value).ToArray();

                // Finish copy with suffixB
                dCopy.next_in = bPtr;
                dCopy.avail_in = (uint)suffixB.Length;
                dCopy.next_out = outB + prefixCompressedLen;
                dCopy.avail_out = (uint)(bufB.Length - prefixCompressedLen);
                Assert.AreEqual(Z_STREAM_END, deflate(ref dCopy, Z_FINISH));
                branchBCompressed = bufB.AsSpan(0, (int)dCopy.total_out.Value).ToArray();
            }

            dCopyInit = false;
            Assert.AreEqual(Z_OK, deflateEnd(ref dCopy));
            Assert.AreEqual(Z_OK, deflateEnd(ref dOrig));
            dOrig = default;
        }
        finally
        {
            if (dCopyInit) _ = deflateEnd(ref dCopy);
            if (dOrig.state.Handle != 0) _ = deflateEnd(ref dOrig);
        }

        CollectionAssert.AreEqual(prefix.Concat(suffixA).ToArray(), InflateChunked(branchACompressed, MAX_WBITS));
        CollectionAssert.AreEqual(prefix.Concat(suffixB).ToArray(), InflateChunked(branchBCompressed, MAX_WBITS));

        // 2. inflateCopy mid-stream
        var expectedFull = prefix.Concat(suffixA).ToArray();
        z_stream iOrig = default;
        z_stream iCopy = default;
        bool iCopyInit = false;
        Assert.AreEqual(Z_OK, inflateInit(ref iOrig));
        try
        {
            var decOrig = new byte[expectedFull.Length];
            var decCopy = new byte[expectedFull.Length];
            int midIn = branchACompressed.Length / 2;

            fixed (byte* inPtr = branchACompressed)
            fixed (byte* outOrig = decOrig)
            fixed (byte* outCopy = decCopy)
            {
                iOrig.next_in = inPtr;
                iOrig.avail_in = (uint)midIn;
                iOrig.next_out = outOrig;
                iOrig.avail_out = (uint)decOrig.Length;
                Assert.AreEqual(Z_OK, inflate(ref iOrig, Z_NO_FLUSH));
                int producedSoFar = (int)iOrig.total_out.Value;
                Buffer.BlockCopy(decOrig, 0, decCopy, 0, producedSoFar);

                Assert.AreEqual(Z_OK, inflateCopy(ref iCopy, ref iOrig));
                iCopyInit = true;

                // Complete original
                iOrig.next_in = inPtr + midIn;
                iOrig.avail_in = (uint)(branchACompressed.Length - midIn);
                Assert.AreEqual(Z_STREAM_END, inflate(ref iOrig, Z_FINISH));

                // Complete copy independently
                iCopy.next_in = inPtr + midIn;
                iCopy.avail_in = (uint)(branchACompressed.Length - midIn);
                iCopy.next_out = outCopy + producedSoFar;
                iCopy.avail_out = (uint)(decCopy.Length - producedSoFar);
                Assert.AreEqual(Z_STREAM_END, inflate(ref iCopy, Z_FINISH));
            }

            CollectionAssert.AreEqual(expectedFull, decOrig);
            CollectionAssert.AreEqual(expectedFull, decCopy);

            iCopyInit = false;
            Assert.AreEqual(Z_OK, inflateEnd(ref iCopy));
            Assert.AreEqual(Z_OK, inflateEnd(ref iOrig));
            iOrig = default;
        }
        finally
        {
            if (iCopyInit) _ = inflateEnd(ref iCopy);
            if (iOrig.state.Handle != 0) _ = inflateEnd(ref iOrig);
        }
    }

    [TestMethod]
    public unsafe void TestDeflateParamsTunePendingAndUsed()
    {
        var part1 = CreateTextPayload(40);
        var part2 = CreateTextPayload(40);
        var part3 = CreateTextPayload(40);
        var combined = part1.Concat(part2).Concat(part3).ToArray();
        var outBuf = new byte[combined.Length * 2 + 1024];

        bool hasDeflateUsed = VersionAndFlagsTests.IsZlibVersionAtLeast(1, 3, 2);
        if (TestPlatform.IsAlpineTestEnvironment)
        {
            Assert.IsTrue(hasDeflateUsed);
        }

        byte[] compressed;
        z_stream dStrm = default;
        Assert.AreEqual(Z_OK, deflateInit(ref dStrm, Z_BEST_SPEED));
        try
        {
            fixed (byte* p1 = part1)
            fixed (byte* p2 = part2)
            fixed (byte* p3 = part3)
            fixed (byte* outPtr = outBuf)
            {
                dStrm.next_out = outPtr;
                dStrm.avail_out = (uint)outBuf.Length;

                if (hasDeflateUsed)
                {
                    int usedBeforeFlush = -1;
                    Assert.AreEqual(Z_OK, deflateUsed(ref dStrm, ref usedBeforeFlush));
                    Assert.AreEqual(0, usedBeforeFlush);
                }

                // Part 1 at Z_BEST_SPEED + Z_DEFAULT_STRATEGY, tuned
                Assert.AreEqual(Z_OK, deflateTune(ref dStrm, 8, 16, 32, 64));
                dStrm.next_in = p1;
                dStrm.avail_in = (uint)part1.Length;
                Assert.AreEqual(Z_OK, deflate(ref dStrm, Z_BLOCK));

                uint pending = 0;
                int bits = -1;
                Assert.AreEqual(Z_OK, deflatePending(ref dStrm, ref pending, ref bits));
                Assert.IsTrue(bits is >= 0 and <= 7, $"deflatePending bits out of range: {bits}");

                // Switch to Z_BEST_COMPRESSION + Z_FILTERED
                Assert.AreEqual(Z_OK, deflateParams(ref dStrm, Z_BEST_COMPRESSION, (int)Z_FILTERED));
                dStrm.next_in = p2;
                dStrm.avail_in = (uint)part2.Length;
                Assert.AreEqual(Z_OK, deflate(ref dStrm, Z_SYNC_FLUSH));

                if (hasDeflateUsed)
                {
                    int usedAfterFlush = -1;
                    Assert.AreEqual(Z_OK, deflateUsed(ref dStrm, ref usedAfterFlush));
                    Assert.IsTrue(usedAfterFlush is >= 1 and <= 8, $"deflateUsed bits out of range: {usedAfterFlush}");
                }

                // Switch to Z_NO_COMPRESSION + Z_RLE
                Assert.AreEqual(Z_OK, deflateParams(ref dStrm, Z_NO_COMPRESSION, (int)Z_RLE));
                dStrm.next_in = p3;
                dStrm.avail_in = (uint)part3.Length;
                Assert.AreEqual(Z_STREAM_END, deflate(ref dStrm, Z_FINISH));

                compressed = outBuf.AsSpan(0, (int)dStrm.total_out.Value).ToArray();
            }
        }
        finally
        {
            Assert.AreEqual(Z_OK, deflateEnd(ref dStrm));
        }

        CollectionAssert.AreEqual(combined, InflateChunked(compressed, MAX_WBITS));
    }

    [TestMethod]
    public unsafe void TestDeflatePrimeAndInflatePrime()
    {
        // Inject a 5-bit custom header (0b10101) at the beginning of a raw deflate stream via deflatePrime,
        // verify those low 5 bits in byte 0, and use inflatePrime to feed the remaining 3 bits of byte 0!
        var payload = Encoding.UTF8.GetBytes("Testing deflatePrime and inflatePrime bit-level stream splicing!");
        const int customBits = 5;
        const int customValue = 0b10101;

        var compressed = new byte[1024];
        int compressedLen;
        z_stream dStrm = default;
        Assert.AreEqual(Z_OK, deflateInit2(ref dStrm, Z_DEFAULT_COMPRESSION, (int)Z_DEFLATED, -MAX_WBITS, 8, (int)Z_DEFAULT_STRATEGY));
        try
        {
            fixed (byte* inPtr = payload)
            fixed (byte* outPtr = compressed)
            {
                dStrm.next_out = outPtr;
                dStrm.avail_out = (uint)compressed.Length;

                Assert.AreEqual(Z_OK, deflatePrime(ref dStrm, customBits, customValue));

                uint pending = 0;
                int pendingBits = 0;
                Assert.AreEqual(Z_OK, deflatePending(ref dStrm, ref pending, ref pendingBits));
                Assert.AreEqual(customBits, pendingBits);

                dStrm.next_in = inPtr;
                dStrm.avail_in = (uint)payload.Length;
                Assert.AreEqual(Z_STREAM_END, deflate(ref dStrm, Z_FINISH));
                compressedLen = (int)dStrm.total_out.Value;
            }
        }
        finally
        {
            Assert.AreEqual(Z_OK, deflateEnd(ref dStrm));
        }

        // Verify the low 5 bits of byte 0 match our customValue.
        Assert.AreEqual(customValue, compressed[0] & ((1 << customBits) - 1));

        // Feed the remaining 3 upper bits of byte 0 via inflatePrime, then inflate from byte 1 onward.
        var decompressed = new byte[payload.Length];
        z_stream iStrm = default;
        Assert.AreEqual(Z_OK, inflateInit2(ref iStrm, -MAX_WBITS));
        try
        {
            fixed (byte* inPtr = compressed)
            fixed (byte* outPtr = decompressed)
            {
                // Verify clearing bit buffer with bits < 0 works cleanly.
                Assert.AreEqual(Z_OK, inflatePrime(ref iStrm, -1, 0));

                int remainingBits = 8 - customBits;
                Assert.AreEqual(Z_OK, inflatePrime(ref iStrm, remainingBits, compressed[0] >> customBits));

                iStrm.next_in = inPtr + 1;
                iStrm.avail_in = (uint)(compressedLen - 1);
                iStrm.next_out = outPtr;
                iStrm.avail_out = (uint)decompressed.Length;

                Assert.AreEqual(Z_STREAM_END, inflate(ref iStrm, Z_FINISH));
                Assert.AreEqual((nuint)payload.Length, iStrm.total_out.Value);
            }
        }
        finally
        {
            Assert.AreEqual(Z_OK, inflateEnd(ref iStrm));
        }

        CollectionAssert.AreEqual(payload, decompressed);
    }

    [TestMethod]
    public unsafe void TestInflateMarkAndInflateSyncRecovery()
    {
        var block1 = Encoding.UTF8.GetBytes("First block that will be corrupted before the full-flush sync point. " + new string('1', 256));
        var block2 = Encoding.UTF8.GetBytes("Second block after Z_FULL_FLUSH that must be cleanly recovered via inflateSync!");

        var compressed = new byte[4096];
        int block1EndOffset;
        int totalCompressedLen;

        z_stream dStrm = default;
        Assert.AreEqual(Z_OK, deflateInit(ref dStrm, Z_DEFAULT_COMPRESSION));
        try
        {
            fixed (byte* b1Ptr = block1)
            fixed (byte* b2Ptr = block2)
            fixed (byte* outPtr = compressed)
            {
                dStrm.next_out = outPtr;
                dStrm.avail_out = (uint)compressed.Length;

                dStrm.next_in = b1Ptr;
                dStrm.avail_in = (uint)block1.Length;
                Assert.AreEqual(Z_OK, deflate(ref dStrm, Z_FULL_FLUSH));
                block1EndOffset = (int)dStrm.total_out.Value;

                dStrm.next_in = b2Ptr;
                dStrm.avail_in = (uint)block2.Length;
                Assert.AreEqual(Z_STREAM_END, deflate(ref dStrm, Z_FINISH));
                totalCompressedLen = (int)dStrm.total_out.Value;
            }
        }
        finally
        {
            Assert.AreEqual(Z_OK, deflateEnd(ref dStrm));
        }

        // Verify inflateMark on clean stream: outside a block (after Z_BLOCK header stop -> -65536)
        // and inside a block (paused mid-block with small output buffer -> != -65536).
        z_stream markStrm = default;
        Assert.AreEqual(Z_OK, inflateInit(ref markStrm));
        try
        {
            var tmpOut = new byte[block1.Length + block2.Length];
            fixed (byte* inPtr = compressed)
            fixed (byte* outPtr = tmpOut)
            {
                markStrm.next_in = inPtr;
                markStrm.avail_in = (uint)totalCompressedLen;
                markStrm.next_out = outPtr;
                markStrm.avail_out = (uint)tmpOut.Length;

                // First Z_BLOCK stops after zlib header, outside of any deflate block: upper 16 bits == -1, lower == 0.
                Assert.AreEqual(Z_OK, inflate(ref markStrm, Z_BLOCK));
                var headerMark = inflateMark(ref markStrm);
                Assert.AreEqual((nint)(-65536), headerMark.Value);

                // Pause mid-block with a small 8-byte output window: inflate is now inside a block (mark != -65536).
                markStrm.next_out = outPtr;
                markStrm.avail_out = 8;
                Assert.AreEqual(Z_OK, inflate(ref markStrm, Z_NO_FLUSH));
                var midBlockMark = inflateMark(ref markStrm);
                Assert.AreNotEqual((nint)(-65536), midBlockMark.Value);
            }
        }
        finally
        {
            Assert.AreEqual(Z_OK, inflateEnd(ref markStrm));
        }

        // Corrupt bytes inside block 1 (after the 2-byte zlib header and strictly before the 4-byte Z_FULL_FLUSH sync marker 00 00 FF FF).
        var corrupted = compressed.AsSpan(0, totalCompressedLen).ToArray();
        ReadOnlySpan<byte> syncMarker = [0x00, 0x00, 0xFF, 0xFF];
        int syncOffset = corrupted.AsSpan(0, block1EndOffset).IndexOf(syncMarker);
        Assert.IsGreaterThan(4, syncOffset, "Expected Z_FULL_FLUSH sync marker (00 00 FF FF) in block 1 output.");
        corrupted[2] ^= 0xFF;
        corrupted[3] ^= 0xAA;

        z_stream syncStrm = default;
        Assert.AreEqual(Z_OK, inflateInit(ref syncStrm));
        try
        {
            var recovered = new byte[block1.Length + block2.Length + 64];
            fixed (byte* inPtr = corrupted)
            fixed (byte* outPtr = recovered)
            {
                syncStrm.next_in = inPtr;
                syncStrm.avail_in = (uint)corrupted.Length;
                syncStrm.next_out = outPtr;
                syncStrm.avail_out = (uint)recovered.Length;

                var ret = inflate(ref syncStrm, Z_NO_FLUSH);
                Assert.AreEqual(Z_DATA_ERROR, ret);

                // Synchronize to the next Z_FULL_FLUSH marker (00 00 FF FF)
                Assert.AreEqual(Z_OK, inflateSync(ref syncStrm));

                // Reset output buffer to capture recovered block 2 cleanly
                syncStrm.next_out = outPtr;
                syncStrm.avail_out = (uint)recovered.Length;
                ret = inflate(ref syncStrm, Z_FINISH);
                // Checksum at end of zlib stream will fail (Z_DATA_ERROR) because block 1 was skipped,
                // OR Z_OK/Z_STREAM_END; either way block 2 bytes must be fully decoded!
                Assert.IsTrue(ret == Z_DATA_ERROR || ret == Z_STREAM_END || ret == Z_OK, $"Unexpected result after sync: {ret}");
                int decodedBytes = recovered.Length - (int)syncStrm.avail_out;
                var decodedText = Encoding.UTF8.GetString(recovered, 0, decodedBytes);
                StringAssert.Contains(decodedText, Encoding.UTF8.GetString(block2));
            }
        }
        finally
        {
            Assert.AreEqual(Z_OK, inflateEnd(ref syncStrm));
        }
    }

    [TestMethod]
    public unsafe void TestPresetDictionaryZlibAndRaw()
    {
        var dictionary = Encoding.UTF8.GetBytes("XenoAtom.Interop.zlib preset dictionary phrase alpha beta gamma delta epsilon ");
        var wrongDictionary = Encoding.UTF8.GetBytes("Completely unrelated wrong dictionary content 1234567890");
        var payload = Encoding.UTF8.GetBytes("XenoAtom.Interop.zlib preset dictionary phrase alpha beta gamma delta epsilon -- repeated: alpha beta gamma delta epsilon!");

        uint expectedDictAdler;
        fixed (byte* dictPtr = dictionary)
        {
            expectedDictAdler = adler32(1, dictPtr, (uint)dictionary.Length);
        }

        // 1. Zlib format with preset dictionary
        byte[] compressedWithDict;
        z_stream dStrm = default;
        Assert.AreEqual(Z_OK, deflateInit(ref dStrm, Z_BEST_COMPRESSION));
        try
        {
            fixed (byte* dictPtr = dictionary)
            fixed (byte* inPtr = payload)
            {
                Assert.AreEqual(Z_OK, deflateSetDictionary(ref dStrm, dictPtr, (uint)dictionary.Length));
                Assert.AreEqual((nuint)expectedDictAdler, dStrm.adler.Value);

                var retrievedDict = new byte[dictionary.Length + 16];
                uint retrievedLen = (uint)retrievedDict.Length;
                fixed (byte* retDictPtr = retrievedDict)
                {
                    Assert.AreEqual(Z_OK, deflateGetDictionary(ref dStrm, retDictPtr, ref retrievedLen));
                }
                Assert.AreEqual((uint)dictionary.Length, retrievedLen);
                CollectionAssert.AreEqual(dictionary, retrievedDict.AsSpan(0, (int)retrievedLen).ToArray());

                var outBuf = new byte[compressBound((uint)payload.Length)];
                fixed (byte* outPtr = outBuf)
                {
                    dStrm.next_in = inPtr;
                    dStrm.avail_in = (uint)payload.Length;
                    dStrm.next_out = outPtr;
                    dStrm.avail_out = (uint)outBuf.Length;
                    Assert.AreEqual(Z_STREAM_END, deflate(ref dStrm, Z_FINISH));
                    compressedWithDict = outBuf.AsSpan(0, (int)dStrm.total_out.Value).ToArray();
                }
            }
        }
        finally
        {
            Assert.AreEqual(Z_OK, deflateEnd(ref dStrm));
        }

        // Dictionary should improve compression over standard deflate without dictionary
        var compressedNoDict = DeflateChunked(payload, MAX_WBITS, Z_BEST_COMPRESSION);
        Assert.IsLessThan(compressedNoDict.Length, compressedWithDict.Length);

        // Inflate zlib stream -> must request Z_NEED_DICT with matching adler
        var decompressed = new byte[payload.Length];
        z_stream iStrm = default;
        Assert.AreEqual(Z_OK, inflateInit(ref iStrm));
        try
        {
            fixed (byte* inPtr = compressedWithDict)
            fixed (byte* outPtr = decompressed)
            fixed (byte* dictPtr = dictionary)
            fixed (byte* wrongDictPtr = wrongDictionary)
            {
                iStrm.next_in = inPtr;
                iStrm.avail_in = (uint)compressedWithDict.Length;
                iStrm.next_out = outPtr;
                iStrm.avail_out = (uint)decompressed.Length;

                Assert.AreEqual(Z_NEED_DICT, inflate(ref iStrm, Z_NO_FLUSH));
                Assert.AreEqual((nuint)expectedDictAdler, iStrm.adler.Value);

                // Wrong dictionary must be rejected with Z_DATA_ERROR
                Assert.AreEqual(Z_DATA_ERROR, inflateSetDictionary(ref iStrm, wrongDictPtr, (uint)wrongDictionary.Length));

                // Correct dictionary must succeed
                Assert.AreEqual(Z_OK, inflateSetDictionary(ref iStrm, dictPtr, (uint)dictionary.Length));

                // Verify inflateGetDictionary returns the exact preset dictionary we just installed
                var inflatedDict = new byte[32768];
                uint inflatedDictLen = (uint)inflatedDict.Length;
                fixed (byte* infDictPtr = inflatedDict)
                {
                    Assert.AreEqual(Z_OK, inflateGetDictionary(ref iStrm, infDictPtr, ref inflatedDictLen));
                }
                Assert.AreEqual((uint)dictionary.Length, inflatedDictLen);
                CollectionAssert.AreEqual(dictionary, inflatedDict.AsSpan(0, (int)inflatedDictLen).ToArray());

                Assert.AreEqual(Z_STREAM_END, inflate(ref iStrm, Z_FINISH));
                Assert.AreEqual((nuint)payload.Length, iStrm.total_out.Value);
            }
        }
        finally
        {
            Assert.AreEqual(Z_OK, inflateEnd(ref iStrm));
        }

        CollectionAssert.AreEqual(payload, decompressed);

        // 2. Raw deflate format with preset dictionary (set before inflate, no Z_NEED_DICT header)
        byte[] rawWithDict;
        z_stream rdStrm = default;
        Assert.AreEqual(Z_OK, deflateInit2(ref rdStrm, Z_BEST_COMPRESSION, (int)Z_DEFLATED, -MAX_WBITS, 8, (int)Z_DEFAULT_STRATEGY));
        try
        {
            fixed (byte* dictPtr = dictionary)
            fixed (byte* inPtr = payload)
            {
                Assert.AreEqual(Z_OK, deflateSetDictionary(ref rdStrm, dictPtr, (uint)dictionary.Length));
                var outBuf = new byte[compressBound((uint)payload.Length)];
                fixed (byte* outPtr = outBuf)
                {
                    rdStrm.next_in = inPtr;
                    rdStrm.avail_in = (uint)payload.Length;
                    rdStrm.next_out = outPtr;
                    rdStrm.avail_out = (uint)outBuf.Length;
                    Assert.AreEqual(Z_STREAM_END, deflate(ref rdStrm, Z_FINISH));
                    rawWithDict = outBuf.AsSpan(0, (int)rdStrm.total_out.Value).ToArray();
                }
            }
        }
        finally
        {
            Assert.AreEqual(Z_OK, deflateEnd(ref rdStrm));
        }

        var rawDecompressed = new byte[payload.Length];
        z_stream riStrm = default;
        Assert.AreEqual(Z_OK, inflateInit2(ref riStrm, -MAX_WBITS));
        try
        {
            fixed (byte* dictPtr = dictionary)
            fixed (byte* inPtr = rawWithDict)
            fixed (byte* outPtr = rawDecompressed)
            {
                Assert.AreEqual(Z_OK, inflateSetDictionary(ref riStrm, dictPtr, (uint)dictionary.Length));
                riStrm.next_in = inPtr;
                riStrm.avail_in = (uint)rawWithDict.Length;
                riStrm.next_out = outPtr;
                riStrm.avail_out = (uint)rawDecompressed.Length;
                Assert.AreEqual(Z_STREAM_END, inflate(ref riStrm, Z_FINISH));
            }
        }
        finally
        {
            Assert.AreEqual(Z_OK, inflateEnd(ref riStrm));
        }

        CollectionAssert.AreEqual(payload, rawDecompressed);
    }

    private unsafe struct InflateBackInState
    {
        public byte* Data;
        public int Length;
        public int Offset;
        public int ChunkSize;
    }

    private unsafe struct InflateBackOutState
    {
        public byte* Buffer;
        public int Capacity;
        public int Written;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe uint InflateBackInCallback(void* desc, byte** buf)
    {
        var state = (InflateBackInState*)desc;
        int remaining = state->Length - state->Offset;
        if (remaining <= 0)
        {
            *buf = null;
            return 0;
        }

        int take = Math.Min(state->ChunkSize, remaining);
        *buf = state->Data + state->Offset;
        state->Offset += take;
        return (uint)take;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe int InflateBackOutCallback(void* desc, byte* buf, uint len)
    {
        var state = (InflateBackOutState*)desc;
        if (state->Written + (int)len > state->Capacity)
        {
            return 1; // signal error
        }

        Buffer.MemoryCopy(buf, state->Buffer + state->Written, state->Capacity - state->Written, len);
        state->Written += (int)len;
        return 0;
    }

    [TestMethod]
    public unsafe void TestInflateBackCallbacks()
    {
        var payload = CreateTextPayload(250);
        var rawCompressed = DeflateChunked(payload, -MAX_WBITS);
        var window = new byte[1 << MAX_WBITS];
        var output = new byte[payload.Length];

        fixed (byte* windowPtr = window)
        fixed (byte* inPtr = rawCompressed)
        fixed (byte* outPtr = output)
        {
            var inState = new InflateBackInState
            {
                Data = inPtr,
                Length = rawCompressed.Length,
                Offset = 0,
                ChunkSize = 19,
            };
            var outState = new InflateBackOutState
            {
                Buffer = outPtr,
                Capacity = output.Length,
                Written = 0,
            };

            z_stream strm = default;
            Assert.AreEqual(Z_OK, inflateBackInit(ref strm, MAX_WBITS, windowPtr));
            try
            {
                var ret = inflateBack(ref strm, &InflateBackInCallback, &inState, &InflateBackOutCallback, &outState);
                Assert.AreEqual(Z_STREAM_END, ret);
            }
            finally
            {
                Assert.AreEqual(Z_OK, inflateBackEnd(ref strm));
            }

            Assert.AreEqual(payload.Length, outState.Written);
        }

        CollectionAssert.AreEqual(payload, output);
    }

    [TestMethod]
    public void TestDotNetCompressionInteropBidirectional()
    {
        byte[][] payloads =
        [
            Array.Empty<byte>(),
            Encoding.UTF8.GetBytes("Bidirectional .NET System.IO.Compression <-> XenoAtom.Interop.zlib interop test!"),
            CreateTextPayload(2500),
        ];

        foreach (var payload in payloads)
        {
            // 1. GZip: zlib -> GZipStream
            var zlibGzip = DeflateChunked(payload, 16 + MAX_WBITS);
            using (var ms = new MemoryStream(zlibGzip))
            using (var gz = new GZipStream(ms, CompressionMode.Decompress))
            using (var outMs = new MemoryStream())
            {
                gz.CopyTo(outMs);
                CollectionAssert.AreEqual(payload, outMs.ToArray());
            }

            // 2. GZip: GZipStream -> zlib
            // Note: .NET GZipStream/ZLibStream/DeflateStream emit 0 bytes when closed with 0 bytes written.
            if (payload.Length > 0)
            {
                byte[] dotnetGzip;
                using (var ms = new MemoryStream())
                {
                    using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                    {
                        gz.Write(payload, 0, payload.Length);
                    }
                    dotnetGzip = ms.ToArray();
                }
                CollectionAssert.AreEqual(payload, InflateChunked(dotnetGzip, 16 + MAX_WBITS));
            }

            // 3. ZLib: zlib -> ZLibStream
            var zlibWrapped = DeflateChunked(payload, MAX_WBITS);
            using (var ms = new MemoryStream(zlibWrapped))
            using (var zs = new ZLibStream(ms, CompressionMode.Decompress))
            using (var outMs = new MemoryStream())
            {
                zs.CopyTo(outMs);
                CollectionAssert.AreEqual(payload, outMs.ToArray());
            }

            // 4. ZLib: ZLibStream -> zlib
            if (payload.Length > 0)
            {
                byte[] dotnetZlib;
                using (var ms = new MemoryStream())
                {
                    using (var zs = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                    {
                        zs.Write(payload, 0, payload.Length);
                    }
                    dotnetZlib = ms.ToArray();
                }
                CollectionAssert.AreEqual(payload, InflateChunked(dotnetZlib, MAX_WBITS));
            }

            // 5. Raw Deflate: zlib -> DeflateStream
            var zlibRaw = DeflateChunked(payload, -MAX_WBITS);
            using (var ms = new MemoryStream(zlibRaw))
            using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
            using (var outMs = new MemoryStream())
            {
                ds.CopyTo(outMs);
                CollectionAssert.AreEqual(payload, outMs.ToArray());
            }

            // 6. Raw Deflate: DeflateStream -> zlib
            // Note: .NET DeflateStream writes 0 bytes if closed with no data written (unlike GZipStream/ZLibStream).
            if (payload.Length > 0)
            {
                byte[] dotnetRaw;
                using (var ms = new MemoryStream())
                {
                    using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                    {
                        ds.Write(payload, 0, payload.Length);
                    }
                    dotnetRaw = ms.ToArray();
                }
                CollectionAssert.AreEqual(payload, InflateChunked(dotnetRaw, -MAX_WBITS));
            }
        }
    }
}

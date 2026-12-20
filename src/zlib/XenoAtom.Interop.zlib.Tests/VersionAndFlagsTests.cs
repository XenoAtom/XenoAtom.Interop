// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.zlib;

[TestClass]
public class VersionAndFlagsTests
{
    internal static bool IsZlibVersionAtLeast(int major, int minor, int revision = 0)
    {
        var ver = zlibVersion();
        var parts = ver.Split('.');
        int vMajor = parts.Length > 0 && int.TryParse(parts[0], out var a) ? a : 0;
        int vMinor = parts.Length > 1 && int.TryParse(parts[1], out var b) ? b : 0;
        int vRev = parts.Length > 2 && int.TryParse(parts[2], out var c) ? c : 0;

        if (vMajor != major) return vMajor > major;
        if (vMinor != minor) return vMinor > minor;
        return vRev >= revision;
    }

    [TestMethod]
    public unsafe void TestZlibVersion()
    {
        var version = zlibVersion();
        Assert.IsFalse(string.IsNullOrWhiteSpace(version));

        var rawVersionPtr = zlibVersion_();
        Assert.IsTrue(rawVersionPtr != null);
        var rawVersion = Marshal.PtrToStringUTF8((nint)rawVersionPtr);
        Assert.AreEqual(version, rawVersion);

        if (TestPlatform.IsAlpineTestEnvironment)
        {
            Assert.AreEqual("1.4", version, "Alpine 3.25 system libz.so.1 should report version 1.4.");
        }
        else
        {
            StringAssert.StartsWith(version, "1.");
        }

        // Verify compile-time header constants generated from Alpine 3.25 zlib 1.4 headers.
        string headerVersion = ZLIB_VERSION;
        int major = ZLIB_VER_MAJOR;
        int minor = ZLIB_VER_MINOR;
        int vernum = ZLIB_VERNUM;
        int maxWbits = MAX_WBITS;
        Assert.AreEqual("1.4", headerVersion);
        Assert.AreEqual(1, major);
        Assert.AreEqual(4, minor);
        Assert.AreEqual(0x1400, vernum);
        Assert.AreEqual(15, maxWbits);
    }

    [TestMethod]
    public unsafe void TestZlibCompileFlagsAndAbiLayout()
    {
        uint flags = zlibCompileFlags();

        static int DecodeBitSize(uint code) => code switch
        {
            0 => 2,
            1 => 4,
            2 => 8,
            _ => -1,
        };

        int uIntSize = DecodeBitSize(flags & 0x3u);
        int uLongSize = DecodeBitSize((flags >> 2) & 0x3u);
        int voidpfSize = DecodeBitSize((flags >> 4) & 0x3u);
        int zOffTSize = DecodeBitSize((flags >> 6) & 0x3u);

        Assert.AreEqual(sizeof(uint), uIntSize, "sizeof(uInt) mismatch.");
        Assert.AreEqual(sizeof(CULong), uLongSize, "sizeof(uLong) must match sizeof(CULong).");
        Assert.AreEqual(sizeof(nint), voidpfSize, "sizeof(voidpf) must match pointer size.");
        Assert.AreEqual(sizeof(CLong), zOffTSize, "sizeof(z_off_t) must match sizeof(CLong).");

        // Verify expected LP64 vs LLP64 sizes explicitly.
        if (OperatingSystem.IsWindows())
        {
            Assert.AreEqual(4, sizeof(CULong));
            Assert.AreEqual(4, sizeof(CLong));
            if (Environment.Is64BitProcess)
            {
                Assert.AreEqual(88, sizeof(z_stream));
            }
        }
        else if (OperatingSystem.IsLinux() && Environment.Is64BitProcess)
        {
            Assert.AreEqual(8, sizeof(CULong));
            Assert.AreEqual(8, sizeof(CLong));
            Assert.AreEqual(112, sizeof(z_stream));
        }

        // Bits 28..31 are reserved by zlib and must be zero.
        Assert.AreEqual(0u, flags & 0xF000_0000u);
    }

    [TestMethod]
    public unsafe void TestInitVersionAndStructSizeValidation()
    {
        var window = new byte[1 << MAX_WBITS];
        fixed (byte* windowPtr = window)
        {
            z_stream strm = default;
            Assert.AreEqual(Z_VERSION_ERROR, deflateInit_(ref strm, Z_DEFAULT_COMPRESSION, "0.0.1", sizeof(z_stream)));
            Assert.AreEqual(Z_VERSION_ERROR, deflateInit_(ref strm, Z_DEFAULT_COMPRESSION, "2.0.0", sizeof(z_stream)));
            Assert.AreEqual(Z_VERSION_ERROR, deflateInit_(ref strm, Z_DEFAULT_COMPRESSION, ZLIB_VERSION, sizeof(z_stream) - 1));

            strm = default;
            Assert.AreEqual(Z_VERSION_ERROR, inflateInit_(ref strm, "0.0.1", sizeof(z_stream)));
            Assert.AreEqual(Z_VERSION_ERROR, inflateInit_(ref strm, ZLIB_VERSION, sizeof(z_stream) + 8));

            strm = default;
            Assert.AreEqual(Z_VERSION_ERROR, deflateInit2_(ref strm, Z_DEFAULT_COMPRESSION, (int)Z_DEFLATED, MAX_WBITS, 8, (int)Z_DEFAULT_STRATEGY, "0.0.1", sizeof(z_stream)));
            Assert.AreEqual(Z_VERSION_ERROR, deflateInit2_(ref strm, Z_DEFAULT_COMPRESSION, (int)Z_DEFLATED, MAX_WBITS, 8, (int)Z_DEFAULT_STRATEGY, ZLIB_VERSION, 16));

            strm = default;
            Assert.AreEqual(Z_VERSION_ERROR, inflateInit2_(ref strm, MAX_WBITS, "0.0.1", sizeof(z_stream)));
            Assert.AreEqual(Z_VERSION_ERROR, inflateInit2_(ref strm, MAX_WBITS, ZLIB_VERSION, 16));

            strm = default;
            Assert.AreEqual(Z_VERSION_ERROR, inflateBackInit_(ref strm, MAX_WBITS, windowPtr, "0.0.1", sizeof(z_stream)));
            Assert.AreEqual(Z_VERSION_ERROR, inflateBackInit_(ref strm, MAX_WBITS, windowPtr, ZLIB_VERSION, 16));

            // Test raw byte* version overload as well.
            var versionBytes = Encoding.ASCII.GetBytes(ZLIB_VERSION + "\0");
            fixed (byte* versionPtr = versionBytes)
            {
                strm = default;
                Assert.AreEqual(Z_OK, deflateInit_(ref strm, Z_DEFAULT_COMPRESSION, versionPtr, sizeof(z_stream)));
                Assert.AreEqual(Z_OK, deflateEnd(ref strm));

                strm = default;
                Assert.AreEqual(Z_OK, inflateInit_(ref strm, versionPtr, sizeof(z_stream)));
                Assert.AreEqual(Z_OK, inflateEnd(ref strm));
            }
        }
    }

    [TestMethod]
    public unsafe void TestStreamErrorMessageString()
    {
        var invalidZlibData = new byte[] { 0xFF, 0xFE, 0xFD, 0xFC, 0x00, 0x01, 0x02, 0x03 };
        var output = new byte[64];

        fixed (byte* inPtr = invalidZlibData)
        fixed (byte* outPtr = output)
        {
            z_stream strm = default;
            Assert.AreEqual(Z_OK, inflateInit(ref strm));
            try
            {
                Assert.IsNull(strm.msg_string);

                strm.next_in = inPtr;
                strm.avail_in = (uint)invalidZlibData.Length;
                strm.next_out = outPtr;
                strm.avail_out = (uint)output.Length;

                var ret = inflate(ref strm, Z_FINISH);
                Assert.AreEqual(Z_DATA_ERROR, ret);
                Assert.IsTrue(strm.msg != null);
                Assert.IsFalse(string.IsNullOrWhiteSpace(strm.msg_string));
            }
            finally
            {
                Assert.AreEqual(Z_OK, inflateEnd(ref strm));
            }
        }
    }
}

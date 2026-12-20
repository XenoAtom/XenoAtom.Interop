// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

[TestClass]
public class ReadOnlyMemoryUtf8Tests
{
    [TestMethod]
    public unsafe void NullAndDefaultInstances()
    {
        ReadOnlyMemoryUtf8 def = default;
        Assert.IsTrue(def.IsNull);
        Assert.IsTrue(def.Buffer == null);
        Assert.AreEqual(0, def.Length);
        Assert.IsTrue(def.Bytes.IsEmpty);
        Assert.IsNull(def.ToString());
        Assert.IsTrue((byte*)def == null);

        ReadOnlyMemoryUtf8 fromNullPtr = new((byte*)null);
        Assert.IsTrue(fromNullPtr.IsNull);
        Assert.AreEqual(0, fromNullPtr.Length);
        Assert.IsNull(fromNullPtr.ToString());

        ReadOnlyMemoryUtf8 fromNullPtrAndZero = new((byte*)null, 0);
        Assert.IsTrue(fromNullPtrAndZero.IsNull);
        Assert.AreEqual(0, fromNullPtrAndZero.Length);
        Assert.IsNull(fromNullPtrAndZero.ToString());

        Assert.AreEqual(def, fromNullPtr);
        Assert.AreEqual(def, fromNullPtrAndZero);
        Assert.IsTrue(def == fromNullPtr);
        Assert.IsFalse(def != fromNullPtr);
        Assert.AreEqual(def.GetHashCode(), fromNullPtr.GetHashCode());

        // Invalid pointer/length combinations are rejected at construction
        Assert.ThrowsExactly<ArgumentNullException>(() => _ = new ReadOnlyMemoryUtf8((byte*)null, 5));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = new ReadOnlyMemoryUtf8((byte*)null, -1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
        {
            byte local = (byte)'a';
            _ = new ReadOnlyMemoryUtf8(&local, -1);
        });
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("Hello, World!")]
    [DataRow("café résumé naïve")]
    [DataRow("日本語テスト 中文 한국어")]
    [DataRow("🚀🔥🎉👨‍👩‍👧‍👦")]
    public unsafe void NullTerminatedConstructorComputesExactUtf8Length(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        byte* native = (byte*)NativeMemory.Alloc((nuint)(bytes.Length + 1));
        try
        {
            bytes.CopyTo(new Span<byte>(native, bytes.Length));
            native[bytes.Length] = 0;

            var mem = new ReadOnlyMemoryUtf8(native);
            Assert.IsFalse(mem.IsNull);
            Assert.IsTrue(mem.Buffer == native);
            Assert.IsTrue((byte*)mem == native);
            Assert.AreEqual(bytes.Length, mem.Length);
            Assert.IsTrue(mem.Bytes.SequenceEqual(bytes));
            Assert.AreEqual(text, mem.ToString());

            // Implicit conversions to ReadOnlySpanUtf8 and ReadOnlySpan<byte>
            ReadOnlySpanUtf8 spanUtf8 = mem;
            ReadOnlySpan<byte> byteSpan = mem;
            Assert.AreEqual(bytes.Length, spanUtf8.Length);
            Assert.AreEqual(text, spanUtf8.ToString());
            Assert.IsTrue(byteSpan.SequenceEqual(bytes));
            Assert.AreEqual(mem.GetHashCode(), spanUtf8.GetHashCode());
        }
        finally
        {
            NativeMemory.Free(native);
        }
    }

    [TestMethod]
    public unsafe void EmbeddedNullsAndNonNullTerminatedFixedBuffers()
    {
        // Embedded NUL: 1-arg constructor stops at first NUL, 2-arg preserves full byte length
        byte* buf = (byte*)NativeMemory.Alloc(8);
        try
        {
            "abc\0def\0"u8.CopyTo(new Span<byte>(buf, 8));

            var cstr = new ReadOnlyMemoryUtf8(buf);
            Assert.AreEqual(3, cstr.Length);
            Assert.AreEqual("abc", cstr.ToString());

            var full = new ReadOnlyMemoryUtf8(buf, 7);
            Assert.AreEqual(7, full.Length);
            Assert.AreEqual("abc\0def", full.ToString());

            Assert.IsFalse(cstr.Equals(full));
            Assert.IsTrue(cstr != full);
        }
        finally
        {
            NativeMemory.Free(buf);
        }

        // FixedArray8<byte> completely filled with NO NUL terminator
        var fixedBuf = new FixedArray8<byte>();
        "12345678"u8.CopyTo(fixedBuf);
        var fixedMem = new ReadOnlyMemoryUtf8(&fixedBuf[0], 8);
        Assert.IsFalse(fixedMem.IsNull);
        Assert.AreEqual(8, fixedMem.Length);
        Assert.AreEqual("12345678", fixedMem.ToString());
    }

    [TestMethod]
    public unsafe void ImplicitConversionFromUtf8LiteralAndSlicing()
    {
        ReadOnlyMemoryUtf8 mem = "alpha:日本語:omega"u8;
        Assert.IsFalse(mem.IsNull);
        Assert.AreEqual(Encoding.UTF8.GetByteCount("alpha:日本語:omega"), mem.Length);
        Assert.AreEqual("alpha:日本語:omega", mem.ToString());

        // Sub-view over "日本語" (starts at byte 6, 9 bytes long)
        var sub = new ReadOnlyMemoryUtf8(mem.Buffer + 6, 9);
        Assert.AreEqual("日本語", sub.ToString());
        Assert.IsTrue(sub == (ReadOnlyMemoryUtf8)"日本語"u8);
        Assert.AreEqual(sub.GetHashCode(), ((ReadOnlyMemoryUtf8)"日本語"u8).GetHashCode());

        // Empty literal vs Empty span
        ReadOnlyMemoryUtf8 emptyLit = ""u8;
        Assert.IsFalse(emptyLit.IsNull);
        Assert.AreEqual(0, emptyLit.Length);
        Assert.AreEqual(string.Empty, emptyLit.ToString());

        ReadOnlyMemoryUtf8 emptySpan = ReadOnlySpan<byte>.Empty;
        Assert.IsTrue(emptySpan.IsNull);
        Assert.AreEqual(0, emptySpan.Length);
        Assert.IsNull(emptySpan.ToString());

        // Byte-sequence equality & hash contract between null-empty and non-null-empty
        Assert.IsTrue(emptyLit.Equals(emptySpan));
        Assert.IsTrue(emptyLit == emptySpan);
        Assert.AreEqual(emptyLit.GetHashCode(), emptySpan.GetHashCode());
    }

    [TestMethod]
    public unsafe void EqualityObjectEqualsHashCodeAndDictionaryUsage()
    {
        byte[] aBytes = Encoding.UTF8.GetBytes("key-café-🚀");
        byte[] bBytes = Encoding.UTF8.GetBytes("key-café-🚀");
        byte[] cBytes = Encoding.UTF8.GetBytes("key-other");
        byte[] sameLenA = "abcd"u8.ToArray();
        byte[] sameLenB = "abce"u8.ToArray();
        byte[] invalidA = [0x80];
        byte[] invalidB = [0xFF];

        fixed (byte* pA = aBytes)
        fixed (byte* pB = bBytes)
        fixed (byte* pC = cBytes)
        fixed (byte* pSameA = sameLenA)
        fixed (byte* pSameB = sameLenB)
        fixed (byte* pInvA = invalidA)
        fixed (byte* pInvB = invalidB)
        {
            var mA = new ReadOnlyMemoryUtf8(pA, aBytes.Length);
            var mB = new ReadOnlyMemoryUtf8(pB, bBytes.Length);
            var mC = new ReadOnlyMemoryUtf8(pC, cBytes.Length);
            var mSameA = new ReadOnlyMemoryUtf8(pSameA, sameLenA.Length);
            var mSameB = new ReadOnlyMemoryUtf8(pSameB, sameLenB.Length);
            var mInvA = new ReadOnlyMemoryUtf8(pInvA, invalidA.Length);
            var mInvB = new ReadOnlyMemoryUtf8(pInvB, invalidB.Length);

            Assert.IsTrue(mA.Equals(mB));
            Assert.IsTrue(mA.Equals((object)mB));
            Assert.IsTrue(mA == mB);
            Assert.IsFalse(mA != mB);
            Assert.AreEqual(mA.GetHashCode(), mB.GetHashCode());

            Assert.IsFalse(mA.Equals(mC));
            Assert.IsFalse(mA.Equals((object)mC));
            Assert.IsFalse(mA == mC);
            Assert.IsTrue(mA != mC);

            // Same-length unequal keys
            Assert.IsFalse(mSameA.Equals(mSameB));
            Assert.IsTrue(mSameA != mSameB);

            // Distinct invalid UTF-8 bytes decode to identical replacement text "\uFFFD"
            // yet compare unequal and stay distinct keys in collections.
            Assert.AreEqual("\uFFFD", mInvA.ToString());
            Assert.AreEqual("\uFFFD", mInvB.ToString());
            Assert.IsFalse(mInvA.Equals(mInvB));
            Assert.IsTrue(mInvA != mInvB);

            Assert.IsFalse(mA.Equals(null));
            Assert.IsFalse(mA.Equals("key-café-🚀"));
            Assert.IsFalse(mA.Equals(42));

            // Use as Dictionary and HashSet keys across distinct backing buffers
            var dict = new Dictionary<ReadOnlyMemoryUtf8, int>
            {
                [mA] = 100,
                [mC] = 200,
                [mSameA] = 300,
                [mSameB] = 400,
                [mInvA] = 500,
                [mInvB] = 600,
            };

            Assert.IsTrue(dict.TryGetValue(mB, out int found));
            Assert.AreEqual(100, found);
            Assert.AreEqual(200, dict[mC]);
            Assert.AreEqual(300, dict[mSameA]);
            Assert.AreEqual(400, dict[mSameB]);
            Assert.AreEqual(500, dict[mInvA]);
            Assert.AreEqual(600, dict[mInvB]);

            ReadOnlyMemoryUtf8 literalKey = "key-café-🚀"u8;
            Assert.IsTrue(dict.ContainsKey(literalKey));
            Assert.AreEqual(100, dict[literalKey]);

            var set = new HashSet<ReadOnlyMemoryUtf8> { mA, mB, literalKey, mC, mSameA, mSameB, mInvA, mInvB };
            Assert.AreEqual(6, set.Count);
        }
    }
}

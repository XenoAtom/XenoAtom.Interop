// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop.Tests;

[TestClass]
public class ReadOnlySpanUtf8Tests
{
    [TestMethod]
    [DataRow("Hello, World!")]
    [DataRow("0123456789 !@#$%^&*()_+-=[]{}|;':\",./<>?")]
    [DataRow("café résumé naïve über Straße")]
    [DataRow("Αλφαβητικός Привет мир")]
    [DataRow("日本語テスト 中文测试 한국어 테스트")]
    [DataRow("🚀🔥🎉𝄞👨‍👩‍👧‍👦")]
    [DataRow("Mix: ASCII + café + 日本語 + 🚀")]
    public void Utf8EncodingRoundTripAndByteLengths(string text)
    {
        byte[] utf8Bytes = Encoding.UTF8.GetBytes(text);
        ReadOnlySpanUtf8 span = new(utf8Bytes);

        Assert.AreEqual(utf8Bytes.Length, span.Length);
        Assert.IsTrue(span.Bytes.SequenceEqual(utf8Bytes));
        Assert.AreEqual(text, span.ToString());

        // Implicit conversions both directions
        ReadOnlySpanUtf8 fromImplicit = (ReadOnlySpan<byte>)utf8Bytes;
        ReadOnlySpan<byte> backToSpan = fromImplicit;
        Assert.IsTrue(backToSpan.SequenceEqual(utf8Bytes));
        Assert.IsTrue(span == fromImplicit);
        Assert.IsFalse(span != fromImplicit);
        Assert.AreEqual(span.GetHashCode(), fromImplicit.GetHashCode());
    }

    [TestMethod]
    public unsafe void Utf8StringLiteralsAreNullTerminatedAndPointerMatches()
    {
        ReadOnlySpanUtf8 ascii = "Hello, XenoAtom!"u8;
        Assert.AreEqual(16, ascii.Length);
        Assert.AreEqual("Hello, XenoAtom!", ascii.ToString());
        byte* asciiPtr = (byte*)ascii;
        Assert.IsTrue(asciiPtr != null);
        Assert.AreEqual((byte)'H', asciiPtr[0]);
        Assert.AreEqual((byte)'!', asciiPtr[15]);
        Assert.AreEqual((byte)0, asciiPtr[16]);

        ReadOnlySpanUtf8 multiByte = "café日本語🚀"u8;
        int expectedBytes = Encoding.UTF8.GetByteCount("café日本語🚀");
        Assert.AreEqual(expectedBytes, multiByte.Length);
        Assert.AreEqual("café日本語🚀", multiByte.ToString());
        byte* multiPtr = (byte*)multiByte;
        Assert.IsTrue(multiPtr != null);
        Assert.AreEqual((byte)0, multiPtr[expectedBytes]);
    }

    [TestMethod]
    public unsafe void EmptyAndDefaultSpansDistinguishNullRefFromEmptyString()
    {
        ReadOnlySpanUtf8 defaultSpan = default;
        Assert.AreEqual(0, defaultSpan.Length);
        Assert.IsTrue(defaultSpan.Bytes.IsEmpty);
        Assert.IsNull(defaultSpan.ToString());
        Assert.IsTrue((byte*)defaultSpan == null);

        ReadOnlySpanUtf8 emptySpan = new(ReadOnlySpan<byte>.Empty);
        Assert.AreEqual(0, emptySpan.Length);
        Assert.IsNull(emptySpan.ToString());
        Assert.IsTrue((byte*)emptySpan == null);

        ReadOnlySpanUtf8 emptyLiteral = ""u8;
        Assert.AreEqual(0, emptyLiteral.Length);
        Assert.IsTrue(emptyLiteral.Bytes.IsEmpty);
        Assert.AreEqual(string.Empty, emptyLiteral.ToString());
        byte* emptyLiteralPtr = (byte*)emptyLiteral;
        Assert.IsTrue(emptyLiteralPtr != null);
        Assert.AreEqual((byte)0, *emptyLiteralPtr);

        ReadOnlySpanUtf8 emptyArray = new(Array.Empty<byte>());
        Assert.AreEqual(0, emptyArray.Length);
        Assert.AreEqual(string.Empty, emptyArray.ToString());

        // Empty slice of non-null literal preserves non-null reference
        ReadOnlySpanUtf8 emptySlice = "abc"u8.Slice(1, 0);
        Assert.AreEqual(0, emptySlice.Length);
        Assert.AreEqual(string.Empty, emptySlice.ToString());

        // Byte-sequence equality treats all zero-length spans as equal with matching hash codes
        Assert.IsTrue(defaultSpan == emptySpan);
        Assert.IsTrue(defaultSpan == emptyLiteral);
        Assert.IsTrue(emptyLiteral == emptyArray);
        Assert.IsFalse(defaultSpan != emptyLiteral);
        Assert.AreEqual(defaultSpan.GetHashCode(), emptyLiteral.GetHashCode());
        Assert.AreEqual(emptySpan.GetHashCode(), emptyArray.GetHashCode());
    }

    [TestMethod]
    public unsafe void EmbeddedNullsVsNullTerminatedNativeBuffers()
    {
        ReadOnlySpanUtf8 embedded = "abc\0def"u8;
        Assert.AreEqual(7, embedded.Length);
        Assert.AreEqual((byte)0, embedded.Bytes[3]);
        Assert.AreEqual("abc\0def", embedded.ToString());
        Assert.AreEqual(7, embedded.ToString()!.Length);

        ReadOnlySpanUtf8 prefix = "abc"u8;
        Assert.IsFalse(embedded == prefix);
        Assert.IsTrue(embedded != prefix);

        // Native buffer with embedded NUL
        byte* nativeBuf = (byte*)NativeMemory.Alloc(8);
        try
        {
            "abc\0def\0"u8.CopyTo(new Span<byte>(nativeBuf, 8));

            ReadOnlySpanUtf8 fromNullTerminated = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(nativeBuf);
            Assert.AreEqual(3, fromNullTerminated.Length);
            Assert.AreEqual("abc", fromNullTerminated.ToString());
            Assert.IsTrue(fromNullTerminated == prefix);

            ReadOnlySpanUtf8 fromFullLength = new(new ReadOnlySpan<byte>(nativeBuf, 7));
            Assert.AreEqual(7, fromFullLength.Length);
            Assert.AreEqual("abc\0def", fromFullLength.ToString());
            Assert.IsTrue(fromFullLength == embedded);
            Assert.IsTrue((byte*)fromFullLength == nativeBuf);
        }
        finally
        {
            NativeMemory.Free(nativeBuf);
        }
    }

    [TestMethod]
    public unsafe void EqualityInequalityAndHashCodeConsistencyAcrossMemorySources()
    {
        const string text = "Consistent-UTF8-日本語-🚀";
        byte[] heapBytes = Encoding.UTF8.GetBytes(text);
        Span<byte> stackBytes = stackalloc byte[heapBytes.Length];
        heapBytes.CopyTo(stackBytes);

        byte* nativeBytes = (byte*)NativeMemory.Alloc((nuint)heapBytes.Length);
        try
        {
            heapBytes.CopyTo(new Span<byte>(nativeBytes, heapBytes.Length));

            ReadOnlySpanUtf8 fromLiteral = "Consistent-UTF8-日本語-🚀"u8;
            ReadOnlySpanUtf8 fromHeap = heapBytes;
            ReadOnlySpanUtf8 fromStack = stackBytes;
            ReadOnlySpanUtf8 fromNative = new(new ReadOnlySpan<byte>(nativeBytes, heapBytes.Length));

            Assert.IsTrue(fromLiteral == fromHeap);
            Assert.IsTrue(fromHeap == fromStack);
            Assert.IsTrue(fromStack == fromNative);
            Assert.IsTrue(fromLiteral == fromNative);
            Assert.IsFalse(fromLiteral != fromNative);

            int hash = fromLiteral.GetHashCode();
            Assert.AreEqual(hash, fromHeap.GetHashCode());
            Assert.AreEqual(hash, fromStack.GetHashCode());
            Assert.AreEqual(hash, fromNative.GetHashCode());

            // Matches ReadOnlyMemoryUtf8.GetHashCode()
            ReadOnlyMemoryUtf8 memory = new(nativeBytes, heapBytes.Length);
            Assert.AreEqual(hash, memory.GetHashCode());

            // Differences
            ReadOnlySpanUtf8 differentCase = "consistent-UTF8-日本語-🚀"u8;
            ReadOnlySpanUtf8 shorter = fromLiteral.Bytes[..^1];
            Assert.IsTrue(fromLiteral != differentCase);
            Assert.IsFalse(fromLiteral == differentCase);
            Assert.IsTrue(fromLiteral != shorter);
            Assert.IsFalse(fromLiteral == shorter);
        }
        finally
        {
            NativeMemory.Free(nativeBytes);
        }
    }

    [TestMethod]
    public void EqualsWithObjectIsNotSupported()
    {
        // Same behavior as ReadOnlySpan<T>: a ref struct can't be boxed, so there is no object to compare with
#pragma warning disable CS0618 // Type or member is obsolete
        Assert.ThrowsExactly<NotSupportedException>(() => ((ReadOnlySpanUtf8)"abc"u8).Equals(null));
        Assert.ThrowsExactly<NotSupportedException>(() => ((ReadOnlySpanUtf8)"abc"u8).Equals("abc"));
#pragma warning restore CS0618
    }

    [TestMethod]
    public unsafe void SlicingIndexingAndPinnedPointerAddress()
    {
        byte[] raw = Encoding.UTF8.GetBytes("prefix:café:suffix");
        fixed (byte* pinned = raw)
        {
            ReadOnlySpanUtf8 full = raw;
            Assert.IsTrue((byte*)full == pinned);
            Assert.AreEqual((byte)'p', full.Bytes[0]);
            Assert.AreEqual((byte)'x', full.Bytes[^1]);

            // Slice "café" (starts at byte 7, length 5 bytes: 'c','a','f',0xC3,0xA9)
            ReadOnlySpanUtf8 middle = full.Bytes.Slice(7, 5);
            Assert.AreEqual(5, middle.Length);
            Assert.AreEqual("café", middle.ToString());
            Assert.IsTrue((byte*)middle == pinned + 7);
            Assert.IsTrue(middle == (ReadOnlySpanUtf8)"café"u8);

            // Slice "suffix" (starts at byte 13, length 6)
            ReadOnlySpanUtf8 tail = full.Bytes[13..];
            Assert.AreEqual("suffix", tail.ToString());
            Assert.IsTrue((byte*)tail == pinned + 13);
        }

        // A sliced view of a NUL-terminated literal is NOT NUL-terminated at Length
        ReadOnlySpanUtf8 litFull = "abcdef"u8;
        ReadOnlySpanUtf8 litSlice = litFull.Bytes.Slice(0, 3);
        Assert.AreEqual(3, litSlice.Length);
        Assert.AreEqual("abc", litSlice.ToString());
        Assert.AreEqual((byte)'d', ((byte*)litSlice)[litSlice.Length]);
    }

    [TestMethod]
    public void InvalidUtf8BytesDecodeWithReplacementCharacter()
    {
        // Lone continuation byte, invalid 0xFF, and truncated 3-byte sequence (0xE2 0x82)
        byte[] invalid = [(byte)'A', 0x80, (byte)'B', 0xFF, (byte)'C', 0xE2, 0x82];
        ReadOnlySpanUtf8 span = invalid;

        Assert.AreEqual(invalid.Length, span.Length);
        Assert.IsTrue(span.Bytes.SequenceEqual(invalid));

        string? decoded = span.ToString();
        Assert.IsNotNull(decoded);
        Assert.AreEqual("A\uFFFDB\uFFFDC\uFFFD", decoded);

        // Equality compares raw bytes even for invalid UTF-8 sequences
        byte[] otherInvalid = [(byte)'A', 0x81, (byte)'B', 0xFF, (byte)'C', 0xE2, 0x82];
        Assert.IsTrue(span != new ReadOnlySpanUtf8(otherInvalid));
    }
}

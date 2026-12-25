// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;

namespace XenoAtom.Interop.Tests;

[TestClass]
public partial class Utf8CustomMarshallerTests
{
    private const string NativeCLib = "xenoatom_test_libc";

    [ModuleInitializer]
    internal static void RegisterNativeCLibResolver()
    {
        NativeLibrary.SetDllImportResolver(typeof(Utf8CustomMarshallerTests).Assembly, ResolveNativeCLib);
    }

    private static nint ResolveNativeCLib(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, NativeCLib, StringComparison.Ordinal))
        {
            return nint.Zero;
        }

        if (OperatingSystem.IsWindows())
        {
            if (NativeLibrary.TryLoad("ucrtbase.dll", assembly, searchPath, out var handle))
            {
                return handle;
            }
            if (NativeLibrary.TryLoad("msvcrt.dll", assembly, searchPath, out handle))
            {
                return handle;
            }
        }
        else if (OperatingSystem.IsLinux())
        {
            string[] candidates = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => ["libc.musl-x86_64.so.1", "/lib/ld-musl-x86_64.so.1", "libc.so.6"],
                Architecture.Arm64 => ["libc.musl-aarch64.so.1", "/lib/ld-musl-aarch64.so.1", "libc.so.6"],
                _ => ["libc.so.6", "libc"],
            };

            foreach (var candidate in candidates)
            {
                if (NativeLibrary.TryLoad(candidate, assembly, searchPath, out var handle))
                {
                    return handle;
                }
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            if (NativeLibrary.TryLoad("libSystem.B.dylib", assembly, searchPath, out var handle))
            {
                return handle;
            }
        }

        return nint.Zero;
    }

    [LibraryImport(NativeCLib, EntryPoint = "strlen")]
    private static partial nuint NativeStrLen(
        [MarshalUsing(typeof(Utf8CustomMarshaller))] ReadOnlySpan<char> str);

    [LibraryImport(NativeCLib, EntryPoint = "strlen")]
    private static partial nuint NativeStrLenString(
        [MarshalUsing(typeof(Utf8CustomMarshaller))] string str);

    [LibraryImport(NativeCLib, EntryPoint = "strcmp")]
    private static partial int NativeStrCmp(
        [MarshalUsing(typeof(Utf8CustomMarshaller))] ReadOnlySpan<char> left,
        [MarshalUsing(typeof(Utf8CustomMarshaller))] ReadOnlySpan<char> right);

    [LibraryImport(NativeCLib, EntryPoint = "strcmp")]
    private static partial int NativeStrCmpString(
        [MarshalUsing(typeof(Utf8CustomMarshaller))] string left,
        [MarshalUsing(typeof(Utf8CustomMarshaller))] string right);

    [LibraryImport(NativeCLib, EntryPoint = "strstr")]
    [return: MarshalUsing(typeof(Utf8CustomMarshaller))]
    private static partial string? NativeStrStr(
        [MarshalUsing(typeof(Utf8CustomMarshaller))] ReadOnlySpan<char> haystack,
        [MarshalUsing(typeof(Utf8CustomMarshaller))] ReadOnlySpan<char> needle);

    [TestMethod]
    public unsafe void ConvertToUnmanagedAndManagedNullAndEmpty()
    {
        Assert.IsTrue(Utf8CustomMarshaller.ConvertToUnmanaged(null) == null);
        Assert.IsNull(Utf8CustomMarshaller.ConvertToManaged(null));
        Assert.IsNull(Utf8CustomMarshaller.ConvertToManaged(null, 0));
        Assert.IsNull(Utf8CustomMarshaller.ConvertToManaged(null, 64));

        // Safe no-ops on null pointer and borrowed literal pointer (Free is for borrowed C return values)
        Utf8CustomMarshaller.Free(null);
        Utf8CustomMarshaller.UserFree(null);
        Utf8CustomMarshaller.Free((byte*)(ReadOnlySpanUtf8)"borrowed-literal"u8);

        byte* emptyPtr = Utf8CustomMarshaller.ConvertToUnmanaged(string.Empty);
        try
        {
            Assert.IsTrue(emptyPtr != null);
            Assert.AreEqual((byte)0, emptyPtr[0]);
            Assert.AreEqual(string.Empty, Utf8CustomMarshaller.ConvertToManaged(emptyPtr));
            Assert.AreEqual(string.Empty, Utf8CustomMarshaller.ConvertToManaged(emptyPtr, 1));
            Assert.AreEqual(string.Empty, Utf8CustomMarshaller.ConvertToManaged(emptyPtr, 0));
        }
        finally
        {
            Utf8CustomMarshaller.UserFree(emptyPtr);
        }
    }

    [TestMethod]
    [DataRow("Hello, World!")]
    [DataRow("café résumé naïve über Straße")]
    [DataRow("日本語テスト 中文测试 한국어")]
    [DataRow("🚀🔥🎉𝄞👨‍👩‍👧‍👦")]
    [DataRow("Mixed: ASCII + é + 漢字 + 🚀")]
    public unsafe void ConvertToUnmanagedAndConvertToManagedRoundTrip(string text)
    {
        byte[] expectedBytes = Encoding.UTF8.GetBytes(text);
        byte* unmanaged = Utf8CustomMarshaller.ConvertToUnmanaged(text);
        try
        {
            Assert.IsTrue(unmanaged != null);
            Assert.IsTrue(new ReadOnlySpan<byte>(unmanaged, expectedBytes.Length).SequenceEqual(expectedBytes));
            Assert.AreEqual((byte)0, unmanaged[expectedBytes.Length]);

            Assert.AreEqual(text, Utf8CustomMarshaller.ConvertToManaged(unmanaged));
            Assert.AreEqual(text, Utf8CustomMarshaller.ConvertToManaged(unmanaged, expectedBytes.Length));
            Assert.AreEqual(text, Utf8CustomMarshaller.ConvertToManaged(unmanaged, expectedBytes.Length + 1));
        }
        finally
        {
            Utf8CustomMarshaller.UserFree(unmanaged);
        }
    }

    [TestMethod]
    public unsafe void ConvertToUnmanagedLargeStringAndEmbeddedNull()
    {
        // Large string (> 10 KB)
        var sb = new StringBuilder();
        for (int i = 0; i < 400; i++)
        {
            sb.Append("Line-").Append(i).Append("-café-日本語-🚀\n");
        }
        string large = sb.ToString();
        int expectedByteCount = Encoding.UTF8.GetByteCount(large);
        Assert.IsTrue(expectedByteCount > 10_000);

        byte* largePtr = Utf8CustomMarshaller.ConvertToUnmanaged(large);
        try
        {
            Assert.IsTrue(largePtr != null);
            Assert.AreEqual((byte)0, largePtr[expectedByteCount]);
            Assert.AreEqual(large, Utf8CustomMarshaller.ConvertToManaged(largePtr));
        }
        finally
        {
            Utf8CustomMarshaller.UserFree(largePtr);
        }

        // Embedded NUL
        byte* embeddedPtr = Utf8CustomMarshaller.ConvertToUnmanaged("abc\0def");
        try
        {
            Assert.IsTrue(embeddedPtr != null);
            Assert.AreEqual((byte)'a', embeddedPtr[0]);
            Assert.AreEqual((byte)0, embeddedPtr[3]);
            Assert.AreEqual((byte)'d', embeddedPtr[4]);
            Assert.AreEqual((byte)0, embeddedPtr[7]);

            // C-string ConvertToManaged stops at first NUL
            Assert.AreEqual("abc", Utf8CustomMarshaller.ConvertToManaged(embeddedPtr));
            Assert.AreEqual("abc", Utf8CustomMarshaller.ConvertToManaged(embeddedPtr, 7));
        }
        finally
        {
            Utf8CustomMarshaller.UserFree(embeddedPtr);
        }
    }

    [TestMethod]
    public unsafe void ConvertToManagedWithMaxLengthStopsAtNullOrLimit()
    {
        // Fixed non-NUL-terminated buffer followed by sentinel bytes
        var buffer = new FixedArray16<byte>();
        ((Span<byte>)buffer).Fill((byte)'X');
        "hello"u8.CopyTo(buffer);
        buffer[5] = 0;
        buffer[6] = (byte)'Z';

        // Stops at NUL before maxLength
        Assert.AreEqual("hello", Utf8CustomMarshaller.ConvertToManaged(&buffer[0], 16));
        Assert.AreEqual("hello", Utf8CustomMarshaller.ConvertToManaged(&buffer[0], 6));
        // Stops at maxLength before NUL
        Assert.AreEqual("hel", Utf8CustomMarshaller.ConvertToManaged(&buffer[0], 3));
        // Zero maxLength
        Assert.AreEqual(string.Empty, Utf8CustomMarshaller.ConvertToManaged(&buffer[0], 0));
        // Leading NUL
        Assert.AreEqual(string.Empty, Utf8CustomMarshaller.ConvertToManaged(&buffer[5], 10));

        // Completely full fixed buffer with NO NUL byte
        var full = new FixedArray16<byte>();
        "0123456789ABCDEF"u8.CopyTo(full);
        Assert.AreEqual("0123456789ABCDEF", Utf8CustomMarshaller.ConvertToManaged(&full[0], 16));

        // Multi-byte UTF-8 without NUL terminator ("日本語" = 9 bytes)
        var cjk = new FixedArray9<byte>();
        "日本語"u8.CopyTo(cjk);
        Assert.AreEqual("日本語", Utf8CustomMarshaller.ConvertToManaged(&cjk[0], 9));

        // maxLength truncating valid multi-byte UTF-8 sequences midway (2-byte, 3-byte, 4-byte)
        var accented = new FixedArray2<byte>();
        "é"u8.CopyTo(accented); // C3 A9
        Assert.AreEqual("\uFFFD", Utf8CustomMarshaller.ConvertToManaged(&accented[0], 1));

        Assert.AreEqual("\uFFFD", Utf8CustomMarshaller.ConvertToManaged(&cjk[0], 1));
        Assert.AreEqual("\uFFFD", Utf8CustomMarshaller.ConvertToManaged(&cjk[0], 2));
        Assert.AreEqual("日\uFFFD", Utf8CustomMarshaller.ConvertToManaged(&cjk[0], 4));

        var emoji = new FixedArray4<byte>();
        "🚀"u8.CopyTo(emoji); // F0 9F 9A 80
        Assert.AreEqual("\uFFFD", Utf8CustomMarshaller.ConvertToManaged(&emoji[0], 1));
        Assert.AreEqual("\uFFFD", Utf8CustomMarshaller.ConvertToManaged(&emoji[0], 2));
        Assert.AreEqual("\uFFFD", Utf8CustomMarshaller.ConvertToManaged(&emoji[0], 3));
        Assert.AreEqual("🚀", Utf8CustomMarshaller.ConvertToManaged(&emoji[0], 4));

        // Negative maxLength throws
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
        {
            byte local = 0;
            _ = Utf8CustomMarshaller.ConvertToManaged(&local, -1);
        });
    }

    [TestMethod]
    public unsafe void RelaxedUtf8HandlesInvalidBytesAndUnpairedSurrogates()
    {
        // Invalid UTF-8 bytes decode with U+FFFD replacement without throwing
        byte* invalidUtf8 = stackalloc byte[] { (byte)'A', 0xFF, (byte)'B', 0x80, (byte)'C', 0xE2, 0x82, 0x00 };
        Assert.AreEqual("A\uFFFDB\uFFFDC\uFFFD", Utf8CustomMarshaller.ConvertToManaged(invalidUtf8));
        Assert.AreEqual("A\uFFFDB\uFFFDC\uFFFD", Utf8CustomMarshaller.ConvertToManaged(invalidUtf8, 7));

        // Unpaired high and low UTF-16 surrogates encode cleanly to exact UTF-8 U+FFFD (EF BF BD) without throwing
        string unpaired = "a\uD800b\uDC00c";
        byte[] expectedReplacementUtf8 = [(byte)'a', 0xEF, 0xBF, 0xBD, (byte)'b', 0xEF, 0xBF, 0xBD, (byte)'c'];
        byte* ptr = Utf8CustomMarshaller.ConvertToUnmanaged(unpaired);
        try
        {
            Assert.IsTrue(ptr != null);
            Assert.IsTrue(new ReadOnlySpan<byte>(ptr, expectedReplacementUtf8.Length).SequenceEqual(expectedReplacementUtf8));
            Assert.AreEqual((byte)0, ptr[expectedReplacementUtf8.Length]);
            Assert.AreEqual("a\uFFFDb\uFFFDc", Utf8CustomMarshaller.ConvertToManaged(ptr));
        }
        finally
        {
            Utf8CustomMarshaller.UserFree(ptr);
        }

        // Same through ManagedToUnmanagedIn
        Span<byte> stackBuf = stackalloc byte[Utf8CustomMarshaller.ManagedToUnmanagedIn.BufferSize];
        stackBuf.Fill(0xEE);
        scoped var marshaller = new Utf8CustomMarshaller.ManagedToUnmanagedIn();
        try
        {
            marshaller.FromManaged(unpaired, stackBuf);
            Assert.AreEqual(9, marshaller.Length); // 3 ASCII + 2 * 3-byte U+FFFD
            Assert.IsTrue(new ReadOnlySpan<byte>(marshaller.ToUnmanaged(), expectedReplacementUtf8.Length).SequenceEqual(expectedReplacementUtf8));
            Assert.AreEqual((byte)0, marshaller.ToUnmanaged()[9]);
            Assert.AreEqual("a\uFFFDb\uFFFDc", Utf8CustomMarshaller.ConvertToManaged(marshaller.ToUnmanaged()));
        }
        finally
        {
            marshaller.Free();
        }
    }

    [TestMethod]
    public unsafe void ManagedToUnmanagedInNullAndEmptyHandling()
    {
        Assert.AreEqual(256, Utf8CustomMarshaller.ManagedToUnmanagedIn.BufferSize);

        Span<byte> stackBuf = stackalloc byte[Utf8CustomMarshaller.ManagedToUnmanagedIn.BufferSize];
        byte* stackPtr = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(stackBuf));

        // (string?)null -> null pointer
        {
            string? nullString = null;
            scoped var m = new Utf8CustomMarshaller.ManagedToUnmanagedIn();
            try
            {
                m.FromManaged(nullString, stackBuf);
                Assert.IsTrue(m.ToUnmanaged() == null);
                Assert.AreEqual(0, m.Length);
            }
            finally
            {
                m.Free();
            }
        }

        // ReadOnlySpan<char>.Empty (null ref) -> null pointer
        {
            scoped var m = new Utf8CustomMarshaller.ManagedToUnmanagedIn();
            try
            {
                m.FromManaged(ReadOnlySpan<char>.Empty, stackBuf);
                Assert.IsTrue(m.ToUnmanaged() == null);
                Assert.AreEqual(0, m.Length);
            }
            finally
            {
                m.Free();
            }
        }

        // "" (empty string, non-null ref) -> non-null NUL-terminated buffer on stack
        {
            scoped var m = new Utf8CustomMarshaller.ManagedToUnmanagedIn();
            try
            {
                m.FromManaged(string.Empty, stackBuf);
                Assert.IsTrue(m.ToUnmanaged() == stackPtr);
                Assert.AreEqual(0, m.Length);
                Assert.AreEqual((byte)0, m.ToUnmanaged()[0]);
            }
            finally
            {
                m.Free();
            }
        }

        // "" with 0-byte buffer -> heap-allocates 1 byte for NUL terminator and frees cleanly
        {
            var m = new Utf8CustomMarshaller.ManagedToUnmanagedIn();
            try
            {
                m.FromManaged(string.Empty, Span<byte>.Empty);
                Assert.IsTrue(m.ToUnmanaged() != null);
                Assert.AreEqual(0, m.Length);
                Assert.AreEqual((byte)0, m.ToUnmanaged()[0]);
            }
            finally
            {
                m.Free();
            }
        }
    }

    [TestMethod]
    [DataRow(0, 0, true)]
    [DataRow(0, 1, false)]
    [DataRow(5, 256, false)]
    [DataRow(255, 256, false)]
    [DataRow(256, 256, true)]
    [DataRow(1000, 256, true)]
    public unsafe void ManagedToUnmanagedInFromUtf8AddsTheTerminator(int length, int bufferSize, bool expectHeapAlloc)
    {
        // The byte after the text must not be read
        var text = new byte[length + 1];
        text.AsSpan().Fill((byte)'x');
        text[length] = (byte)'!';
        Span<byte> stackBuf = stackalloc byte[256];
        stackBuf.Fill(0xCC);
        byte* stackPtr = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(stackBuf));

        scoped var m = new Utf8CustomMarshaller.ManagedToUnmanagedIn();
        try
        {
            // Twice: the second call frees the memory of the first one
            for (int i = 0; i < 2; i++)
            {
                m.FromUtf8(text.AsSpan(0, length), stackBuf[..bufferSize]);
                Assert.AreEqual(expectHeapAlloc, m.ToUnmanaged() != stackPtr);
                Assert.AreEqual(length, m.Length);
                Assert.AreEqual((nuint)length, (nuint)MemoryMarshal.CreateReadOnlySpanFromNullTerminated(m.ToUnmanaged()).Length);
                Assert.IsTrue(text.AsSpan(0, length).SequenceEqual(new ReadOnlySpan<byte>(m.ToUnmanaged(), length)));
            }
        }
        finally
        {
            m.Free();
        }
        Assert.IsTrue(m.ToUnmanaged() == null);
    }

    [TestMethod]
    public unsafe void ManagedToUnmanagedInFromUtf8NullAndEmptyHandling()
    {
        Span<byte> stackBuf = stackalloc byte[Utf8CustomMarshaller.ManagedToUnmanagedIn.BufferSize];
        scoped var m = new Utf8CustomMarshaller.ManagedToUnmanagedIn();

        // As FromManaged: no text is a null pointer, an empty text is a terminator
        m.FromUtf8(default, stackBuf);
        Assert.IsTrue(m.ToUnmanaged() == null);
        Assert.AreEqual(0, m.Length);

        m.FromUtf8(""u8, stackBuf);
        Assert.IsTrue(m.ToUnmanaged() != null);
        Assert.AreEqual((byte)0, m.ToUnmanaged()[0]);
        m.Free();
    }

    [TestMethod]
    public unsafe void ManagedToUnmanagedInStackFastPathVsHeapFallbackBoundaries()
    {
        int bufSize = Utf8CustomMarshaller.ManagedToUnmanagedIn.BufferSize;
        Assert.AreEqual(256, bufSize);

        Span<byte> stackBuf = stackalloc byte[bufSize];
        byte* stackPtr = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(stackBuf));

        // 1. Short ASCII (5 chars): 3*5 < 256 -> stack fast path
        VerifyCase("Hello", expectHeapAlloc: false, stackBuf, stackPtr);

        // 2. 85 ASCII chars: 3*85 = 255 < 256 -> stack fast path
        VerifyCase(new string('A', 85), expectHeapAlloc: false, stackBuf, stackPtr);

        // 3. 85 3-byte CJK chars (255 UTF-8 bytes + 1 NUL = 256): exact fit on stack fast path!
        VerifyCase(new string('日', 85), expectHeapAlloc: false, stackBuf, stackPtr);

        // 4. 86 ASCII chars: 3*86 = 258 >= 256, but GetByteCount + 1 = 87 <= 256 -> still uses stack!
        VerifyCase(new string('B', 86), expectHeapAlloc: false, stackBuf, stackPtr);

        // 5. 255 ASCII chars: GetByteCount + 1 = 256 <= 256 -> exact fit on stack!
        VerifyCase(new string('C', 255), expectHeapAlloc: false, stackBuf, stackPtr);

        // 6. 256 ASCII chars: GetByteCount + 1 = 257 > 256 -> heap fallback!
        VerifyCase(new string('D', 256), expectHeapAlloc: true, stackBuf, stackPtr);

        // 7. 86 3-byte CJK chars: 258 bytes + 1 = 259 > 256 -> heap fallback!
        VerifyCase(new string('日', 86), expectHeapAlloc: true, stackBuf, stackPtr);

        // 8. 127 2-byte accented chars: 254 bytes + 1 = 255 <= 256 -> stack!
        VerifyCase(new string('é', 127), expectHeapAlloc: false, stackBuf, stackPtr);

        // 9. 128 2-byte accented chars: 256 bytes + 1 = 257 > 256 -> heap fallback!
        VerifyCase(new string('é', 128), expectHeapAlloc: true, stackBuf, stackPtr);

        // 10. 63 4-byte emoji (126 UTF-16 chars, 252 UTF-8 bytes + 1 = 253 <= 256) -> stack!
        VerifyCase(string.Concat(Enumerable.Repeat("🚀", 63)), expectHeapAlloc: false, stackBuf, stackPtr);

        // 11. 64 4-byte emoji (128 UTF-16 chars, 256 UTF-8 bytes + 1 = 257 > 256) -> heap fallback!
        VerifyCase(string.Concat(Enumerable.Repeat("🚀", 64)), expectHeapAlloc: true, stackBuf, stackPtr);

        // 12. Large mixed string (8 KB+) -> heap fallback!
        var large = string.Concat(Enumerable.Repeat("Hello-café-日本語-🚀|", 300));
        VerifyCase(large, expectHeapAlloc: true, stackBuf, stackPtr);

        // 13. Embedded NUL preserves Length and writes trailing NUL
        {
            scoped var m = new Utf8CustomMarshaller.ManagedToUnmanagedIn();
            try
            {
                m.FromManaged("ab\0cd", stackBuf);
                Assert.IsTrue(m.ToUnmanaged() == stackPtr);
                Assert.AreEqual(5, m.Length);
                Assert.AreEqual((byte)'a', stackPtr[0]);
                Assert.AreEqual((byte)0, stackPtr[2]);
                Assert.AreEqual((byte)'c', stackPtr[3]);
                Assert.AreEqual((byte)0, stackPtr[5]);
            }
            finally
            {
                m.Free();
            }
        }

        // 14. Reuse same ManagedToUnmanagedIn instance across heap -> stack -> null -> double Free
        {
            scoped var reusable = new Utf8CustomMarshaller.ManagedToUnmanagedIn();
            try
            {
                // Heap allocation
                string big1 = new string('M', 400);
                reusable.FromManaged(big1, stackBuf);
                Assert.IsTrue(reusable.ToUnmanaged() != null && reusable.ToUnmanaged() != stackPtr);
                Assert.AreEqual(400, reusable.Length);

                // Reinitialize with another heap allocation (must free previous allocation without leaking)
                string big2 = new string('N', 512);
                reusable.FromManaged(big2, stackBuf);
                Assert.IsTrue(reusable.ToUnmanaged() != null && reusable.ToUnmanaged() != stackPtr);
                Assert.AreEqual(512, reusable.Length);
                Assert.AreEqual(big2, Utf8CustomMarshaller.ConvertToManaged(reusable.ToUnmanaged()));

                // Reinitialize with stack-backed string (must free previous heap allocation)
                reusable.FromManaged("short", stackBuf);
                Assert.IsTrue(reusable.ToUnmanaged() == stackPtr);
                Assert.AreEqual(5, reusable.Length);
                Assert.AreEqual("short", Utf8CustomMarshaller.ConvertToManaged(reusable.ToUnmanaged()));

                // Reinitialize with null string (must reset ToUnmanaged to null and Length to 0)
                reusable.FromManaged((string?)null, stackBuf);
                Assert.IsTrue(reusable.ToUnmanaged() == null);
                Assert.AreEqual(0, reusable.Length);

                // Heap allocation followed by idempotent double Free()
                reusable.FromManaged(big1, stackBuf);
                Assert.IsTrue(reusable.ToUnmanaged() != null && reusable.ToUnmanaged() != stackPtr);
                reusable.Free();
                Assert.IsTrue(reusable.ToUnmanaged() == null);
                Assert.AreEqual(0, reusable.Length);
                reusable.Free(); // Second Free must be a safe no-op
                Assert.IsTrue(reusable.ToUnmanaged() == null);
                Assert.AreEqual(0, reusable.Length);
            }
            finally
            {
                reusable.Free();
            }
        }

        // 15. Repeated heap alloc/free stress test on both fresh and reused instances
        scoped var stressReusable = new Utf8CustomMarshaller.ManagedToUnmanagedIn();
        try
        {
            for (int i = 0; i < 500; i++)
            {
                string s = new string('X', 300 + (i % 500));
                stressReusable.FromManaged(s, stackBuf);
                byte* ptr = stressReusable.ToUnmanaged();
                Assert.IsTrue(ptr != null && ptr != stackPtr);
                Assert.AreEqual(s.Length, stressReusable.Length);
                Assert.AreEqual((byte)0, ptr[stressReusable.Length]);
                if ((i & 1) == 0)
                {
                    stressReusable.Free();
                }
            }
        }
        finally
        {
            stressReusable.Free();
        }

        static void VerifyCase(string input, bool expectHeapAlloc, Span<byte> stackBuf, byte* stackPtr)
        {
            const byte Sentinel = 0xEE;
            stackBuf.Fill(Sentinel);

            byte[] expected = Encoding.UTF8.GetBytes(input);
            scoped var marshaller = new Utf8CustomMarshaller.ManagedToUnmanagedIn();
            try
            {
                marshaller.FromManaged(input, stackBuf);
                byte* unmanaged = marshaller.ToUnmanaged();
                Assert.IsTrue(unmanaged != null, $"Null pointer for input of length {input.Length}.");

                if (expectHeapAlloc)
                {
                    Assert.IsTrue(unmanaged != stackPtr, $"Expected heap fallback for {expected.Length}-byte UTF-8 input.");
                    // Caller stack buffer must remain untouched when heap fallback is used
                    for (int i = 0; i < stackBuf.Length; i++)
                    {
                        Assert.AreEqual(Sentinel, stackBuf[i]);
                    }
                }
                else
                {
                    Assert.IsTrue(unmanaged == stackPtr, $"Expected stack buffer fast path for {expected.Length}-byte UTF-8 input.");
                    // Bytes beyond the NUL terminator in the caller stack buffer must remain untouched
                    for (int i = expected.Length + 1; i < stackBuf.Length; i++)
                    {
                        Assert.AreEqual(Sentinel, stackBuf[i]);
                    }
                }

                Assert.AreEqual(expected.Length, marshaller.Length);
                Assert.IsTrue(new ReadOnlySpan<byte>(unmanaged, expected.Length).SequenceEqual(expected));
                Assert.AreEqual((byte)0, unmanaged[expected.Length]);
                Assert.AreEqual(input, Utf8CustomMarshaller.ConvertToManaged(unmanaged));
            }
            finally
            {
                marshaller.Free();
            }
        }
    }

    [TestMethod]
    public void LibraryImportRealNativeInteropSmallAndLargeStrings()
    {
        // Empty string
        Assert.AreEqual((nuint)0, NativeStrLen(string.Empty));
        Assert.AreEqual((nuint)0, NativeStrLenString(string.Empty));

        // Stack fast-path strings (ASCII, accented, CJK, emoji)
        string[] samples =
        [
            "Hello, Native!",
            "café résumé naïve",
            "日本語テスト",
            "🚀🔥🎉👨‍👩‍👧‍👦",
            new string('A', 85),
            new string('B', 255), // exact fit on 256-byte stackalloc buffer
            new string('日', 85), // 255 UTF-8 bytes, exact fit on stackalloc buffer
            new string('C', 256), // 256 UTF-8 bytes -> heap fallback
            new string('日', 100), // 300 UTF-8 bytes -> heap fallback
            string.Concat(Enumerable.Repeat("🚀", 100)), // 400 UTF-8 bytes -> heap fallback
            new string('Z', 4096), // large heap fallback
        ];

        foreach (var s in samples)
        {
            nuint expectedLen = (nuint)Encoding.UTF8.GetByteCount(s);
            Assert.AreEqual(expectedLen, NativeStrLen(s), $"strlen(ReadOnlySpan<char>) mismatch for length {s.Length}.");
            Assert.AreEqual(expectedLen, NativeStrLenString(s), $"strlen(string) mismatch for length {s.Length}.");
            Assert.AreEqual(0, NativeStrCmp(s, s));
            Assert.AreEqual(0, NativeStrCmpString(s, s));
        }

        // Simultaneous independent heap-backed arguments sharing a long common prefix and differing near the end
        string commonPrefix = new string('p', 600);
        string largeLeft = commonPrefix + "-café-日本語-🚀-A";
        string largeRight = commonPrefix + "-café-日本語-🚀-B";
        Assert.IsTrue(NativeStrCmp(largeLeft, largeRight) < 0);
        Assert.IsTrue(NativeStrCmp(largeRight, largeLeft) > 0);
        Assert.IsTrue(NativeStrCmpString(largeLeft, largeRight) < 0);
        Assert.IsTrue(NativeStrCmpString(largeRight, largeLeft) > 0);

        // Embedded NUL terminates C string early
        Assert.AreEqual((nuint)3, NativeStrLen("abc\0def"));
        Assert.AreEqual((nuint)3, NativeStrLenString("abc\0def"));

        // strcmp ordering
        Assert.IsTrue(NativeStrCmp("alpha", "beta") < 0);
        Assert.IsTrue(NativeStrCmp("beta", "alpha") > 0);
        Assert.AreEqual(0, NativeStrCmp("café-日本語-🚀", "café-日本語-🚀"));

        // strstr returning borrowed const char* via [return: MarshalUsing(typeof(Utf8CustomMarshaller))]
        // Verifies both ConvertToManaged return marshalling AND no-op Free (does not crash freeing pointer into stack/heap buffer!)
        Assert.AreEqual("日本語-🚀-tail", NativeStrStr("head-café-日本語-🚀-tail", "日本語"));
        Assert.IsNull(NativeStrStr("head-café-日本語-🚀-tail", "missing"));

        // Large haystack (heap fallback) with strstr return marshalling
        string largeHaystack = new string('a', 1000) + "NEEDLE-café-🚀" + new string('b', 1000);
        string? found = NativeStrStr(largeHaystack, "NEEDLE-café-🚀");
        Assert.AreEqual("NEEDLE-café-🚀" + new string('b', 1000), found);
    }
}

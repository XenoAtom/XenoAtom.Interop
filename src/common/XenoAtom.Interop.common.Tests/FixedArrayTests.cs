// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

[TestClass]
public class FixedArrayTests
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PaddedStruct : IEquatable<PaddedStruct>
    {
        public int A;
        public byte B;

        public bool Equals(PaddedStruct other) => A == other.A && B == other.B;
        public override bool Equals(object? obj) => obj is PaddedStruct other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(A, B);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct PackedStruct : IEquatable<PackedStruct>
    {
        public int A;
        public byte B;

        public bool Equals(PackedStruct other) => A == other.A && B == other.B;
        public override bool Equals(object? obj) => obj is PackedStruct other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(A, B);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Aligned16Struct : IEquatable<Aligned16Struct>
    {
        public long X;
        public int Y;
        public byte Z;

        public bool Equals(Aligned16Struct other) => X == other.X && Y == other.Y && Z == other.Z;
        public override bool Equals(object? obj) => obj is Aligned16Struct other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(X, Y, Z);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePacketHeader
    {
        public uint Magic;
        public FixedArray64<byte> Name;
        public FixedArray4<ulong> Offsets;
        public FixedArray512<byte> Payload;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SimulatedUtsName
    {
        public FixedArray65<byte> SysName;
        public FixedArray65<byte> NodeName;
        public FixedArray65<byte> Release;
        public FixedArray65<byte> Version;
        public FixedArray65<byte> Machine;
    }

    private sealed class HeapFixedArrayHolder
    {
        public FixedArray64<int> Values;
        public FixedArray4096<byte> Buffer;
        public FixedArray4<object?> Objects;
    }

    private sealed class TrackedPayload(int id)
    {
        public int Id { get; } = id;
    }

    private static int SizeOfGeneric<T>() => Unsafe.SizeOf<T>();

    [TestMethod]
    public void AllGeneratedFixedArrayTypesExistWithExactInlineArrayAttributeAndSizes()
    {
        var assembly = typeof(FixedArray1<>).Assembly;
        var fixedArrayTypes = assembly
            .GetExportedTypes()
            .Where(t => t.Namespace == "XenoAtom.Interop" && t.Name.StartsWith("FixedArray", StringComparison.Ordinal))
            .ToArray();

        var expectedLengths = Enumerable.Range(1, 256).Concat([512, 1024, 2048, 4096]).ToArray();
        Assert.AreEqual(expectedLengths.Length, fixedArrayTypes.Length, "Unexpected number of FixedArray#<T> types.");

        var byLength = new Dictionary<int, Type>(fixedArrayTypes.Length);
        foreach (var type in fixedArrayTypes)
        {
            Assert.IsTrue(type.IsValueType, $"{type.Name} should be a struct.");
            Assert.IsTrue(type.IsGenericTypeDefinition, $"{type.Name} should be a generic type definition.");
            Assert.AreEqual(1, type.GetGenericArguments().Length, $"{type.Name} should have 1 generic parameter.");

            var suffix = type.Name["FixedArray".Length..];
            var tickIndex = suffix.IndexOf('`');
            Assert.IsTrue(tickIndex > 0, $"Unexpected generic type name {type.Name}.");
            var parsedLength = int.Parse(suffix[..tickIndex]);

            var inlineAttr = type.GetCustomAttribute<InlineArrayAttribute>();
            Assert.IsNotNull(inlineAttr, $"{type.Name} is missing [InlineArray].");
            Assert.AreEqual(parsedLength, inlineAttr.Length, $"{type.Name} [InlineArray] length mismatch.");

            Assert.IsTrue(byLength.TryAdd(parsedLength, type), $"Duplicate FixedArray length {parsedLength}.");
        }

        var sizeOfMethod = typeof(FixedArrayTests).GetMethod(nameof(SizeOfGeneric), BindingFlags.NonPublic | BindingFlags.Static)!;
        var elementTypes = new (Type ElementType, int ExpectedElementSize)[]
        {
            (typeof(byte), 1),
            (typeof(int), 4),
            (typeof(long), 8),
            (typeof(PaddedStruct), Unsafe.SizeOf<PaddedStruct>()),
            (typeof(PackedStruct), Unsafe.SizeOf<PackedStruct>()),
            (typeof(Aligned16Struct), Unsafe.SizeOf<Aligned16Struct>()),
        };

        Assert.AreEqual(8, Unsafe.SizeOf<PaddedStruct>());
        Assert.AreEqual(5, Unsafe.SizeOf<PackedStruct>());
        Assert.AreEqual(16, Unsafe.SizeOf<Aligned16Struct>());

        foreach (var expectedLength in expectedLengths)
        {
            Assert.IsTrue(byLength.TryGetValue(expectedLength, out var openType), $"Missing FixedArray{expectedLength}<T>.");
            foreach (var (elementType, elementSize) in elementTypes)
            {
                var closedType = openType.MakeGenericType(elementType);
                var actualSize = (int)sizeOfMethod.MakeGenericMethod(closedType).Invoke(null, null)!;
                Assert.AreEqual(
                    expectedLength * elementSize,
                    actualSize,
                    $"Unexpected Unsafe.SizeOf<FixedArray{expectedLength}<{elementType.Name}>>().");
            }
        }
    }

    [TestMethod]
    public unsafe void ExactCompileTimeSizeOfKeyFixedArrays()
    {
        Assert.AreEqual(1 * sizeof(byte), sizeof(FixedArray1<byte>));
        Assert.AreEqual(2 * sizeof(byte), sizeof(FixedArray2<byte>));
        Assert.AreEqual(3 * sizeof(byte), sizeof(FixedArray3<byte>));
        Assert.AreEqual(4 * sizeof(byte), sizeof(FixedArray4<byte>));
        Assert.AreEqual(8 * sizeof(byte), sizeof(FixedArray8<byte>));
        Assert.AreEqual(16 * sizeof(byte), sizeof(FixedArray16<byte>));
        Assert.AreEqual(64 * sizeof(byte), sizeof(FixedArray64<byte>));
        Assert.AreEqual(128 * sizeof(byte), sizeof(FixedArray128<byte>));
        Assert.AreEqual(255 * sizeof(byte), sizeof(FixedArray255<byte>));
        Assert.AreEqual(256 * sizeof(byte), sizeof(FixedArray256<byte>));
        Assert.AreEqual(512 * sizeof(byte), sizeof(FixedArray512<byte>));
        Assert.AreEqual(1024 * sizeof(byte), sizeof(FixedArray1024<byte>));
        Assert.AreEqual(2048 * sizeof(byte), sizeof(FixedArray2048<byte>));
        Assert.AreEqual(4096 * sizeof(byte), sizeof(FixedArray4096<byte>));

        Assert.AreEqual(2 * sizeof(int), sizeof(FixedArray2<int>));
        Assert.AreEqual(16 * sizeof(int), sizeof(FixedArray16<int>));
        Assert.AreEqual(256 * sizeof(int), sizeof(FixedArray256<int>));
        Assert.AreEqual(512 * sizeof(int), sizeof(FixedArray512<int>));
        Assert.AreEqual(1024 * sizeof(int), sizeof(FixedArray1024<int>));
        Assert.AreEqual(2048 * sizeof(int), sizeof(FixedArray2048<int>));
        Assert.AreEqual(4096 * sizeof(int), sizeof(FixedArray4096<int>));

        Assert.AreEqual(2 * sizeof(long), sizeof(FixedArray2<long>));
        Assert.AreEqual(512 * sizeof(long), sizeof(FixedArray512<long>));
        Assert.AreEqual(1024 * sizeof(long), sizeof(FixedArray1024<long>));
        Assert.AreEqual(2048 * sizeof(long), sizeof(FixedArray2048<long>));
        Assert.AreEqual(4096 * sizeof(long), sizeof(FixedArray4096<long>));

        Assert.AreEqual(8, sizeof(PaddedStruct));
        Assert.AreEqual(5, sizeof(PackedStruct));
        Assert.AreEqual(16, sizeof(Aligned16Struct));

        Assert.AreEqual(32 * sizeof(PaddedStruct), sizeof(FixedArray32<PaddedStruct>));
        Assert.AreEqual(512 * sizeof(PaddedStruct), sizeof(FixedArray512<PaddedStruct>));
        Assert.AreEqual(32 * sizeof(PackedStruct), sizeof(FixedArray32<PackedStruct>));
        Assert.AreEqual(512 * sizeof(PackedStruct), sizeof(FixedArray512<PackedStruct>));
        Assert.AreEqual(16 * sizeof(Aligned16Struct), sizeof(FixedArray16<Aligned16Struct>));
        Assert.AreEqual(256 * sizeof(Aligned16Struct), sizeof(FixedArray256<Aligned16Struct>));
    }

    [TestMethod]
    public unsafe void ContiguousMemoryLayoutAndPointerInterop()
    {
        // FixedArray16<int>
        var ints = new FixedArray16<int>();
        for (int i = 0; i < 16; i++)
        {
            ints[i] = 0x1000_0000 + i * 17;
        }

        int* intBase = &ints[0];
        for (int i = 0; i < 16; i++)
        {
            Assert.AreEqual((nint)(i * sizeof(int)), (nint)((byte*)&ints[i] - (byte*)intBase));
            Assert.AreEqual(ints[i], intBase[i]);
        }

        // Write via raw pointer and verify through indexer and implicit span.
        intBase[5] = -987654321;
        intBase[15] = int.MaxValue;
        Assert.AreEqual(-987654321, ints[5]);
        Assert.AreEqual(int.MaxValue, ints[15]);
        ReadOnlySpan<int> intSpan = ints;
        Assert.AreEqual(16, intSpan.Length);
        Assert.AreEqual(-987654321, intSpan[5]);

        // Padded struct stride verification (stride == 8).
        var padded = new FixedArray32<PaddedStruct>();
        for (int i = 0; i < 32; i++)
        {
            padded[i] = new PaddedStruct { A = i * 100, B = (byte)(i + 1) };
        }

        PaddedStruct* paddedBase = &padded[0];
        for (int i = 0; i < 32; i++)
        {
            Assert.AreEqual((nint)(i * sizeof(PaddedStruct)), (nint)((byte*)&padded[i] - (byte*)paddedBase));
            Assert.AreEqual(padded[i], paddedBase[i]);
        }

        // Packed struct stride verification (stride == 5, no tail padding).
        var packed = new FixedArray32<PackedStruct>();
        for (int i = 0; i < 32; i++)
        {
            packed[i] = new PackedStruct { A = i * -13, B = (byte)(255 - i) };
        }

        PackedStruct* packedBase = &packed[0];
        for (int i = 0; i < 32; i++)
        {
            Assert.AreEqual((nint)(i * 5), (nint)((byte*)&packed[i] - (byte*)packedBase));
            Assert.AreEqual(packed[i], packedBase[i]);
        }

        // Verify raw byte view of FixedArray4<uint> matches endianness.
        var u32 = new FixedArray4<uint>();
        u32[0] = 0x04030201u;
        u32[1] = 0x08070605u;
        u32[2] = 0x0C0B0A09u;
        u32[3] = 0x100F0E0Du;
        var bytes = MemoryMarshal.AsBytes((ReadOnlySpan<uint>)u32);
        Assert.AreEqual(16, bytes.Length);
        if (BitConverter.IsLittleEndian)
        {
            for (int i = 0; i < 16; i++)
            {
                Assert.AreEqual((byte)(i + 1), bytes[i]);
            }
        }
    }

    [TestMethod]
    public unsafe void LargeFixedArrays512To4096LayoutIndexingAndSpans()
    {
        // FixedArray512<int>
        var a512 = new FixedArray512<int>();
        for (int i = 0; i < 512; i++)
        {
            a512[i] = i * 3 - 250;
        }
        Assert.AreEqual((nint)(511 * sizeof(int)), (nint)((byte*)&a512[511] - (byte*)&a512[0]));
        Assert.AreEqual(511 * 3 - 250, a512[^1]);
        Span<int> s512 = a512;
        Assert.AreEqual(512, s512.Length);
        Assert.AreEqual(a512[256], s512[256]);

        // FixedArray1024<short>
        var a1024 = new FixedArray1024<short>();
        for (int i = 0; i < 1024; i++)
        {
            a1024[i] = (short)(i - 512);
        }
        Assert.AreEqual((nint)(1023 * sizeof(short)), (nint)((byte*)&a1024[1023] - (byte*)&a1024[0]));
        ReadOnlySpan<short> s1024 = a1024;
        Assert.AreEqual(1024, s1024.Length);
        Assert.AreEqual((short)-512, s1024[0]);
        Assert.AreEqual((short)511, s1024[1023]);

        // FixedArray2048<byte>
        var a2048 = new FixedArray2048<byte>();
        for (int i = 0; i < 2048; i++)
        {
            a2048[i] = (byte)(i & 0xFF);
        }
        Assert.AreEqual((nint)2047, (nint)(&a2048[2047] - &a2048[0]));
        int count2048 = 0;
        foreach (byte b in a2048)
        {
            Assert.AreEqual((byte)(count2048 & 0xFF), b);
            count2048++;
        }
        Assert.AreEqual(2048, count2048);

        // FixedArray4096<byte>
        var a4096 = new FixedArray4096<byte>();
        Span<byte> s4096 = a4096;
        Assert.AreEqual(4096, s4096.Length);
        s4096.Fill(0xA5);
        a4096[0] = 0x11;
        a4096[2048] = 0x22;
        a4096[4095] = 0x33;

        Assert.AreEqual((nint)4095, (nint)(&a4096[4095] - &a4096[0]));
        Assert.AreEqual((byte)0x11, a4096[0]);
        Assert.AreEqual((byte)0xA5, a4096[1]);
        Assert.AreEqual((byte)0x22, a4096[2048]);
        Assert.AreEqual((byte)0x33, a4096[^1]);

        var slice = a4096[2047..2050];
        Assert.AreEqual(3, slice.Length);
        Assert.AreEqual((byte)0xA5, slice[0]);
        Assert.AreEqual((byte)0x22, slice[1]);
        Assert.AreEqual((byte)0xA5, slice[2]);
        slice[1] = 0x77;
        Assert.AreEqual((byte)0x77, a4096[2048]);
    }

    [TestMethod]
    public void IndexingSlicingIterationAndSpanOperations()
    {
        // FixedArray1<int>
        var single = new FixedArray1<int>();
        single[0] = 42;
        Assert.AreEqual(42, single[0]);
        Assert.AreEqual(42, single[^1]);
        Span<int> singleSpan = single;
        Assert.AreEqual(1, singleSpan.Length);
        singleSpan[0] = 99;
        Assert.AreEqual(99, single[0]);

        // FixedArray8<int>
        var arr = new FixedArray8<int>();
        for (int i = 0; i < 8; i++)
        {
            arr[i] = (i + 1) * 10;
        }

        // Index from end
        Assert.AreEqual(80, arr[^1]);
        Assert.AreEqual(10, arr[^8]);

        // Slicing mutates backing inline array
        Span<int> mid = arr[2..6];
        Assert.AreEqual(4, mid.Length);
        CollectionAssert.AreEqual(new[] { 30, 40, 50, 60 }, mid.ToArray());
        mid[0] = 300;
        mid[^1] = 600;
        Assert.AreEqual(300, arr[2]);
        Assert.AreEqual(600, arr[5]);

        // foreach iteration
        var collected = new List<int>();
        foreach (var v in arr)
        {
            collected.Add(v);
        }
        CollectionAssert.AreEqual(new[] { 10, 20, 300, 40, 50, 600, 70, 80 }, collected);

        // CopyTo / SequenceEqual / Clear
        var dst = new FixedArray8<int>();
        ((ReadOnlySpan<int>)arr).CopyTo(dst);
        Assert.IsTrue(((ReadOnlySpan<int>)arr).SequenceEqual(dst));

        ((Span<int>)dst).Clear();
        foreach (var v in dst)
        {
            Assert.AreEqual(0, v);
        }
        Assert.IsFalse(((ReadOnlySpan<int>)arr).SequenceEqual(dst));
    }

    [TestMethod]
    public void OutOfRangeIndexingAndSlicingThrow()
    {
        var small = new FixedArray2<int>();
        int neg = -1;
        int smallOob = 2;
        int smallEndOob = 3;
        int start2 = 2;
        int end1 = 1;
        Assert.ThrowsExactly<IndexOutOfRangeException>(() => _ = small[neg]);
        Assert.ThrowsExactly<IndexOutOfRangeException>(() => _ = small[smallOob]);
        Assert.ThrowsExactly<IndexOutOfRangeException>(() => small[neg] = 1);
        Assert.ThrowsExactly<IndexOutOfRangeException>(() => small[smallOob] = 1);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = small[0..smallEndOob]);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = small[start2..end1]);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = small[^smallEndOob..]);

        var large = new FixedArray4096<byte>();
        int largeOob = 4096;
        int largeEndOob = 4097;
        Assert.ThrowsExactly<IndexOutOfRangeException>(() => _ = large[neg]);
        Assert.ThrowsExactly<IndexOutOfRangeException>(() => _ = large[largeOob]);
        Assert.ThrowsExactly<IndexOutOfRangeException>(() => large[largeOob] = 1);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = large[0..largeEndOob]);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = large[4095..largeEndOob]);
    }

    [TestMethod]
    public void ValueCopySemanticsAndEquality()
    {
        var original = new FixedArray16<int>();
        for (int i = 0; i < 16; i++)
        {
            original[i] = i + 1;
        }

        // Copy by value
        var copy = original;
        Assert.IsTrue(((ReadOnlySpan<int>)original).SequenceEqual(copy));

        // Mutating copy does not affect original
        copy[0] = 999;
        copy[15] = -999;
        Assert.AreEqual(1, original[0]);
        Assert.AreEqual(16, original[15]);
        Assert.IsFalse(((ReadOnlySpan<int>)original).SequenceEqual(copy));

        // .NET runtime explicitly rejects default ValueType.Equals/GetHashCode on [InlineArray] structs;
        // callers compare via SequenceEqual on the implicit ReadOnlySpan<T>.
        Assert.ThrowsExactly<NotSupportedException>(() => _ = original.Equals(copy));
        Assert.ThrowsExactly<NotSupportedException>(() => _ = original.GetHashCode());

        // Pass by value vs ref
        static void MutateByValue(FixedArray16<int> val) => val[3] = 777;
        static void MutateByRef(ref FixedArray16<int> r) => r[3] = 888;

        MutateByValue(original);
        Assert.AreEqual(4, original[3]);
        MutateByRef(ref original);
        Assert.AreEqual(888, original[3]);

        // Large value copy (FixedArray4096<byte>)
        var bigA = new FixedArray4096<byte>();
        ((Span<byte>)bigA).Fill(0x5A);
        bigA[4095] = 0xCC;

        var bigB = bigA;
        Assert.IsTrue(((ReadOnlySpan<byte>)bigA).SequenceEqual(bigB));
        bigB[4095] = 0xDD;
        Assert.AreEqual((byte)0xCC, bigA[4095]);
        Assert.AreEqual((byte)0xDD, bigB[4095]);
    }

    [TestMethod]
    public unsafe void FixedPointerPinningOnManagedHeapObject()
    {
        var holder = new HeapFixedArrayHolder();
        fixed (int* pValues = &holder.Values[0])
        {
            for (int i = 0; i < 64; i++)
            {
                pValues[i] = i * i;
            }

            // Force a compacting GC while pinned and verify the pinned address stays stable.
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            fixed (int* pValuesAfterGc = &holder.Values[0])
            {
                Assert.IsTrue(pValues == pValuesAfterGc);
            }
            Assert.AreEqual(63 * 63, pValues[63]);
        }

        fixed (byte* pBuf = &holder.Buffer[0])
        {
            NativeMemory.Fill(pBuf, 4096, 0x3C);
            pBuf[0] = 0x01;
            pBuf[4095] = 0xFE;

            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            fixed (byte* pBufAfterGc = &holder.Buffer[0])
            {
                Assert.IsTrue(pBuf == pBufAfterGc);
            }
            Assert.AreEqual((byte)0xFE, pBuf[4095]);
        }

        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();

        for (int i = 0; i < 64; i++)
        {
            Assert.AreEqual(i * i, holder.Values[i]);
        }

        Assert.AreEqual((byte)0x01, holder.Buffer[0]);
        Assert.AreEqual((byte)0x3C, holder.Buffer[1000]);
        Assert.AreEqual((byte)0xFE, holder.Buffer[4095]);
    }

    [TestMethod]
    public unsafe void NativeHeapInteropAndStructOffsets()
    {
        Assert.AreEqual(0, (int)Marshal.OffsetOf<NativePacketHeader>(nameof(NativePacketHeader.Magic)));
        Assert.AreEqual(4, (int)Marshal.OffsetOf<NativePacketHeader>(nameof(NativePacketHeader.Name)));
        // 4 + 64 = 68 -> aligned to 8-byte boundary for ulong = 72
        Assert.AreEqual(72, (int)Marshal.OffsetOf<NativePacketHeader>(nameof(NativePacketHeader.Offsets)));
        Assert.AreEqual(72 + 4 * sizeof(ulong), (int)Marshal.OffsetOf<NativePacketHeader>(nameof(NativePacketHeader.Payload)));
        Assert.AreEqual(72 + 32 + 512, sizeof(NativePacketHeader));

        // Linux utsname-style struct with 5 x FixedArray65<byte>
        Assert.AreEqual(5 * 65, sizeof(SimulatedUtsName));
        Assert.AreEqual(65, (int)Marshal.OffsetOf<SimulatedUtsName>(nameof(SimulatedUtsName.NodeName)));
        Assert.AreEqual(260, (int)Marshal.OffsetOf<SimulatedUtsName>(nameof(SimulatedUtsName.Machine)));

        var header = (NativePacketHeader*)NativeMemory.AllocZeroed((nuint)sizeof(NativePacketHeader));
        try
        {
            header->Magic = 0xCAFE_BABEu;
            "XenoAtom-Interop-Packet"u8.CopyTo(header->Name);
            header->Offsets[0] = 0;
            header->Offsets[1] = 128;
            header->Offsets[2] = 256;
            header->Offsets[3] = 512;
            for (int i = 0; i < 512; i++)
            {
                header->Payload[i] = (byte)((i ^ 0x55) & 0xFF);
            }

            Assert.AreEqual(0xCAFE_BABEu, header->Magic);
            var decodedName = new ReadOnlyMemoryUtf8(&header->Name[0]);
            Assert.AreEqual("XenoAtom-Interop-Packet", decodedName.ToString());
            Assert.AreEqual(512UL, header->Offsets[3]);
            Assert.AreEqual((byte)((511 ^ 0x55) & 0xFF), header->Payload[511]);
        }
        finally
        {
            NativeMemory.Free(header);
        }
    }

    [TestMethod]
    public unsafe void NestedFixedArrayMatrixIsContiguous()
    {
        Assert.AreEqual(16 * sizeof(float), sizeof(FixedArray4<FixedArray4<float>>));

        var matrix = new FixedArray4<FixedArray4<float>>();
        for (int r = 0; r < 4; r++)
        {
            for (int c = 0; c < 4; c++)
            {
                matrix[r][c] = r * 4 + c + 1;
            }
        }

        var flat = MemoryMarshal.CreateSpan(ref matrix[0][0], 16);
        for (int i = 0; i < 16; i++)
        {
            Assert.AreEqual((float)(i + 1), flat[i]);
        }
    }

    [TestMethod]
    public void ManagedReferenceTypeElementsSurviveGc()
    {
        var holder = new HeapFixedArrayHolder();
        PopulateHeapObjects(holder);

        // Allocate garbage and run compacting GC with no external strong references to any payload
        for (int i = 0; i < 2000; i++)
        {
            _ = new byte[512];
        }

        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);

        Assert.AreEqual(101, ((TrackedPayload)holder.Objects[0]!).Id);
        Assert.IsNull(holder.Objects[1]);
        Assert.AreEqual(303, ((TrackedPayload)holder.Objects[2]!).Id);
        Assert.AreEqual(404, ((TrackedPayload)holder.Objects[3]!).Id);

        // Value-copy semantics with managed reference elements
        var copy = holder.Objects;
        copy[0] = new TrackedPayload(999);
        Assert.AreEqual(101, ((TrackedPayload)holder.Objects[0]!).Id);
        Assert.AreEqual(999, ((TrackedPayload)copy[0]!).Id);

        Span<object?> span = holder.Objects;
        Assert.AreEqual(4, span.Length);
        Assert.AreEqual(404, ((TrackedPayload)span[3]!).Id);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void PopulateHeapObjects(HeapFixedArrayHolder target)
        {
            target.Objects[0] = new TrackedPayload(101);
            target.Objects[1] = null;
            target.Objects[2] = new TrackedPayload(303);
            target.Objects[3] = new TrackedPayload(404);
        }
    }
}

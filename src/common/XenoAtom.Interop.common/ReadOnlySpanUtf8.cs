// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace XenoAtom.Interop;

/// <summary>
/// Represents a null terminated read-only span of UTF-8 encoded text.
/// </summary>
/// <param name="span">The span of UTF-8 bytes.</param>
/// <remarks>This class should be used only with UTF-8 string literals.</remarks>
public readonly ref struct ReadOnlySpanUtf8(ReadOnlySpan<byte> span)
{
    private readonly ReadOnlySpan<byte> _span = span;

    /// <summary>
    /// Gets the number of bytes in the current <see cref="ReadOnlySpanUtf8"/>.
    /// </summary>
    public int Length => _span.Length;

    /// <summary>
    /// Gets the <see cref="ReadOnlySpanUtf8"/> as a span of bytes.
    /// </summary>
    public ReadOnlySpan<byte> Bytes => _span;

#pragma warning disable CS0809 // Obsolete member overrides a non-obsolete member: the same as ReadOnlySpan<T>.Equals
    /// <summary>
    /// This method is not supported as a <see cref="ReadOnlySpanUtf8"/> cannot be boxed. Use the equality operator instead.
    /// </summary>
    /// <exception cref="NotSupportedException">Always thrown.</exception>
    [Obsolete("Equals() on ReadOnlySpanUtf8 will always throw an exception. Use the equality operator instead.")]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public override bool Equals(object? obj) => throw new NotSupportedException("Equals() on ReadOnlySpanUtf8 is not supported. Use the equality operator instead.");
#pragma warning restore CS0809

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.AddBytes(_span);
        return hash.ToHashCode();
    }
    
    /// <inheritdoc />
    public override string? ToString() => Unsafe.IsNullRef(ref MemoryMarshal.GetReference(_span)) ? null : Encoding.UTF8.GetString(_span);

    /// <summary>
    /// Converts a <see cref="ReadOnlySpanUtf8"/> to a <see cref="string"/>.
    /// </summary>
    public static implicit operator ReadOnlySpanUtf8(ReadOnlySpan<byte> span) => new(span);

    /// <summary>
    /// Converts a <see cref="ReadOnlySpanUtf8"/> to a <see cref="ReadOnlySpan{byte}"/>.
    /// </summary>
    public static implicit operator ReadOnlySpan<byte>(ReadOnlySpanUtf8 span) => span._span;

    public static bool operator ==(ReadOnlySpanUtf8 left, ReadOnlySpanUtf8 right) => left._span.SequenceEqual(right._span);

    public static bool operator !=(ReadOnlySpanUtf8 left, ReadOnlySpanUtf8 right) => !left._span.SequenceEqual(right._span);

    /// <summary>
    /// Casts a <see cref="ReadOnlySpanUtf8"/> to a byte pointer.
    /// </summary>
    /// <param name="span">The UTF8 span.</param>
    /// <remarks>
    /// In order to safely use this operator, the Span must have been created from a string literal or a pinned array otherwise unexpected pointers will be returned.
    /// </remarks>
    public static unsafe explicit operator byte*(ReadOnlySpanUtf8 span) => (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(span._span));
}
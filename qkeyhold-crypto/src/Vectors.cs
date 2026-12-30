using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace QKeyhold.Crypto;

/// <summary>
/// Vector steps .NET has no common name for. Each has a way for every processor and a faster one
/// where there is an instruction. Those on 256 bits work on both halves alike.
/// </summary>
internal static class Vectors
{
    /// <summary>Multiplies the lower 32 bits of each number.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<ulong> MultiplyLow(Vector128<ulong> a, Vector128<ulong> b)
    {
        if (Sse2.IsSupported)
        {
            return Sse2.Multiply(a.AsUInt32(), b.AsUInt32());
        }
        if (AdvSimd.IsSupported)
        {
            return AdvSimd.MultiplyWideningLower(
                AdvSimd.ExtractNarrowingLower(a),
                AdvSimd.ExtractNarrowingLower(b)
            );
        }
        var low = Vector128.Create((ulong)uint.MaxValue);
        return (a & low) * (b & low);
    }

    /// <summary>Multiplies the lower 32 bits of each number.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<ulong> MultiplyLow(Vector256<ulong> a, Vector256<ulong> b) =>
        Avx2.IsSupported
            ? Avx2.Multiply(a.AsUInt32(), b.AsUInt32())
            : Vector256.Create(
                MultiplyLow(a.GetLower(), b.GetLower()),
                MultiplyLow(a.GetUpper(), b.GetUpper())
            );

    /// <summary>Joins the second number of one vector and the first of another.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<ulong> SecondFirst(Vector128<ulong> a, Vector128<ulong> b)
    {
        if (Ssse3.IsSupported)
        {
            return Ssse3.AlignRight(b.AsByte(), a.AsByte(), 8).AsUInt64();
        }
        return AdvSimd.IsSupported
            ? AdvSimd.ExtractVector128(a, b, 1)
            : Vector128.Create(a.GetElement(1), b.GetElement(0));
    }

    /// <summary>Joins the second number of one vector and the first of another.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<ulong> SecondFirst(Vector256<ulong> a, Vector256<ulong> b) =>
        Avx2.IsSupported
            ? Avx2.AlignRight(b.AsByte(), a.AsByte(), 8).AsUInt64()
            : Vector256.Create(
                SecondFirst(a.GetLower(), b.GetLower()),
                SecondFirst(a.GetUpper(), b.GetUpper())
            );

    /// <summary>
    /// Moves bytes. The common name of .NET is slow in a native build for x86-64: that has to run without the
    /// instruction, so it calls a loop instead of asking the processor, as the first line does.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="from">The place each byte comes from, below 16.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<byte> Shuffle(Vector128<byte> value, Vector128<byte> from) =>
        Ssse3.IsSupported ? Ssse3.Shuffle(value, from) : Vector128.Shuffle(value, from);

    /// <summary>Moves bytes within each half.</summary>
    /// <param name="value">The value.</param>
    /// <param name="from">The place each of the 16 bytes comes from.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<byte> Shuffle(Vector256<byte> value, Vector128<byte> from) =>
        Avx2.IsSupported
            ? Avx2.Shuffle(value, Vector256.Create(from, from))
            : Vector256.Create(Shuffle(value.GetLower(), from), Shuffle(value.GetUpper(), from));

    /// <summary>Rotates each number to the right.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<ulong> RotateRight32(Vector128<ulong> value) =>
        Vector128.Shuffle(value.AsUInt32(), Vector128.Create(1u, 0, 3, 2)).AsUInt64();

    /// <inheritdoc cref="RotateRight32(Vector128{ulong})"/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<ulong> RotateRight32(Vector256<ulong> value) =>
        Vector256.Shuffle(value.AsUInt32(), Vector256.Create(1u, 0, 3, 2, 5, 4, 7, 6)).AsUInt64();

    /// <inheritdoc cref="RotateRight32(Vector128{ulong})"/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<ulong> RotateRight24(Vector128<ulong> value) =>
        Shuffle(value.AsByte(), By24).AsUInt64();

    /// <inheritdoc cref="RotateRight32(Vector128{ulong})"/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<ulong> RotateRight24(Vector256<ulong> value) =>
        Shuffle(value.AsByte(), By24).AsUInt64();

    /// <inheritdoc cref="RotateRight32(Vector128{ulong})"/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<ulong> RotateRight16(Vector128<ulong> value) =>
        Shuffle(value.AsByte(), By16).AsUInt64();

    /// <inheritdoc cref="RotateRight32(Vector128{ulong})"/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<ulong> RotateRight16(Vector256<ulong> value) =>
        Shuffle(value.AsByte(), By16).AsUInt64();

    /// <inheritdoc cref="RotateRight32(Vector128{ulong})"/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<ulong> RotateRight63(Vector128<ulong> value) =>
        (value + value) ^ (value >>> 63);

    /// <inheritdoc cref="RotateRight32(Vector128{ulong})"/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector256<ulong> RotateRight63(Vector256<ulong> value) =>
        (value + value) ^ (value >>> 63);

    private static Vector128<byte> By24 =>
        Vector128.Create((byte)3, 4, 5, 6, 7, 0, 1, 2, 11, 12, 13, 14, 15, 8, 9, 10);

    private static Vector128<byte> By16 =>
        Vector128.Create((byte)2, 3, 4, 5, 6, 7, 0, 1, 10, 11, 12, 13, 14, 15, 8, 9);
}

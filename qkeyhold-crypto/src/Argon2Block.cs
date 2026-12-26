using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace QKeyhold.Crypto;

/// <summary>The compression function G of RFC 9106, Sec 3.5, on blocks of 1 KiB.</summary>
internal static class Argon2Block
{
    /// <summary>A block in words.</summary>
    internal const int Words = 128;

    /// <summary>
    /// Compresses two blocks into a third. Always compiled with full optimization: the first
    /// derivation of a process is as fast as the later ones, and fewer values go through the stack.
    /// </summary>
    /// <param name="form">How to compute.</param>
    /// <param name="block">The first block; receives the new one.</param>
    /// <param name="kept">Working memory of one block.</param>
    /// <param name="other">The second block.</param>
    /// <param name="target">Receives the new block. It may be the memory of the second one.</param>
    /// <param name="mixes">Whether the old content of the target is mixed in.</param>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void Compress(
        VectorForm form,
        Span<ulong> block,
        Span<ulong> kept,
        ReadOnlySpan<ulong> other,
        Span<ulong> target,
        bool mixes
    )
    {
        block = block[..Words];
        kept = kept[..Words];
        other = other[..Words];
        target = target[..Words];
        switch (form)
        {
            case VectorForm.Vector256:
                Compress256(
                    MemoryMarshal.Cast<ulong, Vector256<ulong>>(block),
                    MemoryMarshal.Cast<ulong, Vector256<ulong>>(kept),
                    MemoryMarshal.Cast<ulong, Vector256<ulong>>(other),
                    MemoryMarshal.Cast<ulong, Vector256<ulong>>(target),
                    mixes
                );
                break;
            case VectorForm.Vector128:
                Compress128(
                    MemoryMarshal.Cast<ulong, Vector128<ulong>>(block),
                    MemoryMarshal.Cast<ulong, Vector128<ulong>>(kept),
                    MemoryMarshal.Cast<ulong, Vector128<ulong>>(other),
                    MemoryMarshal.Cast<ulong, Vector128<ulong>>(target),
                    mixes
                );
                break;
            default:
                CompressPlain(block, kept, other, target, mixes);
                break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void CompressPlain(
        Span<ulong> block,
        Span<ulong> kept,
        ReadOnlySpan<ulong> other,
        Span<ulong> target,
        bool mixes
    )
    {
        for (var i = 0; i < Words; i++)
        {
            block[i] ^= other[i];
            kept[i] = mixes ? block[i] ^ target[i] : block[i];
        }
        for (var row = 0; row < Words; row += 16)
        {
            Round(block[row..], 2);
        }
        for (var column = 0; column < 16; column += 2)
        {
            Round(block[column..], 16);
        }
        for (var i = 0; i < Words; i++)
        {
            block[i] ^= kept[i];
            target[i] = block[i];
        }
    }

    /// <summary>The permutation P on 8 pairs of numbers.</summary>
    /// <param name="v">Starts at the first pair.</param>
    /// <param name="step">The distance from one pair to the next.</param>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Round(Span<ulong> v, int step)
    {
        int two = 2 * step,
            four = 4 * step,
            six = 6 * step;
        Mix(ref v[0], ref v[two], ref v[four], ref v[six]);
        Mix(ref v[1], ref v[two + 1], ref v[four + 1], ref v[six + 1]);
        Mix(ref v[step], ref v[two + step], ref v[four + step], ref v[six + step]);
        Mix(ref v[step + 1], ref v[two + step + 1], ref v[four + step + 1], ref v[six + step + 1]);
        Mix(ref v[0], ref v[two + 1], ref v[four + step], ref v[six + step + 1]);
        Mix(ref v[1], ref v[two + step], ref v[four + step + 1], ref v[six]);
        Mix(ref v[step], ref v[two + step + 1], ref v[four], ref v[six + 1]);
        Mix(ref v[step + 1], ref v[two], ref v[four + 1], ref v[six + step]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Mix(ref ulong a, ref ulong b, ref ulong c, ref ulong d)
    {
        a += b + (2 * (ulong)(uint)a * (uint)b);
        d = BitOperations.RotateRight(d ^ a, 32);
        c += d + (2 * (ulong)(uint)c * (uint)d);
        b = BitOperations.RotateRight(b ^ c, 24);
        a += b + (2 * (ulong)(uint)a * (uint)b);
        d = BitOperations.RotateRight(d ^ a, 16);
        c += d + (2 * (ulong)(uint)c * (uint)d);
        b = BitOperations.RotateRight(b ^ c, 63);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Compress128(
        Span<Vector128<ulong>> block,
        Span<Vector128<ulong>> kept,
        ReadOnlySpan<Vector128<ulong>> other,
        Span<Vector128<ulong>> target,
        bool mixes
    )
    {
        for (var i = 0; i < 64; i++)
        {
            block[i] ^= other[i];
            kept[i] = mixes ? block[i] ^ target[i] : block[i];
        }
        for (var row = 0; row < 64; row += 8)
        {
            Round128(block[row..], 1);
        }
        for (var column = 0; column < 8; column++)
        {
            Round128(block[column..], 8);
        }
        for (var i = 0; i < 64; i++)
        {
            block[i] ^= kept[i];
            target[i] = block[i];
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Round128(Span<Vector128<ulong>> v, int step)
    {
        Vector128<ulong> a0 = v[0],
            a1 = v[step],
            b0 = v[2 * step],
            b1 = v[3 * step],
            c0 = v[4 * step],
            c1 = v[5 * step],
            d0 = v[6 * step],
            d1 = v[7 * step];
        Mix(ref a0, ref b0, ref c0, ref d0);
        Mix(ref a1, ref b1, ref c1, ref d1);
        (b0, b1) = (Vectors.SecondFirst(b0, b1), Vectors.SecondFirst(b1, b0));
        (d0, d1) = (Vectors.SecondFirst(d1, d0), Vectors.SecondFirst(d0, d1));
        Mix(ref a0, ref b0, ref c1, ref d0);
        Mix(ref a1, ref b1, ref c0, ref d1);
        v[0] = a0;
        v[step] = a1;
        v[2 * step] = Vectors.SecondFirst(b1, b0);
        v[3 * step] = Vectors.SecondFirst(b0, b1);
        v[4 * step] = c0;
        v[5 * step] = c1;
        v[6 * step] = Vectors.SecondFirst(d0, d1);
        v[7 * step] = Vectors.SecondFirst(d1, d0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Mix(
        ref Vector128<ulong> a,
        ref Vector128<ulong> b,
        ref Vector128<ulong> c,
        ref Vector128<ulong> d
    )
    {
        var product = Vectors.MultiplyLow(a, b);
        a += b + product + product;
        d = Vectors.RotateRight32(d ^ a);
        product = Vectors.MultiplyLow(c, d);
        c += d + product + product;
        b = Vectors.RotateRight24(b ^ c);
        product = Vectors.MultiplyLow(a, b);
        a += b + product + product;
        d = Vectors.RotateRight16(d ^ a);
        product = Vectors.MultiplyLow(c, d);
        c += d + product + product;
        b = Vectors.RotateRight63(b ^ c);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Compress256(
        Span<Vector256<ulong>> block,
        Span<Vector256<ulong>> kept,
        ReadOnlySpan<Vector256<ulong>> other,
        Span<Vector256<ulong>> target,
        bool mixes
    )
    {
        for (var i = 0; i < 32; i++)
        {
            block[i] ^= other[i];
            kept[i] = mixes ? block[i] ^ target[i] : block[i];
        }
        for (var row = 0; row < 32; row += 8)
        {
            RoundOfRows(block.Slice(row, 8));
        }
        for (var column = 0; column < 4; column++)
        {
            RoundOfColumns(block[column..]);
        }
        for (var i = 0; i < 32; i++)
        {
            block[i] ^= kept[i];
            target[i] = block[i];
        }
    }

    /// <summary>Two rows of 16 numbers at once. Each vector takes a pair of either row.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void RoundOfRows(Span<Vector256<ulong>> v)
    {
        Vector256<ulong> a0 = Lower(v[0], v[4]),
            a1 = Upper(v[0], v[4]),
            b0 = Lower(v[1], v[5]),
            b1 = Upper(v[1], v[5]),
            c0 = Lower(v[2], v[6]),
            c1 = Upper(v[2], v[6]),
            d0 = Lower(v[3], v[7]),
            d1 = Upper(v[3], v[7]);
        Round(ref a0, ref a1, ref b0, ref b1, ref c0, ref c1, ref d0, ref d1);
        v[0] = Lower(a0, a1);
        v[1] = Lower(b0, b1);
        v[2] = Lower(c0, c1);
        v[3] = Lower(d0, d1);
        v[4] = Upper(a0, a1);
        v[5] = Upper(b0, b1);
        v[6] = Upper(c0, c1);
        v[7] = Upper(d0, d1);
    }

    /// <summary>Two columns at once, which are pairs beside each other in memory.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void RoundOfColumns(Span<Vector256<ulong>> v)
    {
        Vector256<ulong> a0 = v[0],
            a1 = v[4],
            b0 = v[8],
            b1 = v[12],
            c0 = v[16],
            c1 = v[20],
            d0 = v[24],
            d1 = v[28];
        Round(ref a0, ref a1, ref b0, ref b1, ref c0, ref c1, ref d0, ref d1);
        v[0] = a0;
        v[4] = a1;
        v[8] = b0;
        v[12] = b1;
        v[16] = c0;
        v[20] = c1;
        v[24] = d0;
        v[28] = d1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<ulong> Lower(Vector256<ulong> a, Vector256<ulong> b) =>
        Vector256.Create(a.GetLower(), b.GetLower());

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<ulong> Upper(Vector256<ulong> a, Vector256<ulong> b) =>
        Vector256.Create(a.GetUpper(), b.GetUpper());

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Round(
        ref Vector256<ulong> a0,
        ref Vector256<ulong> a1,
        ref Vector256<ulong> b0,
        ref Vector256<ulong> b1,
        ref Vector256<ulong> c0,
        ref Vector256<ulong> c1,
        ref Vector256<ulong> d0,
        ref Vector256<ulong> d1
    )
    {
        Mix(ref a0, ref b0, ref c0, ref d0);
        Mix(ref a1, ref b1, ref c1, ref d1);
        (b0, b1) = (Vectors.SecondFirst(b0, b1), Vectors.SecondFirst(b1, b0));
        (d0, d1) = (Vectors.SecondFirst(d1, d0), Vectors.SecondFirst(d0, d1));
        Mix(ref a0, ref b0, ref c1, ref d0);
        Mix(ref a1, ref b1, ref c0, ref d1);
        (b0, b1) = (Vectors.SecondFirst(b1, b0), Vectors.SecondFirst(b0, b1));
        (d0, d1) = (Vectors.SecondFirst(d0, d1), Vectors.SecondFirst(d1, d0));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Mix(
        ref Vector256<ulong> a,
        ref Vector256<ulong> b,
        ref Vector256<ulong> c,
        ref Vector256<ulong> d
    )
    {
        var product = Vectors.MultiplyLow(a, b);
        a += b + product + product;
        d = Vectors.RotateRight32(d ^ a);
        product = Vectors.MultiplyLow(c, d);
        c += d + product + product;
        b = Vectors.RotateRight24(b ^ c);
        product = Vectors.MultiplyLow(a, b);
        a += b + product + product;
        d = Vectors.RotateRight16(d ^ a);
        product = Vectors.MultiplyLow(c, d);
        c += d + product + product;
        b = Vectors.RotateRight63(b ^ c);
    }
}

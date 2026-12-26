using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace QKeyhold.Crypto;

/// <summary>ChaCha20 of RFC 8439, Sec 2.4. Its block number has 32 bits, so it ends after 256 GiB.</summary>
internal sealed class ChaCha20 : BlockCipherStream
{
    private const int NonceBytes = 12;

    private readonly VectorForm _form;

    /// <summary>Starts it.</summary>
    /// <param name="key">32 bytes.</param>
    /// <param name="nonce">12 bytes.</param>
    /// <param name="form">How to compute.</param>
    /// <param name="next">The first block.</param>
    internal ChaCha20(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> nonce,
        VectorForm form,
        uint next = 0
    )
        : base(1UL << 32, next)
    {
        Check(key, nonce, NonceBytes);
        _form = form;
        Constants.CopyTo(State);
        key.CopyTo(MemoryMarshal.AsBytes(State.Slice(4, 8)));
        nonce.CopyTo(MemoryMarshal.AsBytes(State.Slice(13, 3)));
    }

    /// <inheritdoc/>
    protected override void XorBlocks(ulong number, Span<byte> bytes)
    {
        var state = State;
        state[12] = (uint)number;
        if (_form == VectorForm.Vector256)
        {
            var count = bytes.Length - (bytes.Length % (4 * BlockBytes));
            XorFours(state, MemoryMarshal.Cast<byte, Vector256<uint>>(bytes[..count]));
            bytes = bytes[count..];
            state[12] += (uint)(count / BlockBytes);
        }
        if (_form != VectorForm.Plain)
        {
            XorOnes(state, MemoryMarshal.Cast<byte, Vector128<uint>>(bytes));
            return;
        }
        for (; !bytes.IsEmpty; bytes = bytes[BlockBytes..])
        {
            XorPlain(state, Work, MemoryMarshal.Cast<byte, uint>(bytes[..BlockBytes]));
            state[12]++;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void XorPlain(ReadOnlySpan<uint> state, Span<uint> x, Span<uint> data)
    {
        state.CopyTo(x);
        for (var i = 0; i < 10; i++)
        {
            Quarter(ref x[0], ref x[4], ref x[8], ref x[12]);
            Quarter(ref x[1], ref x[5], ref x[9], ref x[13]);
            Quarter(ref x[2], ref x[6], ref x[10], ref x[14]);
            Quarter(ref x[3], ref x[7], ref x[11], ref x[15]);
            Quarter(ref x[0], ref x[5], ref x[10], ref x[15]);
            Quarter(ref x[1], ref x[6], ref x[11], ref x[12]);
            Quarter(ref x[2], ref x[7], ref x[8], ref x[13]);
            Quarter(ref x[3], ref x[4], ref x[9], ref x[14]);
        }
        for (var i = 0; i < data.Length; i++)
        {
            data[i] ^= x[i] + state[i];
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Quarter(ref uint a, ref uint b, ref uint c, ref uint d)
    {
        a += b;
        d = BitOperations.RotateLeft(d ^ a, 16);
        c += d;
        b = BitOperations.RotateLeft(b ^ c, 12);
        a += b;
        d = BitOperations.RotateLeft(d ^ a, 8);
        c += d;
        b = BitOperations.RotateLeft(b ^ c, 7);
    }

    /// <summary>One block after another; a vector is a row of the state.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void XorOnes(ReadOnlySpan<uint> state, Span<Vector128<uint>> data)
    {
        var rows = MemoryMarshal.Cast<uint, Vector128<uint>>(state);
        var number = Vector128<uint>.Zero;
        for (; data.Length >= 4; data = data[4..])
        {
            Vector128<uint> a = rows[0],
                b = rows[1],
                c = rows[2],
                d = rows[3] + number;
            for (var i = 0; i < 10; i++)
            {
                Quarter(ref a, ref b, ref c, ref d);
                b = Vector128.Shuffle(b, Vector128.Create(1u, 2, 3, 0));
                c = Vector128.Shuffle(c, Vector128.Create(2u, 3, 0, 1));
                d = Vector128.Shuffle(d, Vector128.Create(3u, 0, 1, 2));
                Quarter(ref a, ref b, ref c, ref d);
                b = Vector128.Shuffle(b, Vector128.Create(3u, 0, 1, 2));
                c = Vector128.Shuffle(c, Vector128.Create(2u, 3, 0, 1));
                d = Vector128.Shuffle(d, Vector128.Create(1u, 2, 3, 0));
            }
            data[0] ^= a + rows[0];
            data[1] ^= b + rows[1];
            data[2] ^= c + rows[2];
            data[3] ^= d + rows[3] + number;
            number += Vector128.Create(1u, 0, 0, 0);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Quarter(
        ref Vector128<uint> a,
        ref Vector128<uint> b,
        ref Vector128<uint> c,
        ref Vector128<uint> d
    )
    {
        a += b;
        d = Vector128.Shuffle((d ^ a).AsByte(), By16).AsUInt32();
        c += d;
        b ^= c;
        b = (b << 12) | (b >>> 20);
        a += b;
        d = Vector128.Shuffle((d ^ a).AsByte(), By8).AsUInt32();
        c += d;
        b ^= c;
        b = (b << 7) | (b >>> 25);
    }

    /// <summary>
    /// Four blocks at once; a vector is a row of two of them. That many fit into the registers, so no
    /// row goes through the stack.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void XorFours(ReadOnlySpan<uint> state, Span<Vector256<uint>> data)
    {
        var rows = MemoryMarshal.Cast<uint, Vector128<uint>>(state);
        var number = Vector256.Create(0u, 0, 0, 0, 1, 0, 0, 0);
        for (; data.Length >= 8; data = data[8..])
        {
            Vector256<uint> a = Vector256.Create(rows[0], rows[0]),
                b = Vector256.Create(rows[1], rows[1]),
                c = Vector256.Create(rows[2], rows[2]),
                d = Vector256.Create(rows[3], rows[3]) + number,
                e = a,
                f = b,
                g = c,
                h = d + Vector256.Create(2u, 0, 0, 0, 2, 0, 0, 0);
            for (var i = 0; i < 10; i++)
            {
                Quarters(ref a, ref b, ref c, ref d, ref e, ref f, ref g, ref h);
                b = Vector256.Shuffle(b, Vector256.Create(1u, 2, 3, 0, 5, 6, 7, 4));
                f = Vector256.Shuffle(f, Vector256.Create(1u, 2, 3, 0, 5, 6, 7, 4));
                c = Vector256.Shuffle(c, Vector256.Create(2u, 3, 0, 1, 6, 7, 4, 5));
                g = Vector256.Shuffle(g, Vector256.Create(2u, 3, 0, 1, 6, 7, 4, 5));
                d = Vector256.Shuffle(d, Vector256.Create(3u, 0, 1, 2, 7, 4, 5, 6));
                h = Vector256.Shuffle(h, Vector256.Create(3u, 0, 1, 2, 7, 4, 5, 6));
                Quarters(ref a, ref b, ref c, ref d, ref e, ref f, ref g, ref h);
                b = Vector256.Shuffle(b, Vector256.Create(3u, 0, 1, 2, 7, 4, 5, 6));
                f = Vector256.Shuffle(f, Vector256.Create(3u, 0, 1, 2, 7, 4, 5, 6));
                c = Vector256.Shuffle(c, Vector256.Create(2u, 3, 0, 1, 6, 7, 4, 5));
                g = Vector256.Shuffle(g, Vector256.Create(2u, 3, 0, 1, 6, 7, 4, 5));
                d = Vector256.Shuffle(d, Vector256.Create(1u, 2, 3, 0, 5, 6, 7, 4));
                h = Vector256.Shuffle(h, Vector256.Create(1u, 2, 3, 0, 5, 6, 7, 4));
            }
            a += Vector256.Create(rows[0], rows[0]);
            b += Vector256.Create(rows[1], rows[1]);
            c += Vector256.Create(rows[2], rows[2]);
            d += Vector256.Create(rows[3], rows[3]) + number;
            data[0] ^= Vector256.Create(a.GetLower(), b.GetLower());
            data[1] ^= Vector256.Create(c.GetLower(), d.GetLower());
            data[2] ^= Vector256.Create(a.GetUpper(), b.GetUpper());
            data[3] ^= Vector256.Create(c.GetUpper(), d.GetUpper());
            number += Vector256.Create(2u, 0, 0, 0, 2, 0, 0, 0);
            e += Vector256.Create(rows[0], rows[0]);
            f += Vector256.Create(rows[1], rows[1]);
            g += Vector256.Create(rows[2], rows[2]);
            h += Vector256.Create(rows[3], rows[3]) + number;
            data[4] ^= Vector256.Create(e.GetLower(), f.GetLower());
            data[5] ^= Vector256.Create(g.GetLower(), h.GetLower());
            data[6] ^= Vector256.Create(e.GetUpper(), f.GetUpper());
            data[7] ^= Vector256.Create(g.GetUpper(), h.GetUpper());
            number += Vector256.Create(2u, 0, 0, 0, 2, 0, 0, 0);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Quarters(
        ref Vector256<uint> a,
        ref Vector256<uint> b,
        ref Vector256<uint> c,
        ref Vector256<uint> d,
        ref Vector256<uint> e,
        ref Vector256<uint> f,
        ref Vector256<uint> g,
        ref Vector256<uint> h
    )
    {
        a += b;
        e += f;
        d = Vectors.Shuffle((d ^ a).AsByte(), By16).AsUInt32();
        h = Vectors.Shuffle((h ^ e).AsByte(), By16).AsUInt32();
        c += d;
        g += h;
        b ^= c;
        f ^= g;
        b = (b << 12) | (b >>> 20);
        f = (f << 12) | (f >>> 20);
        a += b;
        e += f;
        d = Vectors.Shuffle((d ^ a).AsByte(), By8).AsUInt32();
        h = Vectors.Shuffle((h ^ e).AsByte(), By8).AsUInt32();
        c += d;
        g += h;
        b ^= c;
        f ^= g;
        b = (b << 7) | (b >>> 25);
        f = (f << 7) | (f >>> 25);
    }

    private static Vector128<byte> By16 =>
        Vector128.Create((byte)2, 3, 0, 1, 6, 7, 4, 5, 10, 11, 8, 9, 14, 15, 12, 13);

    private static Vector128<byte> By8 =>
        Vector128.Create((byte)3, 0, 1, 2, 7, 4, 5, 6, 11, 8, 9, 10, 15, 12, 13, 14);
}

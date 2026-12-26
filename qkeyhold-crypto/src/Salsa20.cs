using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace QKeyhold.Crypto;

/// <summary>
/// Salsa20/20 of D. J. Bernstein's specification. Its block number has 64 bits. The database format
/// uses it for the protected values only, which are short, so there is no form of 256 bits.
/// </summary>
internal sealed class Salsa20 : BlockCipherStream
{
    private const int NonceBytes = 8;

    private readonly VectorForm _form;

    /// <summary>Starts it.</summary>
    /// <param name="key">32 bytes.</param>
    /// <param name="nonce">8 bytes.</param>
    /// <param name="form">How to compute.</param>
    /// <param name="next">The first block.</param>
    internal Salsa20(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> nonce,
        VectorForm form,
        ulong next = 0
    )
        // One block less than the cipher has, so that the end is a number.
        : base(ulong.MaxValue, next)
    {
        Check(key, nonce, NonceBytes);
        _form = form;
        var state = State;
        (state[0], state[5], state[10], state[15]) = (
            Constants[0],
            Constants[1],
            Constants[2],
            Constants[3]
        );
        key[..16].CopyTo(MemoryMarshal.AsBytes(state.Slice(1, 4)));
        nonce.CopyTo(MemoryMarshal.AsBytes(state.Slice(6, 2)));
        key[16..].CopyTo(MemoryMarshal.AsBytes(state.Slice(11, 4)));
    }

    /// <inheritdoc/>
    protected override void XorBlocks(ulong number, Span<byte> bytes)
    {
        var state = State;
        for (; !bytes.IsEmpty; bytes = bytes[BlockBytes..])
        {
            (state[8], state[9]) = ((uint)number, (uint)(number >> 32));
            number++;
            if (_form == VectorForm.Plain)
            {
                XorPlain(state, Work, MemoryMarshal.Cast<byte, uint>(bytes[..BlockBytes]));
            }
            else
            {
                XorVector(state, MemoryMarshal.Cast<byte, Vector128<uint>>(bytes[..BlockBytes]));
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void XorPlain(ReadOnlySpan<uint> state, Span<uint> x, Span<uint> data)
    {
        state.CopyTo(x);
        for (var i = 0; i < 10; i++)
        {
            Quarter(ref x[0], ref x[4], ref x[8], ref x[12]);
            Quarter(ref x[5], ref x[9], ref x[13], ref x[1]);
            Quarter(ref x[10], ref x[14], ref x[2], ref x[6]);
            Quarter(ref x[15], ref x[3], ref x[7], ref x[11]);
            Quarter(ref x[0], ref x[1], ref x[2], ref x[3]);
            Quarter(ref x[5], ref x[6], ref x[7], ref x[4]);
            Quarter(ref x[10], ref x[11], ref x[8], ref x[9]);
            Quarter(ref x[15], ref x[12], ref x[13], ref x[14]);
        }
        for (var i = 0; i < data.Length; i++)
        {
            data[i] ^= x[i] + state[i];
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Quarter(ref uint a, ref uint b, ref uint c, ref uint d)
    {
        b ^= BitOperations.RotateLeft(a + d, 7);
        c ^= BitOperations.RotateLeft(b + a, 9);
        d ^= BitOperations.RotateLeft(c + b, 13);
        a ^= BitOperations.RotateLeft(d + c, 18);
    }

    /// <summary>One block. A vector is a diagonal of the state, which is a column of the rounds.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void XorVector(ReadOnlySpan<uint> state, Span<Vector128<uint>> data)
    {
        var rows = MemoryMarshal.Cast<uint, Vector128<uint>>(state);
        Vector128<uint> r0 = rows[0],
            r1 = rows[1],
            r2 = rows[2],
            r3 = rows[3];
        // a: 0 5 10 15; b: 4 9 14 3; c: 8 13 2 7; d: 12 1 6 11.
        Vector128<uint> a = Pick(r0, r1, r2, r3),
            b = Pick(r1, r2, r3, r0),
            c = Pick(r2, r3, r0, r1),
            d = Pick(r3, r0, r1, r2);
        for (var i = 0; i < 10; i++)
        {
            Quarter(ref a, ref b, ref c, ref d);
            // The rows: b and d change places.
            b = Vector128.Shuffle(b, Vector128.Create(3u, 0, 1, 2));
            c = Vector128.Shuffle(c, Vector128.Create(2u, 3, 0, 1));
            d = Vector128.Shuffle(d, Vector128.Create(1u, 2, 3, 0));
            Quarter(ref a, ref d, ref c, ref b);
            b = Vector128.Shuffle(b, Vector128.Create(1u, 2, 3, 0));
            c = Vector128.Shuffle(c, Vector128.Create(2u, 3, 0, 1));
            d = Vector128.Shuffle(d, Vector128.Create(3u, 0, 1, 2));
        }
        data[0] ^= Pick(a, d, c, b) + r0;
        data[1] ^= Pick(b, a, d, c) + r1;
        data[2] ^= Pick(c, b, a, d) + r2;
        data[3] ^= Pick(d, c, b, a) + r3;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Quarter(
        ref Vector128<uint> a,
        ref Vector128<uint> b,
        ref Vector128<uint> c,
        ref Vector128<uint> d
    )
    {
        b ^= RotateLeft(a + d, 7);
        c ^= RotateLeft(b + a, 9);
        d ^= RotateLeft(c + b, 13);
        a ^= RotateLeft(d + c, 18);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<uint> RotateLeft(Vector128<uint> value, [ConstantExpected] int bits) =>
        (value << bits) | (value >>> (32 - bits));

    /// <summary>Takes the first number of the first vector, the second of the second and so on.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<uint> Pick(
        Vector128<uint> first,
        Vector128<uint> second,
        Vector128<uint> third,
        Vector128<uint> fourth
    )
    {
        var even = Vector128.Create(uint.MaxValue, 0, uint.MaxValue, 0);
        var low = Vector128.Create(uint.MaxValue, uint.MaxValue, 0, 0);
        return Vector128.ConditionalSelect(
            low,
            Vector128.ConditionalSelect(even, first, second),
            Vector128.ConditionalSelect(even, third, fourth)
        );
    }
}

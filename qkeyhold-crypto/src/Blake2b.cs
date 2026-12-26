using System.Buffers.Binary;
using System.Numerics;

namespace QKeyhold.Crypto;

/// <summary>
/// BLAKE2b of RFC 7693 without a key. The state, the buffered input and the working words are in one
/// pinned array that <see cref="Dispose"/> clears. No branch and no table index depends on the input.
/// </summary>
internal sealed class Blake2b : IDisposable
{
    /// <summary>The longest hash in bytes.</summary>
    internal const int MostBytes = 64;

    private const int BlockBytes = 128;

    /// <summary>The order of the message words in each of the 12 rounds; the last two repeat.</summary>
    // csharpier-ignore
    private static ReadOnlySpan<byte> Order =>
        [
            0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15,
            14, 10, 4, 8, 9, 15, 13, 6, 1, 12, 0, 2, 11, 7, 5, 3,
            11, 8, 12, 0, 5, 2, 15, 13, 10, 14, 3, 6, 7, 1, 9, 4,
            7, 9, 3, 1, 13, 12, 11, 14, 2, 6, 5, 10, 4, 0, 15, 8,
            9, 0, 5, 7, 2, 4, 10, 15, 14, 1, 11, 12, 6, 8, 3, 13,
            2, 12, 6, 10, 0, 11, 8, 3, 4, 13, 7, 5, 15, 14, 1, 9,
            12, 5, 1, 15, 14, 13, 4, 10, 0, 7, 6, 3, 9, 2, 8, 11,
            13, 11, 7, 14, 12, 1, 3, 9, 5, 0, 15, 4, 8, 6, 2, 10,
            6, 15, 14, 9, 11, 3, 0, 8, 12, 2, 13, 7, 1, 4, 10, 5,
            10, 2, 8, 4, 7, 6, 1, 5, 15, 11, 9, 14, 3, 12, 13, 0,
            0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15,
            14, 10, 4, 8, 9, 15, 13, 6, 1, 12, 0, 2, 11, 7, 5, 3,
        ];

    private static ReadOnlySpan<ulong> Start =>
        [
            0x6A09E667F3BCC908,
            0xBB67AE8584CAA73B,
            0x3C6EF372FE94F82B,
            0xA54FF53A5F1D36F1,
            0x510E527FADE682D1,
            0x9B05688C2B3E6C1F,
            0x1F83D9ABFB41BD6B,
            0x5BE0CD19137E2179,
        ];

    /// <summary>8 words of state, 16 of work, 16 of buffered input.</summary>
    private readonly SecretWords _memory = new(40);

    private int _hashBytes;
    private int _buffered;
    private ulong _hashed;

    private Span<ulong> State => _memory.Words[..8];

    private Span<byte> Input => _memory.Bytes.Slice(24 * sizeof(ulong), BlockBytes);

    /// <summary>Hashes one piece.</summary>
    /// <param name="input">The piece.</param>
    /// <param name="hash">Receives the hash, whose length, 1 to 64 bytes, is part of it.</param>
    internal void Hash(ReadOnlySpan<byte> input, Span<byte> hash)
    {
        Begin(hash.Length);
        Add(input);
        End(hash);
    }

    /// <summary>Starts a hash and forgets the one before.</summary>
    /// <param name="hashBytes">The length of the hash, 1 to 64 bytes.</param>
    internal void Begin(int hashBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(hashBytes, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hashBytes, MostBytes);
        Start.CopyTo(State);
        State[0] ^= 0x01010000UL ^ (uint)hashBytes;
        (_hashBytes, _buffered, _hashed) = (hashBytes, 0, 0);
    }

    /// <summary>Adds input.</summary>
    internal void Add(ReadOnlySpan<byte> input)
    {
        while (!input.IsEmpty)
        {
            // The last block is marked, so a full one waits until more comes.
            if (_buffered == BlockBytes)
            {
                Compress(isLast: false);
                _buffered = 0;
            }
            var count = Math.Min(input.Length, BlockBytes - _buffered);
            input[..count].CopyTo(Input[_buffered..]);
            _buffered += count;
            _hashed += (uint)count;
            input = input[count..];
        }
    }

    /// <summary>Adds a number as 4 bytes, the lowest first.</summary>
    internal void Add(uint number)
    {
        Span<byte> bytes = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, number);
        Add(bytes);
    }

    /// <summary>Ends the hash.</summary>
    /// <param name="hash">As long as <see cref="Begin"/> was told.</param>
    internal void End(Span<byte> hash)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(hash.Length, _hashBytes);
        Input[_buffered..].Clear();
        Compress(isLast: true);
        _memory.Bytes[..hash.Length].CopyTo(hash);
    }

    public void Dispose() => _memory.Dispose();

    private void Compress(bool isLast)
    {
        var state = State;
        var v = _memory.Words.Slice(8, 16);
        var m = _memory.Words.Slice(24, 16);
        state.CopyTo(v);
        Start.CopyTo(v[8..]);
        // The RFC counts to 2^128; no input here comes near 2^64 bytes.
        v[12] ^= _hashed;
        v[14] ^= isLast ? ulong.MaxValue : 0;
        for (var at = 0; at < Order.Length; at += 16)
        {
            var order = Order.Slice(at, 16);
            Mix(v, 0, 4, 8, 12, m[order[0]], m[order[1]]);
            Mix(v, 1, 5, 9, 13, m[order[2]], m[order[3]]);
            Mix(v, 2, 6, 10, 14, m[order[4]], m[order[5]]);
            Mix(v, 3, 7, 11, 15, m[order[6]], m[order[7]]);
            Mix(v, 0, 5, 10, 15, m[order[8]], m[order[9]]);
            Mix(v, 1, 6, 11, 12, m[order[10]], m[order[11]]);
            Mix(v, 2, 7, 8, 13, m[order[12]], m[order[13]]);
            Mix(v, 3, 4, 9, 14, m[order[14]], m[order[15]]);
        }
        for (var i = 0; i < 8; i++)
        {
            state[i] ^= v[i] ^ v[i + 8];
        }
    }

    private static void Mix(Span<ulong> v, int a, int b, int c, int d, ulong x, ulong y)
    {
        v[a] += v[b] + x;
        v[d] = BitOperations.RotateRight(v[d] ^ v[a], 32);
        v[c] += v[d];
        v[b] = BitOperations.RotateRight(v[b] ^ v[c], 24);
        v[a] += v[b] + y;
        v[d] = BitOperations.RotateRight(v[d] ^ v[a], 16);
        v[c] += v[d];
        v[b] = BitOperations.RotateRight(v[b] ^ v[c], 63);
    }
}

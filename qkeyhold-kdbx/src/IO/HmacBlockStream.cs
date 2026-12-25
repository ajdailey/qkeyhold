using System.Buffers.Binary;
using System.Security.Cryptography;
using QKeyhold.Kdbx.Crypto;

namespace QKeyhold.Kdbx.IO;

/// <summary>The blocks of KDBX 4: encrypted, each with an HMAC under a key of its own.</summary>
/// <param name="source">The file after the header and its two checksums.</param>
/// <param name="keys">The keys, which stay the caller's.</param>
/// <param name="budget">Bounds the size of a block.</param>
internal sealed class HmacBlockStream(ByteReader source, DatabaseKeys keys, Budget budget)
    : BlockStream(source, budget)
{
    private readonly byte[] _expected = new byte[HMACSHA256.HashSizeInBytes];
    private ulong _index;

    protected override void ReadStart() => Source.ReadExactly(_expected);

    protected override bool Verify(ReadOnlySpan<byte> block)
    {
        Span<byte> start = stackalloc byte[sizeof(ulong) + sizeof(int)];
        BinaryPrimitives.WriteUInt64LittleEndian(start, _index);
        BinaryPrimitives.WriteInt32LittleEndian(start[sizeof(ulong)..], block.Length);
        var valid = keys.Verify(_index, start, block, _expected);
        _index++;
        return valid;
    }
}

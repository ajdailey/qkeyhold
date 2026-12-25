using System.Security.Cryptography;
using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx.IO;

/// <summary>
/// The blocks of KDBX 3.1: decrypted, each with its number and SHA-256. The last one has zeros in
/// place of the hash.
/// </summary>
/// <param name="source">The decrypted content after the start bytes.</param>
/// <param name="budget">Bounds the size of a block.</param>
internal sealed class HashedBlockStream(ByteReader source, Budget budget)
    : BlockStream(source, budget)
{
    private readonly byte[] _expected = new byte[SHA256.HashSizeInBytes];
    private int _index;

    protected override void ReadStart()
    {
        if (Source.ReadInt32() != _index)
        {
            throw new KdbxException(DatabaseError.DamagedContent);
        }
        _index++;
        Source.ReadExactly(_expected);
    }

    protected override bool Verify(ReadOnlySpan<byte> block)
    {
        Span<byte> actual = stackalloc byte[SHA256.HashSizeInBytes];
        actual.Clear();
        if (block.Length > 0)
        {
            SHA256.HashData(block, actual);
        }
        return CryptographicOperations.FixedTimeEquals(actual, _expected);
    }
}

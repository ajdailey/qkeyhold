using System.Buffers.Binary;
using System.Security.Cryptography;
using QKeyhold.Core.Security;

namespace QKeyhold.Kdbx.Crypto;

/// <summary>The keys of one file, computed from its master seed and the derived key.</summary>
internal sealed class DatabaseKeys : IDisposable
{
    /// <summary>The number that stands for the header in place of a block's number.</summary>
    internal const ulong Header = ulong.MaxValue;

    private readonly SecretBytes _hmac = new(SHA512.HashSizeInBytes);

    /// <summary>Computes the keys.</summary>
    /// <param name="masterSeed">The seed in the header.</param>
    /// <param name="derived">The result of the key derivation.</param>
    internal DatabaseKeys(ReadOnlySpan<byte> masterSeed, SecretBytes derived)
    {
        using var joined = new SecretBytes(masterSeed.Length + derived.Length + 1);
        masterSeed.CopyTo(joined.Span);
        derived.Span.CopyTo(joined.Span[masterSeed.Length..]);
        SHA256.HashData(joined.Span[..^1], Cipher.Span);
        joined.Span[^1] = 1;
        SHA512.HashData(joined.Span, _hmac.Span);
    }

    /// <summary>The key of the content, 256 bits.</summary>
    internal SecretBytes Cipher { get; } = new(SHA256.HashSizeInBytes);

    /// <summary>Checks an HMAC-SHA-256 in constant time.</summary>
    /// <param name="index">The number of the block, or <see cref="Header"/>.</param>
    /// <param name="start">The first part of the data.</param>
    /// <param name="data">The rest of the data.</param>
    /// <param name="expected">The HMAC in the file.</param>
    internal bool Verify(
        ulong index,
        ReadOnlySpan<byte> start,
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> expected
    )
    {
        Span<byte> actual = stackalloc byte[HMACSHA256.HashSizeInBytes];
        Sign(index, start, data, actual);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>Computes an HMAC-SHA-256.</summary>
    /// <param name="index">The number of the block, or <see cref="Header"/>.</param>
    /// <param name="start">The first part of the data.</param>
    /// <param name="data">The rest of the data.</param>
    /// <param name="target">Receives the HMAC.</param>
    internal void Sign(
        ulong index,
        ReadOnlySpan<byte> start,
        ReadOnlySpan<byte> data,
        Span<byte> target
    )
    {
        using var input = new SecretBytes(sizeof(ulong) + _hmac.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(input.Span, index);
        _hmac.Span.CopyTo(input.Span[sizeof(ulong)..]);
        using var key = new SecretBytes(SHA512.HashSizeInBytes);
        SHA512.HashData(input.Span, key.Span);
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key.Span);
        hmac.AppendData(start);
        hmac.AppendData(data);
        hmac.GetHashAndReset(target);
    }

    public void Dispose()
    {
        Cipher.Dispose();
        _hmac.Dispose();
    }
}

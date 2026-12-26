using System.Security.Cryptography;
using QKeyhold.Core.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Crypto;

/// <summary>Starts the key stream of the protected values, which runs in document order.</summary>
internal static class InnerCipher
{
    private const int KeyBytes = 32;

    /// <summary>Starts it.</summary>
    /// <param name="ciphers">Has both ciphers.</param>
    /// <param name="kind">The number in the file: 2 is Salsa20, 3 is ChaCha20.</param>
    /// <param name="key">The key in the file.</param>
    internal static IStreamCipher Start(
        IStreamCiphers ciphers,
        InnerCipherKind kind,
        ReadOnlySpan<byte> key
    )
    {
        using var hash = new SecretBytes(SHA512.HashSizeInBytes);
        switch (kind)
        {
            case InnerCipherKind.Salsa20:
                SHA256.HashData(key, hash.Span);
                return ciphers.Salsa20(
                    hash.Span[..KeyBytes],
                    [0xE8, 0x30, 0x09, 0x4B, 0x97, 0x20, 0x5D, 0x2A]
                );
            case InnerCipherKind.ChaCha20:
                SHA512.HashData(key, hash.Span);
                return ciphers.ChaCha20(hash.Span[..KeyBytes], hash.Span.Slice(KeyBytes, 12));
            default:
                throw new KdbxException(DatabaseError.UnsupportedInnerCipher);
        }
    }
}

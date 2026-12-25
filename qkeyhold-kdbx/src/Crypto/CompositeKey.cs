using System.Buffers;
using System.Security.Cryptography;
using System.Text.Unicode;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;

namespace QKeyhold.Kdbx.Crypto;

/// <summary>Joins password and key file into the input of the key derivation.</summary>
internal static class CompositeKey
{
    /// <summary>
    /// Returns the SHA-256 of the parts that are there: the SHA-256 of the password in UTF-8, then
    /// the key of the key file.
    /// </summary>
    /// <param name="credentials">The parts.</param>
    /// <param name="cancel">Ends the reading of a key file.</param>
    /// <exception cref="KdbxException">
    /// There is no part, the password is no valid text, or the key file has no usable key.
    /// </exception>
    internal static SecretBytes Create(DatabaseCredentials credentials, CancellationToken cancel)
    {
        if (credentials is { Password: null, KeyFile: null })
        {
            throw new KdbxException(DatabaseError.NoCredentials);
        }
        using var parts = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var key = new SecretBytes(SHA256.HashSizeInBytes);
        if (credentials.Password is { } password)
        {
            // No character needs more than 3 bytes for each half.
            using var bytes = new SecretBytes(checked(3 * password.Span.Length));
            // Half a character is refused: replaced by a mark, two passwords would give one key.
            if (
                Utf8.FromUtf16(
                    password.Span,
                    bytes.Span,
                    out _,
                    out var length,
                    replaceInvalidSequences: false
                ) != OperationStatus.Done
            )
            {
                throw new KdbxException(DatabaseError.UnpairedSurrogate);
            }
            SHA256.HashData(bytes.Span[..length], key.Span);
            parts.AppendData(key.Span);
        }
        if (credentials.KeyFile is { } keyFile)
        {
            using var part = KeyFile.ReadKey(keyFile, cancel);
            parts.AppendData(part.Span);
        }
        parts.GetHashAndReset(key.Span);
        return new SecretBytes(key.Span);
    }
}

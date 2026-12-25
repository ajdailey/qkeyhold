using System.Security.Cryptography;
using System.Text;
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
    internal static SecretBytes Create(DatabaseCredentials credentials)
    {
        using var parts = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var key = new SecretBytes(SHA256.HashSizeInBytes);
        if (credentials.Password is { } password)
        {
            using var bytes = new SecretBytes(Encoding.UTF8.GetByteCount(password.Span));
            Encoding.UTF8.GetBytes(password.Span, bytes.Span);
            SHA256.HashData(bytes.Span, key.Span);
            parts.AppendData(key.Span);
        }
        if (credentials.KeyFile is { } keyFile)
        {
            using var part = KeyFile.ReadKey(keyFile);
            parts.AppendData(part.Span);
        }
        parts.GetHashAndReset(key.Span);
        return new SecretBytes(key.Span);
    }
}

using System.Security.Cryptography;

namespace QKeyhold.Kdbx.IO;

/// <summary>
/// Decrypts the content of a database encrypted with AES. <see cref="CryptoStream"/> does not
/// dispose its transform, which holds the key.
/// </summary>
/// <param name="source">The encrypted data, which stays the caller's.</param>
/// <param name="transform">The decryption; disposed with the stream.</param>
internal sealed class AesStream(Stream source, ICryptoTransform transform)
    : CryptoStream(source, transform, CryptoStreamMode.Read, leaveOpen: true)
{
    private readonly ICryptoTransform _transform = transform;

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _transform.Dispose();
        }
    }
}

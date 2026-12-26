using System.Security.Cryptography;

namespace QKeyhold.Kdbx.IO;

/// <summary>Decrypts the content of a database encrypted with AES.</summary>
/// <remarks>
/// <see cref="CryptoStream"/> reads into an array here. Its method for a span takes an array from the
/// shared pool and gives it back with the decrypted bytes in it. It does not dispose its transform
/// either, which holds the key.
/// </remarks>
/// <param name="source">The encrypted data, which stays the caller's.</param>
/// <param name="transform">The decryption; disposed with the stream.</param>
internal sealed class AesStream(Stream source, ICryptoTransform transform) : ReadOnlyStream
{
    private readonly byte[] _part = GC.AllocateArray<byte>(1 << 14, pinned: true);

    private readonly CryptoStream _decrypted = new(
        source,
        transform,
        CryptoStreamMode.Read,
        leaveOpen: true
    );

    public override int Read(Span<byte> buffer)
    {
        var count = _decrypted.Read(_part, 0, Math.Min(buffer.Length, _part.Length));
        _part.AsSpan(0, count).CopyTo(buffer);
        return count;
    }

    protected override void Dispose(bool disposing)
    {
        CryptographicOperations.ZeroMemory(_part);
        if (disposing)
        {
            _decrypted.Dispose();
            transform.Dispose();
        }
        base.Dispose(disposing);
    }
}

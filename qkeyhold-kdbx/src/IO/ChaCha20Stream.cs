using QKeyhold.Kdbx.Crypto;

namespace QKeyhold.Kdbx.IO;

/// <summary>Decrypts the content of a database encrypted with ChaCha20.</summary>
/// <param name="source">The encrypted data, which stays the caller's.</param>
/// <param name="cipher">The cipher at its start; disposed with the stream.</param>
internal sealed class ChaCha20Stream(Stream source, StreamCipher cipher) : ReadOnlyStream
{
    public override int Read(Span<byte> buffer)
    {
        var count = source.Read(buffer);
        cipher.Process(buffer[..count]);
        return count;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            cipher.Dispose();
        }
        base.Dispose(disposing);
    }
}

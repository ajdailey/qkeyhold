using System.Security.Cryptography;
using QKeyhold.Core.Cryptography;

namespace QKeyhold.Kdbx.IO;

/// <summary>Collects content in a buffer that is cleared, and encrypts it in parts.</summary>
/// <param name="next">Receives the encrypted bytes; stays the caller's.</param>
internal abstract class EncryptionStream(WriteOnlyStream next) : WriteOnlyStream
{
    /// <summary>A multiple of the block of AES.</summary>
    protected const int PartBytes = 1 << 16;

    private readonly byte[] _part = GC.AllocateArray<byte>(PartBytes, pinned: true);
    private int _held;

    /// <summary>The next step.</summary>
    protected WriteOnlyStream Next { get; } = next;

    /// <summary>Tells whether the buffer is zero, for tests.</summary>
    internal bool IsCleared => !_part.AsSpan().ContainsAnyExcept((byte)0);

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        while (buffer.Length > 0)
        {
            var count = Math.Min(buffer.Length, PartBytes - _held);
            buffer[..count].CopyTo(_part.AsSpan(_held));
            buffer = buffer[count..];
            _held += count;
            if (_held == PartBytes)
            {
                Encrypt(_part, PartBytes);
                _held = 0;
            }
        }
    }

    internal override void Complete()
    {
        EncryptLast(_part, _held);
        Next.Complete();
    }

    /// <summary>Encrypts a whole part and hands it on.</summary>
    protected abstract void Encrypt(byte[] part, int count);

    /// <summary>Encrypts the rest, which can be empty, and hands it on.</summary>
    protected abstract void EncryptLast(byte[] part, int count);

    protected override void Dispose(bool disposing)
    {
        CryptographicOperations.ZeroMemory(_part);
        base.Dispose(disposing);
    }
}

/// <summary>Encrypts with AES in CBC mode and the padding of PKCS #7.</summary>
/// <param name="next">Receives the encrypted bytes.</param>
/// <param name="transform">The encryption; disposed with the stream.</param>
internal sealed class AesEncryptionStream(WriteOnlyStream next, ICryptoTransform transform)
    : EncryptionStream(next)
{
    private readonly byte[] _encrypted = new byte[PartBytes];

    protected override void Encrypt(byte[] part, int count) =>
        Next.Write(_encrypted, 0, transform.TransformBlock(part, 0, count, _encrypted, 0));

    protected override void EncryptLast(byte[] part, int count) =>
        Next.Write(transform.TransformFinalBlock(part, 0, count));

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            transform.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Encrypts with ChaCha20.</summary>
/// <param name="next">Receives the encrypted bytes.</param>
/// <param name="cipher">The cipher at its start; disposed with the stream.</param>
internal sealed class ChaCha20EncryptionStream(WriteOnlyStream next, IStreamCipher cipher)
    : EncryptionStream(next)
{
    protected override void Encrypt(byte[] part, int count)
    {
        cipher.Process(part.AsSpan(0, count));
        Next.Write(part, 0, count);
    }

    protected override void EncryptLast(byte[] part, int count) => Encrypt(part, count);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            cipher.Dispose();
        }
        base.Dispose(disposing);
    }
}

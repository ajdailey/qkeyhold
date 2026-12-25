using System.Security.Cryptography;

namespace QKeyhold.Core.Security;

/// <summary>
/// A key, the content of a key file or other secret bytes. Whoever receives them disposes them,
/// which clears them. The array is pinned, so the garbage collector leaves no copy behind when it
/// moves objects.
/// </summary>
/// <remarks>
/// One owner: a single thread reads and disposes it. A dispose during a read on another thread gives
/// zeros without an error. The owner holds it in a <c>using</c> while it uses <see cref="Span"/>, or
/// the garbage collector can clear the bytes in the middle.
/// </remarks>
public sealed class SecretBytes : IDisposable
{
    private readonly byte[] _bytes;
    private bool _disposed;

    /// <summary>Creates zeros to be filled in through <see cref="Span"/>.</summary>
    /// <param name="length">The number of bytes.</param>
    public SecretBytes(int length) => _bytes = GC.AllocateArray<byte>(length, pinned: true);

    /// <summary>Copies bytes; the caller clears its own.</summary>
    /// <param name="bytes">The bytes.</param>
    public SecretBytes(ReadOnlySpan<byte> bytes)
        : this(bytes.Length) => bytes.CopyTo(_bytes);

    /// <summary>Clears bytes whose receiver did not dispose them.</summary>
    ~SecretBytes() => CryptographicOperations.ZeroMemory(_bytes);

    /// <summary>The number of bytes.</summary>
    public int Length => _bytes.Length;

    /// <summary>The bytes, until the object is disposed.</summary>
    /// <exception cref="ObjectDisposedException">They were cleared.</exception>
    public Span<byte> Span
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _bytes;
        }
    }

    /// <summary>Never the bytes.</summary>
    public override string ToString() => "(secret)";

    /// <summary>Clears the bytes. Callable more than once.</summary>
    public void Dispose()
    {
        _disposed = true;
        CryptographicOperations.ZeroMemory(_bytes);
        GC.SuppressFinalize(this);
    }
}

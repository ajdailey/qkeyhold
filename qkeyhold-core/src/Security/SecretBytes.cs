using System.Security.Cryptography;

namespace QKeyhold.Core.Security;

/// <summary>
/// A key, the content of a key file or other secret bytes. Whoever receives them disposes them,
/// which clears them. The array is pinned, so the garbage collector leaves no copy behind when it
/// moves objects.
/// </summary>
/// <remarks>
/// One owner: a single thread reads and disposes it. A dispose during a read on another thread gives
/// zeros without an error; only <see cref="Copy"/> is safe against that. The owner holds it in a
/// <c>using</c> while it uses <see cref="Span"/>, or the garbage collector can clear the bytes in the
/// middle.
/// </remarks>
public sealed class SecretBytes : IDisposable
{
    private readonly byte[] _bytes;

    /// <summary>Guards the clearing against <see cref="Copy"/>.</summary>
    private readonly Lock _gate = new();
    private volatile bool _disposed;

    /// <summary>
    /// Gives each new array to a test, which later checks that it was cleared; null in the program.
    /// </summary>
    internal static AsyncLocal<Action<byte[]>?> Made { get; } = new();

    /// <summary>Creates zeros to be filled in through <see cref="Span"/>.</summary>
    /// <param name="length">The number of bytes.</param>
    public SecretBytes(int length)
    {
        _bytes = GC.AllocateArray<byte>(length, pinned: true);
        Made.Value?.Invoke(_bytes);
    }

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

    /// <summary>
    /// The bytes for asynchronous code. The check is made here only, not when the memory is used: the
    /// owner disposes the object after the last read into it has ended, a canceled one included.
    /// </summary>
    /// <exception cref="ObjectDisposedException">They were cleared.</exception>
    public Memory<byte> Memory
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _bytes;
        }
    }

    /// <summary>
    /// Copies the bytes; the caller disposes the copy. A dispose on another thread meanwhile gives the
    /// whole copy or the exception, on every processor.
    /// </summary>
    /// <exception cref="ObjectDisposedException">They were cleared.</exception>
    public SecretBytes Copy()
    {
        lock (_gate)
        {
            var copy = new SecretBytes(Span);
            // Keeps the finalizer from clearing them in the middle.
            GC.KeepAlive(this);
            return copy;
        }
    }

    /// <summary>Never the bytes.</summary>
    public override string ToString() => "(secret)";

    /// <summary>Clears the bytes. Callable more than once.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            CryptographicOperations.ZeroMemory(_bytes);
        }
        GC.SuppressFinalize(this);
    }
}

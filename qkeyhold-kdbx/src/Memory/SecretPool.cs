using System.Security.Cryptography;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Memory;

/// <summary>
/// Holds the values of one database in pinned arrays and clears them all on <see cref="Dispose"/>.
/// One pool in place of a disposable object for each value keeps a database with a million fields
/// cheap. One thread fills it; then any thread may read and dispose.
/// </summary>
/// <param name="budget">Learns of the memory taken.</param>
internal sealed class SecretPool(Budget budget) : IDisposable
{
    private const int ChunkBytes = 1 << 16;

    private readonly List<byte[]> _chunks = [];
    private Memory<byte> _free;

    /// <summary>Guards the two fields below. No other code runs while it is held.</summary>
    private readonly Lock _gate = new();
    private int _reads;
    private bool _isDisposed;

    /// <summary>Clears the values when nobody disposed the pool.</summary>
    ~SecretPool()
    {
        // An object finalized later can still hold a value; its read has to fail, not give zeros.
        _isDisposed = true;
        Clear();
    }

    /// <summary>Tells whether every byte is zero, for tests.</summary>
    internal bool IsCleared =>
        _chunks.TrueForAll(chunk => !chunk.AsSpan().ContainsAnyExcept((byte)0));

    /// <summary>Keeps a copy of the buffer's bytes and empties the buffer.</summary>
    /// <param name="buffer">The value.</param>
    /// <param name="isProtected">Whether the file marks it as protected.</param>
    internal SecretValue Take(SecretBuffer buffer, bool isProtected)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        budget.Retain(ModelSize.Value);
        var target = Reserve(buffer.Length);
        buffer.Span.CopyTo(target.Span);
        buffer.Clear();
        return new SecretValue(this, target, isProtected);
    }

    /// <summary>
    /// Gives bytes of the pool to a function. A dispose meanwhile, on this thread or another, leaves
    /// them whole until the last function has returned. To wait for that in the dispose instead
    /// could wait forever for a function that waits for the disposing thread.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The pool was disposed before the call.</exception>
    internal T Read<T>(ReadOnlyMemory<byte> bytes, SecretRead<T> read)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            _reads++;
        }
        try
        {
            return read(bytes.Span);
        }
        finally
        {
            // Also keeps the pool from being finalized while the function runs.
            bool isLast;
            lock (_gate)
            {
                _reads--;
                isLast = _isDisposed && _reads == 0;
            }
            if (isLast)
            {
                Clear();
            }
        }
    }

    /// <summary>
    /// Ends all reading and clears the values: at once, or when the last <see cref="Read"/> that is
    /// running returns. It never waits.
    /// </summary>
    public void Dispose()
    {
        bool isUnread;
        lock (_gate)
        {
            _isDisposed = true;
            isUnread = _reads == 0;
        }
        if (isUnread)
        {
            Clear();
        }
        GC.SuppressFinalize(this);
    }

    private Memory<byte> Reserve(int length)
    {
        // A large value gets an array of its own, so little of a chunk is wasted.
        if (length > ChunkBytes / 4)
        {
            return Allocate(length);
        }
        if (length > _free.Length)
        {
            _free = Allocate(ChunkBytes);
        }
        var taken = _free[..length];
        _free = _free[length..];
        return taken;
    }

    private Memory<byte> Allocate(int length)
    {
        budget.Retain(length);
        var chunk = GC.AllocateArray<byte>(length, pinned: true);
        _chunks.Add(chunk);
        return chunk;
    }

    private void Clear()
    {
        foreach (var chunk in _chunks)
        {
            CryptographicOperations.ZeroMemory(chunk);
        }
    }
}

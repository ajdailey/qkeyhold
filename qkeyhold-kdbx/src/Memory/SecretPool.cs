using System.Security.Cryptography;
using System.Text.Unicode;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Memory;

/// <summary>
/// Holds the values of one database in pinned arrays and clears them all on <see cref="Dispose"/>.
/// One pool in place of a disposable object for each value keeps a database with a million fields
/// cheap. One thread at a time adds values; any thread may read and dispose meanwhile.
/// </summary>
/// <param name="budget">Learns of the memory taken.</param>
internal sealed class SecretPool(Budget budget) : IDisposable
{
    private const int ChunkBytes = 1 << 16;

    private readonly List<byte[]> _chunks = [];
    private Memory<byte> _free;

    /// <summary>
    /// Guards the two fields below, and a new value against the clearing. No code of a caller runs while
    /// it is held.
    /// </summary>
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

    /// <summary>Whether the pool was disposed.</summary>
    internal bool IsDisposed
    {
        get
        {
            lock (_gate)
            {
                return _isDisposed;
            }
        }
    }

    /// <summary>Tells whether every byte is zero, for tests.</summary>
    internal bool IsCleared =>
        _chunks.TrueForAll(chunk => !chunk.AsSpan().ContainsAnyExcept((byte)0));

    /// <summary>Keeps a copy of the buffer's bytes and empties the buffer.</summary>
    /// <param name="buffer">The value.</param>
    /// <param name="isProtected">Whether the file marks it as protected.</param>
    /// <exception cref="ObjectDisposedException">The pool was disposed; the buffer is as it was.</exception>
    internal SecretValue Take(SecretBuffer buffer, bool isProtected)
    {
        Memory<byte> target;
        // A value that comes in while another thread disposes would miss the clearing.
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            budget.Retain(ModelSize.Value);
            target = Reserve(buffer.Length);
            buffer.Span.CopyTo(target.Span);
        }
        buffer.Clear();
        return new SecretValue(this, target, isProtected);
    }

    /// <summary>The limits for what an edit adds to the model.</summary>
    internal Budget Budget => budget;

    /// <summary>Notes the state before an edit.</summary>
    internal Mark Start()
    {
        lock (_gate)
        {
            return new Mark(_chunks.Count, _free, budget.Retained);
        }
    }

    /// <summary>
    /// Clears and releases every value taken since a mark, which nothing may refer to any more, and
    /// gives their memory back.
    /// </summary>
    internal void Undo(Mark mark)
    {
        lock (_gate)
        {
            // Another thread clears all of them.
            if (_isDisposed)
            {
                return;
            }
            foreach (var chunk in _chunks.Skip(mark.Chunks))
            {
                CryptographicOperations.ZeroMemory(chunk);
            }
            _chunks.RemoveRange(mark.Chunks, _chunks.Count - mark.Chunks);
            CryptographicOperations.ZeroMemory(mark.Free.Span);
            _free = mark.Free;
            budget.Retained = mark.Retained;
        }
    }

    /// <summary>A state of the pool.</summary>
    /// <param name="Chunks">The number of arrays.</param>
    /// <param name="Free">The free part of the last one.</param>
    /// <param name="Retained">What was left of the memory.</param>
    internal readonly record struct Mark(int Chunks, Memory<byte> Free, long Retained);

    /// <summary>
    /// Gives bytes of the pool to a function. A dispose meanwhile, on this thread or another, leaves
    /// them whole until the last function has returned. To wait for that in the dispose instead
    /// could wait forever for a function that waits for the disposing thread.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The pool was disposed before the call.</exception>
    internal T Read<T>(ReadOnlyMemory<byte> bytes, SecretRead<T> read)
    {
        Enter();
        try
        {
            return read(bytes.Span);
        }
        finally
        {
            Leave();
        }
    }

    /// <summary>Decodes the start of a text, as much as the target has room for.</summary>
    /// <param name="bytes">The text in UTF-8.</param>
    /// <param name="target">Receives whole characters; the caller clears it.</param>
    /// <returns>The number of UTF-16 units.</returns>
    /// <exception cref="ObjectDisposedException">The pool was disposed before the call.</exception>
    internal int Decode(ReadOnlyMemory<byte> bytes, Span<char> target)
    {
        Enter();
        try
        {
            Utf8.ToUtf16(bytes.Span, target, out _, out var written);
            return written;
        }
        finally
        {
            Leave();
        }
    }

    /// <summary>Keeps the values whole until <see cref="Leave"/>.</summary>
    private void Enter()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            _reads++;
        }
    }

    /// <summary>Ends a read, and clears the values when a dispose waits for it.</summary>
    private void Leave()
    {
        // Also keeps the pool from being finalized during the read.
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

    /// <summary>The size of the array a value needs, or 0 when it fits into the free part.</summary>
    /// <param name="length">The length of the value.</param>
    /// <param name="free">The length of the free part.</param>
    internal static int NewArray(int length, int free) =>
        // A large value gets an array of its own, so little of a chunk is wasted.
        length > ChunkBytes / 4
            ? length
        : length > free ? ChunkBytes
        : 0;

    private Memory<byte> Reserve(int length)
    {
        var size = NewArray(length, _free.Length);
        if (length > 0 && size == length)
        {
            return Allocate(length);
        }
        if (size > 0)
        {
            _free = Allocate(size);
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

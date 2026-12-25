using System.Security.Cryptography;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Memory;

/// <summary>
/// Holds the values of one database in pinned arrays and clears them all on <see cref="Dispose"/>.
/// One pool in place of a disposable object for each value keeps a database with a million fields
/// cheap.
/// </summary>
internal sealed class SecretPool : IDisposable
{
    private const int ChunkBytes = 1 << 16;

    private readonly List<byte[]> _chunks = [];
    private Memory<byte> _free;

    /// <summary>Clears the values when nobody disposed the pool.</summary>
    ~SecretPool() => Clear();

    /// <summary>True once the values are cleared.</summary>
    internal bool IsDisposed { get; private set; }

    /// <summary>Keeps a copy of the buffer's bytes and empties the buffer.</summary>
    /// <param name="buffer">The value.</param>
    /// <param name="isProtected">Whether the file marks it as protected.</param>
    internal SecretValue Take(SecretBuffer buffer, bool isProtected)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        var target = Reserve(buffer.Length);
        buffer.Span.CopyTo(target.Span);
        buffer.Clear();
        return new SecretValue(this, target, isProtected);
    }

    public void Dispose()
    {
        IsDisposed = true;
        Clear();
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

using System.Security.Cryptography;

namespace QKeyhold.Kdbx.IO;

/// <summary>
/// A growing buffer for decrypted bytes. It is pinned, and each array it leaves is cleared. One
/// buffer serves many values: <see cref="Clear"/> empties it.
/// </summary>
internal sealed class SecretBuffer : IDisposable
{
    private const int Smallest = 1 << 12;

    /// <summary>A larger array is let go once its value is done.</summary>
    private const int Kept = 1 << 20;

    private byte[] _bytes = [];

    /// <summary>The number of bytes held.</summary>
    internal int Length { get; private set; }

    /// <summary>The bytes held.</summary>
    internal Span<byte> Span => _bytes.AsSpan(0, Length);

    /// <summary>The bytes held, valid until the next change.</summary>
    internal ReadOnlyMemory<byte> Memory => _bytes.AsMemory(0, Length);

    /// <summary>Room behind the bytes held, at least one byte and at least the size asked for.</summary>
    internal Span<byte> GetSpan(int size = 1)
    {
        var needed = checked(Length + size);
        if (needed > _bytes.Length)
        {
            // Doubling could pass the largest array; the limits of the reader end long before.
            var next = Math.Max(Smallest, (int)Math.Min(Array.MaxLength, 2L * _bytes.Length));
            var grown = GC.AllocateUninitializedArray<byte>(Math.Max(next, needed), pinned: true);
            Span.CopyTo(grown);
            CryptographicOperations.ZeroMemory(_bytes);
            _bytes = grown;
        }
        return _bytes.AsSpan(Length);
    }

    /// <summary>Adds bytes written to the room.</summary>
    internal void Advance(int count) => Length += count;

    /// <summary>Clears and drops the bytes behind a length.</summary>
    internal void Truncate(int length)
    {
        CryptographicOperations.ZeroMemory(Span[length..]);
        Length = length;
    }

    /// <summary>The bytes held as a stream, valid until the next change.</summary>
    internal MemoryStream AsStream() => new(_bytes, 0, Length, writable: false);

    /// <summary>
    /// Clears the bytes held and empties the buffer. Bytes written to the room and not added, as
    /// after a failed read, stay until <see cref="Dispose"/>.
    /// </summary>
    internal void Clear()
    {
        if (_bytes.Length > Kept)
        {
            Dispose();
            return;
        }
        CryptographicOperations.ZeroMemory(Span);
        Length = 0;
    }

    /// <summary>Clears the whole array. The buffer is empty then and can be used again.</summary>
    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(_bytes);
        _bytes = [];
        Length = 0;
    }
}

using System.Security.Cryptography;
using QKeyhold.Kdbx.Memory;

namespace QKeyhold.Kdbx.IO;

/// <summary>
/// Collects the content of a file, inner header and document, in a buffer that is cleared. The writers
/// count against the limits of the reader what it will count, so a file that could not be opened
/// again is not finished.
/// </summary>
/// <param name="next">The first step of the write; stays the caller's.</param>
/// <param name="budget">Bounds the bytes and ends the write on a cancel.</param>
internal sealed class ContentOutput(WriteOnlyStream next, Budget budget) : IDisposable
{
    private const int PartBytes = 1 << 16;

    private readonly byte[] _part = GC.AllocateArray<byte>(PartBytes, pinned: true);
    private int _held;
    private long _passed;

    /// <summary>The limits.</summary>
    internal Budget Budget { get; } = budget;

    /// <summary>Counts the values as the reader will keep them.</summary>
    internal PoolCount Pool { get; } = new(budget);

    /// <summary>Tells whether the buffer is zero, for tests.</summary>
    internal bool IsCleared => !_part.AsSpan().ContainsAnyExcept((byte)0);

    /// <summary>The bytes written so far.</summary>
    internal long Total => _passed + _held;

    internal void Write(ReadOnlySpan<byte> bytes)
    {
        while (bytes.Length > 0)
        {
            var count = Math.Min(bytes.Length, PartBytes);
            bytes[..count].CopyTo(GetSpan(count));
            Advance(count);
            bytes = bytes[count..];
        }
    }

    /// <summary>Room for bytes the caller writes in place.</summary>
    /// <param name="size">At most <see cref="PartBytes"/>.</param>
    internal Span<byte> GetSpan(int size)
    {
        if (size > PartBytes - _held)
        {
            Flush();
        }
        return _part.AsSpan(_held);
    }

    /// <summary>Adds bytes written to the room.</summary>
    internal void Advance(int count) => _held += count;

    /// <summary>Hands on what is held and ends the file.</summary>
    internal void Complete()
    {
        Flush();
        next.Complete();
    }

    public void Dispose() => CryptographicOperations.ZeroMemory(_part);

    private void Flush()
    {
        Budget.StartStep();
        Budget.SpendBytes(_held);
        next.Write(_part.AsSpan(0, _held));
        _passed += _held;
        _held = 0;
    }
}

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using QKeyhold.Core.Cryptography;

namespace QKeyhold.Crypto;

/// <summary>
/// Turns blocks of 64 bytes into a key stream. The key, the working numbers and the unused bytes are in
/// one pinned array that <see cref="Dispose"/> clears.
/// </summary>
/// <remarks>
/// A stream of cleared numbers is one that everybody can compute. The key is therefore cleared only
/// while no part is computed, and a call that meets a dispose gives out nothing.
/// </remarks>
internal abstract class BlockCipherStream : IStreamCipher
{
    internal const int KeyBytes = 32;

    protected const int BlockBytes = 64;

    /// <summary>The most bytes a dispose on another thread waits for.</summary>
    internal const int PartBytes = 1 << 16;

    /// <summary>The first four numbers for a key of 32 bytes, "expand 32-byte k".</summary>
    protected static ReadOnlySpan<uint> Constants =>
        [0x61707865, 0x3320646E, 0x79622D32, 0x6B206574];

    /// <summary>The state, the working numbers and the last block, 8 words each.</summary>
    private readonly SecretWords _memory;

    /// <summary>The first block number the cipher does not have.</summary>
    private readonly ulong _end;

    /// <summary>Held while the memory is in use or being cleared.</summary>
    private readonly Lock _gate = new();

    private ulong _next;
    private int _unused;

    /// <summary>Set before the gate is taken, so that a long call ends after its part.</summary>
    private volatile bool _disposed;

    /// <summary>Creates the stream; the derived class fills <see cref="State"/>.</summary>
    /// <param name="end">The first block number the cipher does not have.</param>
    /// <param name="next">The first block; 0 but in tests.</param>
    protected BlockCipherStream(ulong end, ulong next)
    {
        _memory = new SecretWords(24);
        _end = end;
        _next = next;
    }

    /// <summary>16 numbers with the key, the nonce and room for the block number.</summary>
    protected Span<uint> State => MemoryMarshal.Cast<ulong, uint>(_memory.Words[..8]);

    /// <summary>16 numbers for the work on a block.</summary>
    protected Span<uint> Work => MemoryMarshal.Cast<ulong, uint>(_memory.Words.Slice(8, 8));

    /// <summary>Whether a dispose has begun, for the tests.</summary>
    internal bool IsDisposed => _disposed;

    /// <summary>Runs after each part inside <see cref="Process"/>, for the tests.</summary>
    internal Action? PartEnds { get; set; }

    private Span<byte> Last => _memory.Bytes[(2 * BlockBytes)..];

    /// <summary>Checks the lengths before the key is copied.</summary>
    protected static void Check(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, int nonceBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(key.Length, KeyBytes, nameof(key));
        ArgumentOutOfRangeException.ThrowIfNotEqual(nonce.Length, nonceBytes, nameof(nonce));
    }

    /// <inheritdoc/>
    public void Process(Span<byte> bytes)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            CheckLength(bytes.Length);
            for (var rest = bytes; !rest.IsEmpty; )
            {
                var part = rest[..Math.Min(rest.Length, PartBytes)];
                ProcessPart(part);
                rest = rest[part.Length..];
                PartEnds?.Invoke();
                if (_disposed)
                {
                    // Neither a half result nor the caller's text in its place.
                    CryptographicOperations.ZeroMemory(bytes);
                    ObjectDisposedException.ThrowIf(_disposed, this);
                }
            }
        }
    }

    /// <summary>Clears the key, after the part another thread computes.</summary>
    public void Dispose()
    {
        _disposed = true;
        lock (_gate)
        {
            _memory.Dispose();
        }
    }

    /// <summary>Encrypts whole blocks in place.</summary>
    /// <param name="number">The number of the first block.</param>
    /// <param name="bytes">A multiple of 64 bytes, also none.</param>
    protected abstract void XorBlocks(ulong number, Span<byte> bytes);

    private void CheckLength(int length)
    {
        var old = Math.Min(_unused, length);
        var blocks = ((ulong)(uint)(length - old) + BlockBytes - 1) / BlockBytes;
        if (blocks > _end - _next)
        {
            throw new InvalidOperationException("The key stream has no more blocks.");
        }
    }

    private void ProcessPart(Span<byte> bytes)
    {
        var old = Math.Min(_unused, bytes.Length);
        UseLast(bytes[..old]);
        bytes = bytes[old..];
        var whole = bytes.Length - (bytes.Length % BlockBytes);
        XorBlocks(_next, bytes[..whole]);
        _next += (uint)(whole / BlockBytes);
        bytes = bytes[whole..];
        if (!bytes.IsEmpty)
        {
            Last.Clear();
            XorBlocks(_next++, Last);
            _unused = BlockBytes;
            UseLast(bytes);
        }
    }

    private void UseLast(Span<byte> bytes)
    {
        var stream = Last.Slice(BlockBytes - _unused, bytes.Length);
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] ^= stream[i];
        }
        _unused -= bytes.Length;
    }
}

using System.Buffers.Binary;
using System.Security.Cryptography;
using QKeyhold.Kdbx.Crypto;

namespace QKeyhold.Kdbx.IO;

/// <summary>
/// Writes encrypted bytes as the blocks of KDBX 4, each with an HMAC under a key of its own. The block
/// of no bytes that ends the file comes with <see cref="Complete"/> only.
/// </summary>
/// <param name="target">The file behind the header and its two checksums; stays the caller's.</param>
/// <param name="keys">The keys, which stay the caller's.</param>
/// <param name="cancel">Asked before each block.</param>
internal sealed class HmacBlockWriter(Stream target, DatabaseKeys keys, CancellationToken cancel)
    : WriteOnlyStream
{
    /// <summary>The size the format recommends.</summary>
    internal const int BlockBytes = 1 << 20;

    private readonly byte[] _block = new byte[BlockBytes];
    private int _held;
    private ulong _index;

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        while (buffer.Length > 0)
        {
            var count = Math.Min(buffer.Length, BlockBytes - _held);
            buffer[..count].CopyTo(_block.AsSpan(_held));
            buffer = buffer[count..];
            _held += count;
            if (_held == BlockBytes)
            {
                WriteBlock();
            }
        }
    }

    internal override void Complete()
    {
        if (_held > 0)
        {
            WriteBlock();
        }
        WriteBlock();
    }

    private void WriteBlock()
    {
        cancel.ThrowIfCancellationRequested();
        Span<byte> start = stackalloc byte[sizeof(ulong) + sizeof(int)];
        BinaryPrimitives.WriteUInt64LittleEndian(start, _index);
        BinaryPrimitives.WriteInt32LittleEndian(start[sizeof(ulong)..], _held);
        var block = _block.AsSpan(0, _held);
        Span<byte> hmac = stackalloc byte[HMACSHA256.HashSizeInBytes];
        keys.Sign(_index, start, block, hmac);
        target.Write(hmac);
        // The number is in the HMAC and not in the file.
        target.Write(start[sizeof(ulong)..]);
        target.Write(block);
        _index++;
        _held = 0;
    }
}

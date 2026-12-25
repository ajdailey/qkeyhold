using System.Buffers.Binary;
using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx.IO;

/// <summary>
/// Reads numbers and byte sequences. An end of the data before the last byte is
/// <see cref="DatabaseError.Truncated"/>.
/// </summary>
/// <param name="source">The data.</param>
/// <param name="cancel">Asked before each read.</param>
/// <param name="copy">Receives everything read, or null.</param>
internal sealed class ByteReader(Stream source, CancellationToken cancel, Stream? copy = null)
{
    /// <summary>Memory is taken in steps, so a length alone costs no more than this.</summary>
    private const int Step = 1 << 16;

    internal void ReadExactly(Span<byte> target)
    {
        var rest = target;
        while (rest.Length > 0)
        {
            cancel.ThrowIfCancellationRequested();
            var count = source.Read(rest);
            if (count <= 0)
            {
                throw new KdbxException(DatabaseError.Truncated);
            }
            rest = rest[count..];
        }
        copy?.Write(target);
    }

    internal byte ReadByte()
    {
        Span<byte> value = stackalloc byte[1];
        ReadExactly(value);
        return value[0];
    }

    internal ushort ReadUInt16()
    {
        Span<byte> value = stackalloc byte[sizeof(ushort)];
        ReadExactly(value);
        return BinaryPrimitives.ReadUInt16LittleEndian(value);
    }

    internal int ReadInt32()
    {
        Span<byte> value = stackalloc byte[sizeof(int)];
        ReadExactly(value);
        return BinaryPrimitives.ReadInt32LittleEndian(value);
    }

    /// <summary>
    /// Reads bytes into a buffer, which grows only as fast as the data arrives.
    /// </summary>
    /// <param name="buffer">Receives the bytes behind what it holds.</param>
    /// <param name="length">The number of bytes; not negative.</param>
    internal void Read(SecretBuffer buffer, int length)
    {
        while (length > 0)
        {
            var part = buffer.GetSpan(Math.Min(length, Step));
            part = part[..Math.Min(length, part.Length)];
            ReadExactly(part);
            buffer.Advance(part.Length);
            length -= part.Length;
        }
    }

    /// <summary>Tells whether the data ends here; otherwise one more byte is gone.</summary>
    internal bool IsAtEnd()
    {
        Span<byte> value = stackalloc byte[1];
        return source.Read(value) <= 0;
    }
}

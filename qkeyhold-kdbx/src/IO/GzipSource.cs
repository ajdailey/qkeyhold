using System.Buffers.Binary;
using System.Security.Cryptography;
using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx.IO;

/// <summary>
/// Hands compressed data to a <see cref="GzipContentStream"/>, its last byte alone, and then a member of
/// zeros. So the expansion reaches the zeros only when the data does not end before that byte.
/// </summary>
/// <remarks>
/// The expansion begins another member only where the bytes of one follow the end of the last. So a part ends
/// in front of each such place. The expansion asks for the next part when all before it is expanded and
/// counted, and the checksum and the length then tell whether a member ends there.
/// </remarks>
/// <param name="source">The compressed data, which stays the caller's.</param>
/// <param name="budget">Asked for a cancel with each read of the source.</param>
/// <param name="bytes">Holds a part of the data; cleared with this stream.</param>
internal sealed class GzipSource(Stream source, Budget budget, byte[] bytes) : ReadOnlyStream
{
    private const int HeaderBytes = 10;

    /// <summary>More than deflate makes of a byte.</summary>
    private const int MostExpansion = 1100;

    /// <summary>More bytes than the expansion holds of a code whose end it has not got.</summary>
    private const int Pending = 16;

    /// <summary>
    /// A gzip member with one stored block of zeros. It is longer than what the expansion keeps of its
    /// output, 32 KiB, and of its input, 8 KiB. One as long as the content was not enough for a short one:
    /// the key in it stayed in some runs.
    /// </summary>
    private static readonly byte[] _zeros = MemberOfZeros();

    /// <summary>The last 8 bytes handed out: the checksum and the length at the end of a member.</summary>
    private readonly byte[] _trailer = new byte[8];

    private uint _checksum = Crc32.Start;
    private uint _length;
    private int _start;
    private int _end;
    private int _zerosRead;
    private bool _headerRead;
    private bool _sourceEnded;
    private bool _givesZeros;

    /// <summary>Whether all data is handed out and the expansion asked for more.</summary>
    internal bool IsAtZeros { get; private set; }

    /// <summary>The bytes the member of zeros expands to.</summary>
    internal const int Zeros = ushort.MaxValue;

    private int Held => _end - _start;

    /// <summary>Counts expanded data.</summary>
    internal void Count(ReadOnlySpan<byte> expanded)
    {
        _checksum = Crc32.Add(_checksum, expanded);
        // The format counts modulo 2^32.
        _length = unchecked(_length + (uint)expanded.Length);
    }

    /// <summary>From now on every byte is zero, and the source is not read again.</summary>
    internal void GiveZeros() => _givesZeros = true;

    public override int Read(Span<byte> buffer)
    {
        if (_givesZeros)
        {
            buffer.Clear();
            return buffer.Length;
        }
        if (!_headerRead)
        {
            ReadHeader();
            return Take(HeaderBytes, buffer);
        }
        Fill(2);
        if (IsAtZeros || Held == 0 || StartsMember(bytes.AsSpan(_start, Held)))
        {
            // Another member, or an end of the data in the middle of one.
            Check(IsAtZeros || EndsMember() == (Held == 0));
        }
        IsAtZeros = Held == 0;
        if (IsAtZeros)
        {
            var member = _zeros.AsSpan(_zerosRead);
            member = member[..Math.Min(member.Length, buffer.Length)];
            member.CopyTo(buffer);
            _zerosRead += member.Length;
            return member.Length;
        }
        var count = Math.Min(buffer.Length, Math.Max(Held - 1, 1));
        return Take(ToNextMember(count), buffer);
    }

    protected override void Dispose(bool disposing)
    {
        CryptographicOperations.ZeroMemory(bytes);
        base.Dispose(disposing);
    }

    /// <summary>What <see cref="System.IO.Compression.GZipStream"/> takes for the start of a member.</summary>
    private static ReadOnlySpan<byte> Mark => [0x1F, 0x8B];

    private static bool StartsMember(ReadOnlySpan<byte> data) => data.StartsWith(Mark);

    private bool EndsMember() =>
        BinaryPrimitives.ReadUInt32LittleEndian(_trailer) == ~_checksum
        && BinaryPrimitives.ReadUInt32LittleEndian(_trailer.AsSpan(4)) == _length;

    /// <summary>
    /// The bytes in front of the first place where another member can start, at most as many as given. The
    /// length in front of the mark tells most other marks apart. Without that, data of nothing but marks
    /// would be handed out in parts of two bytes.
    /// </summary>
    private int ToNextMember(int most)
    {
        var limit = _start + Math.Min(most + 1, Held);
        for (var at = _start + 1; ; at++)
        {
            var next = bytes.AsSpan(at, limit - at).IndexOf(Mark);
            if (next < 0)
            {
                return most;
            }
            at += next;
            if (
                at < sizeof(uint)
                || unchecked(
                    BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at - sizeof(uint)))
                    - _length
                )
                    <= MostExpansion * (at - _start + Pending)
            )
            {
                return at - _start;
            }
        }
    }

    private int Take(int count, Span<byte> buffer)
    {
        var part = bytes.AsSpan(_start, count);
        part.CopyTo(buffer);
        _start += count;
        var last = part[^Math.Min(count, _trailer.Length)..];
        _trailer.AsSpan(last.Length).CopyTo(_trailer);
        last.CopyTo(_trailer.AsSpan(_trailer.Length - last.Length));
        return count;
    }

    /// <summary>Accepts deflate without a name, a comment or other optional parts.</summary>
    private void ReadHeader()
    {
        Fill(HeaderBytes);
        Check(
            Held >= HeaderBytes
                && bytes.AsSpan(0, 4).SequenceEqual((ReadOnlySpan<byte>)[0x1F, 0x8B, 8, 0])
        );
        _headerRead = true;
    }

    /// <summary>Reads until so many bytes are held or the source ends.</summary>
    private void Fill(int least)
    {
        if (Held >= least)
        {
            return;
        }
        bytes.AsSpan(_start, Held).CopyTo(bytes);
        _end = Held;
        _start = 0;
        while (_end < least && !_sourceEnded)
        {
            budget.CheckCancel();
            var count = source.Read(bytes.AsSpan(_end));
            _end += count;
            _sourceEnded = count <= 0;
        }
    }

    private static byte[] MemberOfZeros()
    {
        var content = new byte[Zeros];
        return
        [
            .. (byte[])[0x1F, 0x8B, 8, 0, 0, 0, 0, 0, 0, 0xFF],
            // The last block, stored, with its length and the inverse of that.
            1,
            .. BitConverter.GetBytes((ushort)Zeros),
            .. BitConverter.GetBytes((ushort)0),
            .. content,
            .. BitConverter.GetBytes(~Crc32.Add(Crc32.Start, content)),
            .. BitConverter.GetBytes(Zeros),
        ];
    }

    private static void Check(bool isRight)
    {
        if (!isRight)
        {
            throw new KdbxException(DatabaseError.InvalidContent);
        }
    }
}

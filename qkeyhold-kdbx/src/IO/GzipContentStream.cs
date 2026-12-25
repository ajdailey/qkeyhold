using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx.IO;

/// <summary>
/// Expands gzip data that is one member and nothing else. <see cref="GZipStream"/> drops bytes behind
/// the data and ends without an error where the data is cut; here both are
/// <see cref="DatabaseError.InvalidContent"/>, a wrong checksum or length too.
/// </summary>
internal sealed class GzipContentStream : ReadOnlyStream
{
    private readonly DeflatedPart _part;
    private readonly DeflateStream _expanded;
    private uint _checksum = Crc32.Start;
    private uint _length;
    private bool _ended;

    /// <summary>Creates the stream.</summary>
    /// <param name="source">The compressed data, which stays the caller's.</param>
    /// <param name="budget">Asked for a cancel with each read of the source.</param>
    internal GzipContentStream(Stream source, Budget budget)
    {
        _part = new DeflatedPart(source, budget);
        _expanded = new DeflateStream(_part, CompressionMode.Decompress);
    }

    public override int Read(Span<byte> buffer)
    {
        if (_ended || buffer.Length == 0)
        {
            return 0;
        }
        var count = _expanded.Read(buffer);
        if (count > 0)
        {
            _checksum = Crc32.Add(_checksum, buffer[..count]);
            // The format counts modulo 2^32.
            _length = unchecked(_length + (uint)count);
            return count;
        }
        _ended = true;
        _part.CheckEnd(~_checksum, _length);
        return 0;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _expanded.Dispose();
            _part.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>
    /// Hands out what stands between the gzip header and the 8 bytes at the end. The last byte goes
    /// out alone: the expansion asks for it only when the data does not end before it, and asks for
    /// more only when the data does not end with it.
    /// </summary>
    private sealed class DeflatedPart(Stream source, Budget budget) : ReadOnlyStream
    {
        private const int HeaderBytes = 10;
        private const int TrailerBytes = 8;

        private readonly byte[] _bytes = GC.AllocateArray<byte>(1 << 14, pinned: true);
        private int _start;
        private int _end;
        private bool _headerRead;
        private bool _sourceEnded;
        private bool _wantsMore;

        private int Held => _end - _start;

        public override int Read(Span<byte> buffer)
        {
            if (!_headerRead)
            {
                ReadHeader();
            }
            Fill(TrailerBytes + 2);
            var count = Math.Min(buffer.Length, Math.Max(Held - TrailerBytes - 1, 0));
            if (count == 0 && Held > TrailerBytes)
            {
                count = 1;
            }
            _wantsMore = count == 0;
            _bytes.AsSpan(_start, count).CopyTo(buffer);
            _start += count;
            return count;
        }

        /// <summary>Checks that the data ended where the trailer starts, and the trailer.</summary>
        internal void CheckEnd(uint checksum, uint length)
        {
            var trailer = _bytes.AsSpan(_start, Held);
            if (
                _wantsMore
                || trailer.Length != TrailerBytes
                || BinaryPrimitives.ReadUInt32LittleEndian(trailer) != checksum
                || BinaryPrimitives.ReadUInt32LittleEndian(trailer[sizeof(uint)..]) != length
            )
            {
                throw new KdbxException(DatabaseError.InvalidContent);
            }
        }

        protected override void Dispose(bool disposing)
        {
            CryptographicOperations.ZeroMemory(_bytes);
            base.Dispose(disposing);
        }

        /// <summary>Accepts deflate without a name, a comment or other optional parts.</summary>
        private void ReadHeader()
        {
            Fill(HeaderBytes);
            if (
                Held < HeaderBytes
                || !_bytes.AsSpan(0, 4).SequenceEqual((byte[])[0x1F, 0x8B, 8, 0])
            )
            {
                throw new KdbxException(DatabaseError.InvalidContent);
            }
            _start = HeaderBytes;
            _headerRead = true;
        }

        /// <summary>Reads until so many bytes are held or the source ends.</summary>
        private void Fill(int least)
        {
            if (Held >= least)
            {
                return;
            }
            _bytes.AsSpan(_start, Held).CopyTo(_bytes);
            _end = Held;
            _start = 0;
            while (_end < least && !_sourceEnded)
            {
                budget.CheckCancel();
                var count = source.Read(_bytes.AsSpan(_end));
                _end += count;
                _sourceEnded = count <= 0;
            }
        }
    }
}

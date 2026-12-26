using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;

namespace QKeyhold.Kdbx.IO;

/// <summary>
/// Compresses content as one gzip member. <see cref="DeflateStream"/> frees its native memory without
/// clearing it, and the last 64 KiB of the content are in it. So the end of the file is written here,
/// and the compressor then gets noise until nothing of the content is left.
/// </summary>
internal sealed class GzipWriter : WriteOnlyStream
{
    /// <summary>
    /// More than the compressor holds of its input and of its output, about 64 KiB each.
    /// </summary>
    private const int NoiseBytes = 1 << 18;

    private readonly Gate _gate;
    private readonly DeflateStream _deflate;

    /// <summary>Made at the start, so that no lack of memory keeps the content from being overwritten.</summary>
    private readonly byte[] _noise = new byte[1 << 14];

    private uint _checksum = Crc32.Start;
    private uint _length;
    private bool _hasHeader;
    private bool _isWiped;

    /// <summary>Creates the step.</summary>
    /// <param name="next">Receives the compressed bytes; stays the caller's.</param>
    internal GzipWriter(WriteOnlyStream next)
    {
        _gate = new Gate(next);
        new LibraryBuffer().Provide();
        _deflate = new DeflateStream(_gate, CompressionLevel.Optimal, leaveOpen: true);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        WriteHeader();
        _checksum = Crc32.Add(_checksum, buffer);
        // The format counts modulo 2^32.
        _length = unchecked(_length + (uint)buffer.Length);
        _deflate.Write(buffer);
        _gate.ThrowFailure();
    }

    internal override void Complete()
    {
        WriteHeader();
        // Ends at a whole byte, behind a block that is not marked as the last.
        _deflate.Flush();
        Span<byte> end = stackalloc byte[13];
        // The last block, which is stored and empty.
        ((ReadOnlySpan<byte>)[1, 0, 0, 0xFF, 0xFF]).CopyTo(end);
        BinaryPrimitives.WriteUInt32LittleEndian(end[5..], ~_checksum);
        BinaryPrimitives.WriteUInt32LittleEndian(end[9..], _length);
        _gate.Write(end);
        _gate.ThrowFailure();
        Wipe();
        _gate.Complete();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try
            {
                Wipe();
            }
            finally
            {
                try
                {
                    _deflate.Dispose();
                }
                finally
                {
                    LibraryBuffer.Clear();
                }
            }
        }
        base.Dispose(disposing);
    }

    /// <summary>Deflate, no name, no time, the fastest or best level not claimed, system unknown.</summary>
    private void WriteHeader()
    {
        if (!_hasHeader)
        {
            _hasHeader = true;
            _gate.Write([0x1F, 0x8B, 8, 0, 0, 0, 0, 0, 0, 0xFF]);
            _gate.ThrowFailure();
        }
    }

    /// <summary>
    /// Compresses noise that goes nowhere. Half of it has few different bytes, so that the compressor
    /// uses the memory of its tables and codes too, and does not just store all.
    /// </summary>
    private void Wipe()
    {
        if (_isWiped)
        {
            return;
        }
        _isWiped = true;
        _gate.Close();
        for (var written = 0; written < NoiseBytes; written += _noise.Length)
        {
            RandomNumberGenerator.Fill(_noise);
            if (written < NoiseBytes / 2)
            {
                foreach (ref var each in _noise.AsSpan())
                {
                    each &= 0x3F;
                }
            }
            _deflate.Write(_noise);
        }
    }

    /// <summary>
    /// Keeps a failure of the next step until the compressor has returned: it would go on reading the
    /// caller's buffer at the next call. Drops what comes after a failure or <see cref="Close"/>.
    /// </summary>
    private sealed class Gate(WriteOnlyStream next) : WriteOnlyStream
    {
        private ExceptionDispatchInfo? _failure;
        private bool _isOpen = true;

        internal void ThrowFailure() => _failure?.Throw();

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (!_isOpen)
            {
                return;
            }
            try
            {
                next.Write(buffer);
            }
#pragma warning disable CA1031 // Thrown again by ThrowFailure.
            catch (Exception e)
#pragma warning restore CA1031
            {
                _isOpen = false;
                _failure = ExceptionDispatchInfo.Capture(e);
            }
        }

        public override void Close() => _isOpen = false;

        internal override void Complete() => next.Complete();
    }
}

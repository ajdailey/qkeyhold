using System.IO.Compression;
using System.Security.Cryptography;
using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx.IO;

/// <summary>
/// Expands gzip data that is one member and nothing else. <see cref="GZipStream"/> joins members and drops
/// other bytes behind them; here both are <see cref="DatabaseError.InvalidContent"/>.
/// </summary>
/// <remarks>
/// <see cref="GZipStream"/> frees its native memory without clearing it, and the last 32 KiB of the
/// content are in it, with the key of the protected values in a small database. So the expansion gets a
/// second member of zeros behind the data, which writes over them. It takes one
/// only behind the end of the data, so after a cancel or a failure of the caller <see cref="Dispose"/>
/// reads the rest first. When the rest cannot be read, the expansion gets zeros in its place, which write
/// over a part at best: the source fails, the budget has no bytes or no time for it, or the data is
/// damaged, where even that has no effect. What is left stays until the memory is used again.
/// </remarks>
internal sealed class GzipContentStream : ReadOnlyStream
{
    /// <summary>What the expansion keeps of its output, four times.</summary>
    private const int MostBlanks = 1 << 17;

    private readonly Budget _budget;
    private readonly GzipBuffers _buffers;
    private readonly GzipSource _source;
    private readonly GZipStream _expanded;
    private bool _hasArray;
    private bool _hasContent;
    private bool _ended;
    private bool _hasFailed;

    /// <summary>Creates the stream.</summary>
    /// <param name="source">The compressed data, which stays the caller's.</param>
    /// <param name="budget">Asked for a cancel with each read of the source, and bounds the reading of the rest.</param>
    /// <param name="buffers">Used by this stream alone until it is disposed; the caller's.</param>
    internal GzipContentStream(Stream source, Budget budget, GzipBuffers buffers)
    {
        _budget = budget;
        _buffers = buffers;
        _source = new GzipSource(source, budget, buffers.Compressed);
        _expanded = new GZipStream(_source, CompressionMode.Decompress, leaveOpen: true);
    }

    /// <summary>How often the expansion was called, for tests.</summary>
    internal int Calls { get; private set; }

    public override int Read(Span<byte> buffer)
    {
        if (_ended || buffer.Length == 0)
        {
            return 0;
        }
        if (!_hasArray)
        {
            // The expansion takes its array in its first read.
            _hasArray = true;
            _buffers.Library.Provide();
        }
        try
        {
            var count = Expand(buffer);
            _hasContent = true;
            if (!_source.IsAtZeros)
            {
                // Without a byte the data ended before its last one.
                Check(count > 0);
                _source.Count(buffer[..count]);
                return count;
            }
            ReadZeros(buffer[..count]);
            _ended = true;
            return 0;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _hasFailed = true;
            throw;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_hasContent && !_ended)
            {
                ReadRest();
            }
            _expanded.Dispose();
            LibraryBuffer.Clear();
            _source.Dispose();
        }
        base.Dispose(disposing);
    }

    private int Expand(Span<byte> buffer)
    {
        Calls++;
        return _expanded.Read(buffer);
    }

    /// <summary>Reads what the caller left, and the zeros behind it. Throws nothing.</summary>
    private void ReadRest()
    {
        _budget.StartEnd();
        try
        {
            var left = _hasFailed ? -1 : _budget.BytesLeft;
            while (left >= 0 && !_ended)
            {
                _budget.CheckCancel();
                left -= Read(_buffers.Rest);
            }
        }
#pragma warning disable CA1031 // The caller is on its way out with a failure or a cancel of its own.
        catch (Exception)
#pragma warning restore CA1031
        {
            // Zeros follow, as the class describes.
        }
        try
        {
            _source.GiveZeros();
            for (
                int left = _ended ? 0 : MostBlanks, count = 1;
                left > 0 && count > 0;
                left -= count
            )
            {
                count = Expand(_buffers.Rest);
            }
        }
#pragma warning disable CA1031 // As above.
        catch (Exception)
#pragma warning restore CA1031
        {
            // The expansion takes nothing any more.
        }
        CryptographicOperations.ZeroMemory(_buffers.Rest);
    }

    /// <summary>
    /// Reads the member of zeros to its end. Other bytes show that the expansion took its start for data
    /// it was still waiting for.
    /// </summary>
    /// <param name="part">What the last read gave.</param>
    private void ReadZeros(ReadOnlySpan<byte> part)
    {
        // Into a large array: the caller's can have room for a byte.
        var rest = GzipSource.Zeros;
        while (part.Length > 0)
        {
            rest -= part.Length;
            Check(rest >= 0 && !part.ContainsAnyExcept((byte)0));
            part = _buffers.Rest.AsSpan(0, Expand(_buffers.Rest));
        }
        Check(rest == 0);
    }

    private static void Check(bool isRight)
    {
        if (!isRight)
        {
            throw new KdbxException(DatabaseError.InvalidContent);
        }
    }
}

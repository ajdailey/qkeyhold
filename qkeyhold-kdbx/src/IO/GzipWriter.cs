using System.IO.Compression;

namespace QKeyhold.Kdbx.IO;

/// <summary>Compresses content as one gzip member.</summary>
internal sealed class GzipWriter : WriteOnlyStream
{
    private readonly Gate _gate;
    private readonly GZipStream _gzip;

    /// <summary>Creates the step.</summary>
    /// <param name="next">Receives the compressed bytes; stays the caller's.</param>
    internal GzipWriter(WriteOnlyStream next)
    {
        _gate = new Gate(next);
        _gzip = new GZipStream(_gate, CompressionLevel.Optimal, leaveOpen: true);
    }

    public override void Write(ReadOnlySpan<byte> buffer) => _gzip.Write(buffer);

    internal override void Complete()
    {
        // GZipStream writes its end when it is disposed and has no other call for it.
        _gzip.Dispose();
        _gate.Complete();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _gate.Close();
            _gzip.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>
    /// Drops what comes after <see cref="Close"/>: the end that <see cref="GZipStream"/> writes after a
    /// failure too, where another write could throw again and hide the first error.
    /// </summary>
    private sealed class Gate(WriteOnlyStream next) : WriteOnlyStream
    {
        private bool _isOpen = true;

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (_isOpen)
            {
                next.Write(buffer);
            }
        }

        public override void Close() => _isOpen = false;

        internal override void Complete() => next.Complete();
    }
}

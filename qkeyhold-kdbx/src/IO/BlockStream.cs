using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx.IO;

/// <summary>
/// Joins the blocks of a file. No byte of a block leaves before <see cref="Verify"/> has accepted
/// the block. A block of no bytes is the last.
/// </summary>
/// <param name="source">The blocks.</param>
/// <param name="budget">Bounds the size of one and ends the reading on a cancel.</param>
internal abstract class BlockStream(ByteReader source, Budget budget) : ReadOnlyStream
{
    private readonly SecretBuffer _block = new();
    private int _position;
    private bool _ended;

    /// <summary>The blocks.</summary>
    protected ByteReader Source { get; } = source;

    public override int Read(Span<byte> buffer)
    {
        budget.CheckCancel();
        if (_position == _block.Length && !_ended)
        {
            Next();
        }
        var count = Math.Min(buffer.Length, _block.Length - _position);
        _block.Span.Slice(_position, count).CopyTo(buffer);
        _position += count;
        return count;
    }

    /// <summary>Reads what stands before the size of a block.</summary>
    protected abstract void ReadStart();

    /// <summary>Checks a block, the last one included.</summary>
    /// <param name="block">Its bytes.</param>
    /// <returns>False when it is damaged.</returns>
    protected abstract bool Verify(ReadOnlySpan<byte> block);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _block.Dispose();
        }
        base.Dispose(disposing);
    }

    private void Next()
    {
        _block.Clear();
        _position = 0;
        ReadStart();
        var size = Source.ReadInt32();
        if (size < 0)
        {
            throw new KdbxException(DatabaseError.DamagedContent);
        }
        budget.CheckBlock(size);
        Source.Read(_block, size);
        if (!Verify(_block.Span))
        {
            throw new KdbxException(DatabaseError.DamagedContent);
        }
        _ended = size == 0;
    }
}

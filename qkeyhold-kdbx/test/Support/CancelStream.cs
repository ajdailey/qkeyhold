namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>Cancels once a file is read past a place, so that a test needs no clock.</summary>
internal sealed class CancelStream(byte[] file, long place, CancellationTokenSource cancel)
    : MemoryStream(file, 0, file.Length, writable: false, publiclyVisible: true)
{
    public override int Read(byte[] buffer, int offset, int count) =>
        Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var count = (int)Math.Min(buffer.Length, Length - Position);
        GetBuffer().AsSpan((int)Position, count).CopyTo(buffer);
        Position += count;
        if (Position >= place)
        {
            cancel.Cancel();
        }
        return count;
    }
}

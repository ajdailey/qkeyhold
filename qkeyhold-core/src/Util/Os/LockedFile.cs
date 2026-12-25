using Microsoft.Win32.SafeHandles;

namespace QKeyhold.Core.Util.Os;

/// <summary>
/// An open file that takes back its lock before it is closed. The lock belongs to the open file, not to
/// our number of it: a program we start holds a copy of the number for a moment, and with a close alone
/// the lock would last until then.
/// </summary>
/// <remarks>
/// Every member that reads or writes goes to a stream of .NET. A derived <see cref="FileStream"/> copies
/// spans through a shared buffer that nobody clears.
/// </remarks>
/// <param name="handle">The open file, which the stream owns.</param>
/// <param name="access">What it was opened for.</param>
/// <param name="unlock">Takes back the lock.</param>
internal sealed class LockedFile(
    SafeFileHandle handle,
    FileAccess access,
    Action<SafeFileHandle> unlock
) : FileStream(handle, access, bufferSize: 0)
{
#pragma warning disable CA2213 // It shares the handle, which the base disposes.
    private readonly FileStream _file = new(handle, access, bufferSize: 0);
#pragma warning restore CA2213

    public override long Length => _file.Length;

    public override long Position
    {
        get => _file.Position;
        set => _file.Position = value;
    }

    public override SafeFileHandle SafeFileHandle => _file.SafeFileHandle;

    public override int Read(byte[] buffer, int offset, int count) =>
        _file.Read(buffer, offset, count);

    public override int Read(Span<byte> buffer) => _file.Read(buffer);

    public override int ReadByte() => _file.ReadByte();

    public override Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken
    ) => _file.ReadAsync(buffer, offset, count, cancellationToken);

    public override ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    ) => _file.ReadAsync(buffer, cancellationToken);

    public override IAsyncResult BeginRead(
        byte[] buffer,
        int offset,
        int count,
        AsyncCallback? callback,
        object? state
    ) => _file.BeginRead(buffer, offset, count, callback, state);

    public override int EndRead(IAsyncResult asyncResult) => _file.EndRead(asyncResult);

    public override void CopyTo(Stream destination, int bufferSize) =>
        _file.CopyTo(destination, bufferSize);

    public override Task CopyToAsync(
        Stream destination,
        int bufferSize,
        CancellationToken cancellationToken
    ) => _file.CopyToAsync(destination, bufferSize, cancellationToken);

    public override void Write(byte[] buffer, int offset, int count) =>
        _file.Write(buffer, offset, count);

    public override void Write(ReadOnlySpan<byte> buffer) => _file.Write(buffer);

    public override void WriteByte(byte value) => _file.WriteByte(value);

    public override Task WriteAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken
    ) => _file.WriteAsync(buffer, offset, count, cancellationToken);

    public override ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default
    ) => _file.WriteAsync(buffer, cancellationToken);

    public override IAsyncResult BeginWrite(
        byte[] buffer,
        int offset,
        int count,
        AsyncCallback? callback,
        object? state
    ) => _file.BeginWrite(buffer, offset, count, callback, state);

    public override void EndWrite(IAsyncResult asyncResult) => _file.EndWrite(asyncResult);

    public override void Flush() => _file.Flush();

    public override void Flush(bool flushToDisk) => _file.Flush(flushToDisk);

    public override Task FlushAsync(CancellationToken cancellationToken) =>
        _file.FlushAsync(cancellationToken);

    public override long Seek(long offset, SeekOrigin origin) => _file.Seek(offset, origin);

    public override void SetLength(long value) => _file.SetLength(value);

    /// <summary>
    /// Also from <c>DisposeAsync</c>, and from the finalizer, which runs before the one that closes the
    /// handle and also gets a stream whose constructor failed.
    /// </summary>
    protected override void Dispose(bool disposing)
    {
        if (_file is { } file && !file.SafeFileHandle.IsClosed)
        {
            unlock(file.SafeFileHandle);
        }
        base.Dispose(disposing);
    }
}

using System.Buffers;

namespace QKeyhold.Kdbx.IO;

/// <summary>
/// The array in which <see cref="System.IO.Compression.DeflateStream"/> holds compressed content. The
/// stream takes it from the shared pool and gives it back as it is. The pool hands a thread the array
/// that thread gave back last, so both calls belong on the thread that uses the stream.
/// </summary>
/// <remarks>
/// A garbage collection under memory pressure can empty the pool between the return and
/// <see cref="Clear"/>. Then the array is not cleared. It holds zeros or noise by that time, except after
/// a read that failed.
/// </remarks>
internal sealed class LibraryBuffer
{
    /// <summary>What the stream asks for.</summary>
    private const int Bytes = 8192;

    private byte[]? _last;

    /// <summary>
    /// Call this right before the stream takes its array. It then gets a pinned one: the garbage
    /// collector moves any other and leaves the old bytes behind.
    /// </summary>
    internal void Provide()
    {
        var next = ArrayPool<byte>.Shared.Rent(Bytes);
        if (!ReferenceEquals(next, _last))
        {
            ArrayPool<byte>.Shared.Return(next);
            _last = next = GC.AllocateArray<byte>(Bytes, pinned: true);
        }
        ArrayPool<byte>.Shared.Return(next);
    }

    /// <summary>Clears the array. Call this right after the dispose of the stream.</summary>
    internal static void Clear() =>
        ArrayPool<byte>.Shared.Return(ArrayPool<byte>.Shared.Rent(Bytes), clearArray: true);
}

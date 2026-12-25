using System.Runtime.InteropServices;
using System.Security.Cryptography;
using QKeyhold.Core.Security;

namespace QKeyhold.Core.IO;

/// <summary>
/// What <see cref="SteadyFile"/> read. The file can hold a secret, so whoever receives the content
/// disposes it, which clears it.
/// </summary>
public sealed class SteadyContent : IDisposable
{
    /// <summary>The bytes hashed between two looks at a cancel.</summary>
    private const int _part = 1 << 20;

    private readonly SecretBytes _bytes;

    /// <summary>Takes over a buffer that the content fills in part.</summary>
    internal SteadyContent(SecretBytes bytes, int length, DateTime written)
    {
        _bytes = bytes;
        Length = length;
        Written = written;
    }

    /// <summary>The number of bytes.</summary>
    public int Length { get; }

    /// <summary>When the file was written last, in UTC; the least time when nothing tells.</summary>
    public DateTime Written { get; }

    /// <summary>The bytes, until the object is disposed.</summary>
    /// <exception cref="ObjectDisposedException">They were cleared.</exception>
    public ReadOnlyMemory<byte> Memory => _bytes.Memory[..Length];

    /// <summary>A stream over the bytes, without a copy; it is of no use after a dispose.</summary>
    /// <exception cref="ObjectDisposedException">They were cleared.</exception>
    public Stream OpenRead()
    {
        MemoryMarshal.TryGetArray(Memory, out var array);
        return new MemoryStream(array.Array!, array.Offset, array.Count, writable: false);
    }

    /// <summary>Hashes the content. Only for one that is no secret; see <see cref="FileStamp"/>.</summary>
    /// <param name="cancel">Ends the work.</param>
    /// <exception cref="ObjectDisposedException">The bytes were cleared.</exception>
    public FileStamp Stamp(CancellationToken cancel)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var at = 0; at < Length; at += _part)
        {
            cancel.ThrowIfCancellationRequested();
            hash.AppendData(Memory.Span[at..Math.Min(at + _part, Length)]);
        }
        return new FileStamp(Length, Written, Convert.ToHexString(hash.GetHashAndReset()));
    }

    /// <summary>Clears the bytes. Callable more than once.</summary>
    public void Dispose() => _bytes.Dispose();
}

using System.Security.Cryptography;

namespace QKeyhold.Kdbx.IO;

/// <summary>
/// The arrays of a <see cref="GzipContentStream"/>. A document can have a million compressed attachments,
/// so all of them use the same ones, one after the other.
/// </summary>
internal sealed class GzipBuffers : IDisposable
{
    /// <summary>The compressed data the stream holds.</summary>
    internal byte[] Compressed { get; } = GC.AllocateArray<byte>(1 << 14, pinned: true);

    /// <summary>Takes what is expanded for nobody.</summary>
    internal byte[] Rest { get; } = GC.AllocateArray<byte>(1 << 14, pinned: true);

    /// <summary>The array of the library.</summary>
    internal LibraryBuffer Library { get; } = new();

    /// <summary>Each stream clears what it used; this is for one that could not.</summary>
    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(Compressed);
        CryptographicOperations.ZeroMemory(Rest);
    }
}

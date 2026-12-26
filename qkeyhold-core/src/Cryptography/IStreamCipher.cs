namespace QKeyhold.Core.Cryptography;

/// <summary>
/// A running key stream. One owner uses it on one thread at a time and disposes it, which clears the
/// key and the unused part of the stream. A dispose may come from another thread: it waits for a short
/// part of a call that is running, and that call then fails.
/// </summary>
public interface IStreamCipher : IDisposable
{
    /// <summary>
    /// Encrypts or decrypts the next bytes in place. How the bytes are split over calls makes no
    /// difference.
    /// </summary>
    /// <param name="bytes">The bytes.</param>
    /// <exception cref="InvalidOperationException">
    /// The stream would repeat. The bytes are unchanged.
    /// </exception>
    /// <exception cref="ObjectDisposedException">
    /// The key was cleared. When that happened during the call, the bytes are zeros.
    /// </exception>
    void Process(Span<byte> bytes);
}

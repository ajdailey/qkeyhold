using QKeyhold.Core.Security;

namespace QKeyhold.Core.Cryptography;

/// <summary>Argon2 of RFC 9106. Callable from any thread.</summary>
public interface IArgon2
{
    /// <summary>
    /// Whether <see cref="Derive"/> takes a cost: its values are within the ranges of the RFC, and the
    /// implementation can address the memory.
    /// </summary>
    /// <param name="cost">The cost.</param>
    bool Supports(Argon2Cost cost);

    /// <summary>
    /// Derives a tag, which the caller disposes. The call blocks until it is done. When it returns or
    /// throws, nothing works on the password any more.
    /// </summary>
    /// <param name="password">
    /// The password or key. Its owner clears it after the call, never during it: the tag would be that
    /// of zeros, and nothing here can see it.
    /// </param>
    /// <param name="salt">The salt. RFC 9106 recommends 16 bytes; the caller checks the length.</param>
    /// <param name="cost">A cost <see cref="Supports"/> accepts.</param>
    /// <param name="tagLength">The bytes wanted: 4 to 1,048,576.</param>
    /// <param name="cancel">
    /// Ends the work within a small part of a pass. It is not seen while memory is taken or cleared, and
    /// after the last blocks the call still returns the tag.
    /// </param>
    /// <exception cref="ArgumentException">The cost or the tag length is not accepted.</exception>
    /// <exception cref="OutOfMemoryException">
    /// .NET cannot get the memory. Linux can promise memory it does not have: it then ends the program
    /// instead, so the caller limits the cost.
    /// </exception>
    /// <exception cref="OperationCanceledException">The work was canceled.</exception>
    SecretBytes Derive(
        ReadOnlySpan<byte> password,
        ReadOnlySpan<byte> salt,
        Argon2Cost cost,
        int tagLength,
        CancellationToken cancel
    );
}

namespace QKeyhold.Core.Cryptography;

/// <summary>Starts the stream ciphers of the KDBX format. Callable from any thread.</summary>
public interface IStreamCiphers
{
    /// <summary>Starts ChaCha20 of RFC 8439 at block 0.</summary>
    /// <param name="key">32 bytes.</param>
    /// <param name="nonce">12 bytes.</param>
    IStreamCipher ChaCha20(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce);

    /// <summary>Starts Salsa20/20 at block 0.</summary>
    /// <param name="key">32 bytes.</param>
    /// <param name="nonce">8 bytes.</param>
    IStreamCipher Salsa20(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce);
}

using QKeyhold.Core.Cryptography;

namespace QKeyhold.Crypto;

/// <summary>ChaCha20 and Salsa20 with this processor's fastest instructions.</summary>
public sealed class StreamCiphers : IStreamCiphers
{
    /// <inheritdoc/>
    public IStreamCipher ChaCha20(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce) =>
        new ChaCha20(key, nonce, VectorForms.Best);

    /// <inheritdoc/>
    public IStreamCipher Salsa20(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce) =>
        new Salsa20(key, nonce, VectorForms.Best);
}

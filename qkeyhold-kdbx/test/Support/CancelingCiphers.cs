using QKeyhold.Core.Cryptography;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>Cancels while a protected value is decrypted.</summary>
/// <param name="source">What is canceled.</param>
/// <param name="value">The number of the value.</param>
internal sealed class CancelingCiphers(CancellationTokenSource source, int value) : IStreamCiphers
{
    public IStreamCipher ChaCha20(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce) =>
        new Cipher(Engine.Ciphers.ChaCha20(key, nonce), source, value);

    public IStreamCipher Salsa20(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce) =>
        new Cipher(Engine.Ciphers.Salsa20(key, nonce), source, value);

    private sealed class Cipher(IStreamCipher real, CancellationTokenSource source, int value)
        : IStreamCipher
    {
        private int _count;

        public void Process(Span<byte> data)
        {
            real.Process(data);
            if (++_count == value)
            {
                source.Cancel();
            }
        }

        public void Dispose() => real.Dispose();
    }
}

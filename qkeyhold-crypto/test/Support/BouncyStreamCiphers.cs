using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Parameters;
using QKeyhold.Core.Cryptography;

namespace QKeyhold.Crypto.Tests;

/// <summary>The stream ciphers of BouncyCastle, to compare with.</summary>
internal sealed class BouncyStreamCiphers : IStreamCiphers
{
    public IStreamCipher ChaCha20(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce) =>
        new Running(new ChaCha7539Engine(), key, nonce);

    public IStreamCipher Salsa20(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce) =>
        new Running(new Salsa20Engine(), key, nonce);

    private sealed class Running : IStreamCipher
    {
        private readonly Org.BouncyCastle.Crypto.IStreamCipher _engine;

        internal Running(
            Org.BouncyCastle.Crypto.IStreamCipher engine,
            ReadOnlySpan<byte> key,
            ReadOnlySpan<byte> nonce
        )
        {
            _engine = engine;
            _engine.Init(true, new ParametersWithIV(new KeyParameter(key), nonce));
        }

        public void Process(Span<byte> bytes) => _engine.ProcessBytes(bytes, bytes);

        public void Dispose() { }
    }
}

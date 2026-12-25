using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Parameters;

namespace QKeyhold.Kdbx.Crypto;

/// <summary>
/// A running key stream: Salsa20 or ChaCha20 (RFC 8439, counter from 0). Disposing it overwrites the
/// key in the engine; BouncyCastle's <see cref="KeyParameter"/> keeps a copy until the garbage
/// collector reuses its memory.
/// </summary>
internal sealed class StreamCipher : IDisposable
{
    internal const int KeyBytes = 32;

    private readonly IStreamCipher _engine;
    private readonly int _nonceBytes;

    private StreamCipher(IStreamCipher engine, ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce)
    {
        _engine = engine;
        _nonceBytes = nonce.Length;
        Start(key, nonce);
    }

    /// <summary>Starts Salsa20.</summary>
    /// <param name="key">32 bytes.</param>
    /// <param name="nonce">8 bytes.</param>
    internal static StreamCipher Salsa20(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce) =>
        new(new Salsa20Engine(), key, nonce);

    /// <summary>Starts ChaCha20.</summary>
    /// <param name="key">32 bytes.</param>
    /// <param name="nonce">12 bytes.</param>
    internal static StreamCipher ChaCha20(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce) =>
        new(new ChaCha7539Engine(), key, nonce);

    /// <summary>Encrypts or decrypts the next bytes in place.</summary>
    internal void Process(Span<byte> bytes) => _engine.ProcessBytes(bytes, bytes);

    public void Dispose()
    {
        Span<byte> zeros = stackalloc byte[KeyBytes];
        zeros.Clear();
        Start(zeros, zeros[.._nonceBytes]);
    }

    private void Start(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce) =>
        _engine.Init(true, new ParametersWithIV(new KeyParameter(key), nonce));
}

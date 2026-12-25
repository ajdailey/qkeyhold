using System.Security.Cryptography;
using QKeyhold.Core.Security;

namespace QKeyhold.Kdbx.Crypto;

/// <summary>
/// AES-KDF: each half of the key is encrypted with AES-256 in ECB mode again and again, and the
/// SHA-256 of both halves is the result.
/// </summary>
internal static class AesKdf
{
    private const int Block = 16;

    /// <summary>The rounds of one call, and between two questions whether to stop.</summary>
    private const int Chunk = 1 << 16;

    /// <summary>Derives a key.</summary>
    /// <param name="key">32 bytes.</param>
    /// <param name="seed">The AES key, which is no secret.</param>
    /// <param name="rounds">The number of encryptions.</param>
    /// <param name="cancel">Asked after each <see cref="Chunk"/>.</param>
    internal static SecretBytes Derive(
        SecretBytes key,
        ReadOnlySpan<byte> seed,
        ulong rounds,
        CancellationToken cancel
    )
    {
        using var aes = Aes.Create();
        aes.SetKey(seed);
        using var halves = new SecretBytes(key.Span);
        Encrypt(aes, halves.Span[..Block], rounds, cancel);
        Encrypt(aes, halves.Span[Block..], rounds, cancel);
        var derived = new SecretBytes(SHA256.HashSizeInBytes);
        SHA256.HashData(halves.Span, derived.Span);
        return derived;
    }

    /// <summary>
    /// CBC over zeros encrypts the previous block in each step, which is ECB applied again and
    /// again, in one call for many rounds.
    /// </summary>
    private static void Encrypt(Aes aes, Span<byte> half, ulong rounds, CancellationToken cancel)
    {
        var zeros = new byte[(int)Math.Min(rounds, Chunk) * Block];
        using var chain = new SecretBytes(zeros.Length);
        while (rounds > 0)
        {
            cancel.ThrowIfCancellationRequested();
            var count = (int)Math.Min(rounds, Chunk);
            var output = chain.Span[..(count * Block)];
            aes.EncryptCbc(zeros.AsSpan(0, output.Length), half, output, PaddingMode.None);
            output[^Block..].CopyTo(half);
            rounds -= (ulong)count;
        }
    }
}

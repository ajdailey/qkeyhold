using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Digests;
using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>
/// The secrets behind a file, computed from the published descriptions, and the forms in which memory can
/// hold them.
/// </summary>
internal static class KeyForms
{
    /// <summary>Every secret between a password and the content of a file with Argon2.</summary>
    /// <param name="file">A KDBX 4 file.</param>
    /// <param name="password">Its password.</param>
    /// <param name="keyFile">The key in the key file, or nothing.</param>
    /// <param name="key">Its derived key and cost.</param>
    internal static Dictionary<string, byte[]> Secrets(
        byte[] file,
        string password,
        byte[] keyFile,
        DerivedKey key
    )
    {
        var derived = key.Key.Span.ToArray();
        var seed = Decoded.Header(file)[4];
        var secrets = SecretsOfBoth(seed, password, keyFile, key);
        var hmac = SHA512.HashData([.. seed, .. derived, 1]);
        var compressed = Decoded.Compressed(file, derived);
        // The inner header starts with the cipher, 9 bytes, and then has the key of 64.
        var inner = Decoded.Content(file, derived)[14..78];
        return new Dictionary<string, byte[]>(secrets)
        {
            ["first hash of Argon2"] = FirstHash(secrets["composite key"], key),
            ["HMAC secret"] = hmac,
            ["HMAC key"] = SHA512.HashData([.. new byte[8], .. hmac]),
            ["inner key"] = inner,
            ["key of the protected values"] = SHA512.HashData(inner)[..32],
            // Behind the header of gzip. In a small database the inner key is in it.
            ["compressed content"] = compressed[16..64],
        };
    }

    /// <summary>The secrets both versions have.</summary>
    internal static Dictionary<string, byte[]> SecretsOfBoth(
        byte[] seed,
        string password,
        byte[] keyFile,
        DerivedKey key
    )
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(password));
        var derived = key.Key.Span.ToArray();
        return new Dictionary<string, byte[]>
        {
            ["hash of the password"] = hash,
            ["composite key"] = SHA256.HashData([.. hash, .. keyFile]),
            ["derived key"] = derived,
            ["content key"] = SHA256.HashData([.. seed, .. derived]),
        };
    }

    /// <summary>
    /// As it is, in the words of 4 and 8 bytes of a hash, and each of them under the two pads of HMAC.
    /// </summary>
    internal static IEnumerable<(string Name, byte[] Bytes)> Of(string name, byte[] secret)
    {
        foreach (var size in (int[])[1, 4, 8])
        {
            byte[] words =
            [
                .. secret[..(secret.Length / size * size)]
                    .Chunk(size)
                    .SelectMany(each => each.Reverse()),
            ];
            foreach (var pad in (byte[])[0, 0x36, 0x5C])
            {
                yield return (
                    $"{name}, words of {size}, pad {pad:X2}",
                    [.. words.Select(each => (byte)(each ^ pad))]
                );
            }
        }
    }

    /// <summary>RFC 9106, 3.2: the hash of the settings and the input, from which all blocks come.</summary>
    private static byte[] FirstHash(byte[] composite, DerivedKey key)
    {
        byte[] input =
        [
            .. Number(key.Cost.Lanes),
            .. Number(32),
            .. Number((uint)(key.Cost.Memory / 1024)),
            .. Number((uint)key.Cost.Passes),
            .. Number(key.Cost.Argon2Version),
            .. Number(key.Cost.Function == KeyDerivationFunction.Argon2id ? 2U : 0U),
            .. Number((uint)composite.Length),
            .. composite,
            .. Number((uint)key.Salt.Length),
            .. key.Salt.Span,
            .. Number(0),
            .. Number(0),
        ];
        var digest = new Blake2bDigest(512);
        digest.BlockUpdate(input, 0, input.Length);
        var hash = new byte[64];
        digest.DoFinal(hash, 0);
        return hash;
    }

    private static byte[] Number(uint value)
    {
        var bytes = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }
}

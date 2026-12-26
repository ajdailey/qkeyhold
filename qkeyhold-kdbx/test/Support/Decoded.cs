using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Parameters;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>
/// Takes a KDBX 4 file apart from the published description alone, with none of the code
/// under test. It checks every checksum on the way.
/// </summary>
internal static class Decoded
{
    /// <summary>The fields of the header by number.</summary>
    internal static Dictionary<int, byte[]> Header(byte[] file) => Read(file).Fields;

    /// <summary>The decrypted and expanded content.</summary>
    /// <param name="file">The file.</param>
    /// <param name="derived">The result of the key derivation.</param>
    internal static byte[] Content(byte[] file, ReadOnlySpan<byte> derived)
    {
        var content = Compressed(file, derived);
        if (Header(file)[3][0] == 0)
        {
            return content;
        }
        using var gzip = new GZipStream(new MemoryStream(content), CompressionMode.Decompress);
        using var expanded = new MemoryStream();
        gzip.CopyTo(expanded);
        return expanded.ToArray();
    }

    /// <summary>The decrypted content as it is in the file, which can be compressed.</summary>
    /// <param name="file">The file.</param>
    /// <param name="derived">The result of the key derivation.</param>
    internal static byte[] Compressed(byte[] file, ReadOnlySpan<byte> derived)
    {
        var (fields, end) = Read(file);
        var header = file[..end];
        Assert.Equal(SHA256.HashData(header), file[end..(end + 32)]);
        var secret = SHA512.HashData([.. fields[4], .. derived, 1]);
        Assert.Equal(Hmac(ulong.MaxValue, header), file[(end + 32)..(end + 64)]);
        var at = end + 64;
        var encrypted = new List<byte>();
        for (ulong index = 0; ; index++)
        {
            var size = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at + 32));
            byte[] signed = [.. BitConverter.GetBytes(index), .. file[(at + 32)..(at + 36 + size)]];
            Assert.Equal(Hmac(index, signed), file[at..(at + 32)]);
            encrypted.AddRange(file[(at + 36)..(at + 36 + size)]);
            at += 36 + size;
            if (size == 0)
            {
                break;
            }
        }
        Assert.Equal(file.Length, at);
        var key = SHA256.HashData([.. fields[4], .. derived]);
        if (fields[7].Length == 12)
        {
            var cipher = new ChaCha7539Engine();
            cipher.Init(false, new ParametersWithIV(new KeyParameter(key), fields[7]));
            var decrypted = new byte[encrypted.Count];
            cipher.ProcessBytes(encrypted.ToArray(), decrypted);
            return decrypted;
        }
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.DecryptCbc(encrypted.ToArray(), fields[7]);

        byte[] Hmac(ulong index, byte[] data) =>
            HMACSHA256.HashData(
                SHA512.HashData([.. BitConverter.GetBytes(index), .. secret]),
                data
            );
    }

    private static (Dictionary<int, byte[]> Fields, int End) Read(byte[] file)
    {
        var fields = new Dictionary<int, byte[]>();
        var at = 12;
        int id;
        do
        {
            id = file[at];
            var size = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at + 1));
            fields.Add(id, file[(at + 5)..(at + 5 + size)]);
            at += 5 + size;
        } while (id != 0);
        return (fields, at);
    }
}

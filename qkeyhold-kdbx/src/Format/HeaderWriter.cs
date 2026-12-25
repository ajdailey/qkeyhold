using System.Buffers.Binary;
using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Format;

/// <summary>Writes the unencrypted start of a KDBX 4 file, without its checksums.</summary>
internal static class HeaderWriter
{
    /// <summary>Writes it.</summary>
    /// <param name="summary">Version, cipher and compression.</param>
    /// <param name="key">Function, cost and salt of the key derivation.</param>
    /// <param name="masterSeed">The seed of the keys.</param>
    /// <param name="iv">The start value or nonce of the cipher.</param>
    /// <param name="opened">Has the data of other programs.</param>
    /// <param name="budget">Has the limits of the reader.</param>
    internal static byte[] Write(
        DatabaseHeader summary,
        DerivedKey key,
        ReadOnlySpan<byte> masterSeed,
        ReadOnlySpan<byte> iv,
        KdbxHeader opened,
        Budget budget
    )
    {
        var derivation = KeyDerivation(key);
        using var target = new MemoryStream();
        target.Write([0x03, 0xD9, 0xA2, 0x9A, 0x67, 0xFB, 0x4B, 0xB5]);
        Span<byte> version = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(version, (ushort)summary.Minor);
        BinaryPrimitives.WriteUInt16LittleEndian(version[2..], (ushort)summary.Major);
        target.Write(version);
        Field(
            target,
            HeaderField.Cipher,
            CipherIds.Of(summary.Cipher).ToByteArray(bigEndian: true)
        );
        Field(target, HeaderField.Compression, [(byte)(summary.IsCompressed ? 1 : 0), 0, 0, 0]);
        Field(target, HeaderField.MasterSeed, masterSeed);
        Field(target, HeaderField.Iv, iv);
        Field(target, HeaderField.KeyDerivation, Dictionary(derivation));
        if (opened.PublicCustomData is { } data)
        {
            Field(target, HeaderField.PublicCustomData, Dictionary(data.Items));
        }
        foreach (var field in opened.UnknownFields)
        {
            Field(target, (HeaderField)field.Id, field.Value.Span);
        }
        Field(target, HeaderField.End, "\r\n\r\n"u8);
        // Beside the five fields above and the end, those of other programs. The version is no field.
        budget.CheckHeader(
            (int)target.Length - 12,
            6 + (opened.PublicCustomData is null ? 0 : 1) + opened.UnknownFields.Count,
            Math.Max(derivation.Length, opened.PublicCustomData?.Items.Count ?? 0)
        );
        return target.ToArray();
    }

    private static void Field(Stream target, HeaderField id, ReadOnlySpan<byte> value)
    {
        target.WriteByte((byte)id);
        Sized(target, value);
    }

    private static void Sized(Stream target, ReadOnlySpan<byte> value)
    {
        Span<byte> size = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(size, value.Length);
        target.Write(size);
        target.Write(value);
    }

    private static byte[] Dictionary(IEnumerable<VariantItem> items)
    {
        using var target = new MemoryStream();
        // Version 1.0, the lower byte first.
        target.Write([0, 1]);
        foreach (var item in items)
        {
            target.WriteByte((byte)item.Type);
            Sized(target, Encoding.UTF8.GetBytes(item.Name));
            Sized(target, item.Value.Span);
        }
        target.WriteByte((byte)VariantType.None);
        return target.ToArray();
    }

    private static VariantItem[] KeyDerivation(DerivedKey key)
    {
        var cost = key.Cost;
        return cost.Function == KeyDerivationFunction.AesKdf
            ?
            [
                Id(KeyDerivationIds.AesKdf),
                new VariantItem(VariantType.Unsigned64, "R", Bytes(cost.Passes)),
                new VariantItem(VariantType.Bytes, "S", key.Salt),
            ]
            :
            [
                Id(
                    cost.Function == KeyDerivationFunction.Argon2d
                        ? KeyDerivationIds.Argon2d
                        : KeyDerivationIds.Argon2id
                ),
                new VariantItem(VariantType.Bytes, "S", key.Salt),
                new VariantItem(VariantType.Unsigned32, "P", Bytes(cost.Lanes)),
                new VariantItem(VariantType.Unsigned64, "M", Bytes(cost.Memory)),
                new VariantItem(VariantType.Unsigned64, "I", Bytes(cost.Passes)),
                new VariantItem(VariantType.Unsigned32, "V", Bytes(cost.Argon2Version)),
            ];
    }

    private static VariantItem Id(Guid id) =>
        new(VariantType.Bytes, "$UUID", id.ToByteArray(bigEndian: true));

    private static byte[] Bytes(uint value)
    {
        var bytes = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] Bytes(ulong value)
    {
        var bytes = new byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
        return bytes;
    }
}

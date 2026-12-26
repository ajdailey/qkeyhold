using System.Buffers.Binary;
using System.Security.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Format;

/// <summary>The header of a file and the values only the reader needs.</summary>
/// <param name="Header">The settings.</param>
/// <param name="Salt">The salt of the key derivation.</param>
/// <param name="Bytes">The header as it is in the file.</param>
/// <param name="Hmac">KDBX 4: the HMAC of the header, not verified yet.</param>
/// <param name="MasterSeed">The seed of the keys.</param>
/// <param name="Iv">The start value or nonce of the cipher.</param>
/// <param name="Inner">KDBX 3.1: cipher and key of the protected values.</param>
/// <param name="StartBytes">KDBX 3.1: what the decrypted content starts with.</param>
internal sealed record FileHeader(
    KdbxHeader Header,
    ReadOnlyMemory<byte> Salt,
    byte[] Bytes,
    byte[] Hmac,
    byte[] MasterSeed,
    byte[] Iv,
    (InnerCipherKind Kind, byte[] Key) Inner,
    byte[] StartBytes
);

/// <summary>Reads the unencrypted start of a file and checks its SHA-256 where it has one.</summary>
/// <param name="limits">The most the header may hold.</param>
/// <param name="findings">Learns of what this program does not know.</param>
/// <param name="cancel">Ends the reading.</param>
internal sealed class HeaderReader(KdbxLimits limits, Findings findings, CancellationToken cancel)
{
    private const uint FirstSignature = 0x9AA2D903;

    private const int SeedBytes = 32;

    private readonly Dictionary<HeaderField, byte[]> _fields = [];
    private readonly List<UnknownField> _unknown = [];

    /// <summary>What a value that breaks the format means: KDBX 3.1 has no checksum here.</summary>
    private DatabaseError _invalid = DatabaseError.DamagedHeader;

    /// <summary>Reads the header and the checksums behind it.</summary>
    /// <param name="file">The file from its start.</param>
    internal FileHeader Read(Stream file)
    {
        using var copy = new MemoryStream();
        var source = new ByteReader(file, cancel.ThrowIfCancellationRequested, copy);
        var (major, minor) = ReadVersion(source);
        ReadFields(source, major);
        var bytes = copy.ToArray();
        var hmac = new byte[HMACSHA256.HashSizeInBytes];
        if (major == 4)
        {
            Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
            source.ReadExactly(hash);
            source.ReadExactly(hmac);
            if (!CryptographicOperations.FixedTimeEquals(hash, SHA256.HashData(bytes)))
            {
                throw new KdbxException(DatabaseError.DamagedHeader);
            }
            _invalid = DatabaseError.InvalidContent;
        }
        return Interpret(major, minor, bytes, hmac);
    }

    /// <summary>Whether a file has the signature of KDBX, of its preliminary form or of KDB.</summary>
    internal static bool IsDatabase(ReadOnlySpan<byte> file) =>
        file.Length >= 8
        && BinaryPrimitives.ReadUInt32LittleEndian(file) == FirstSignature
        && BinaryPrimitives.ReadUInt32LittleEndian(file[4..])
            is 0xB54BFB65
                or 0xB54BFB66
                or 0xB54BFB67;

    private (int Major, int Minor) ReadVersion(ByteReader source)
    {
        Span<byte> start = stackalloc byte[8];
        try
        {
            source.ReadExactly(start);
        }
        catch (KdbxException)
        {
            throw new KdbxException(DatabaseError.NotADatabase);
        }
        if (BinaryPrimitives.ReadUInt32LittleEndian(start) != FirstSignature)
        {
            throw new KdbxException(DatabaseError.NotADatabase);
        }
        switch (BinaryPrimitives.ReadUInt32LittleEndian(start[4..]))
        {
            case 0xB54BFB67:
                break;
            case 0xB54BFB65 or 0xB54BFB66:
                throw new KdbxException(DatabaseError.OlderFormat);
            default:
                throw new KdbxException(DatabaseError.NotADatabase);
        }
        int minor = source.ReadUInt16();
        int major = source.ReadUInt16();
        if (major is not (3 or 4) || (major == 3 && minor != 1))
        {
            throw new KdbxException(DatabaseError.UnsupportedVersion);
        }
        if (major == 4 && minor > 1)
        {
            findings.Add(ReadOnlyReason.NewerVersion);
        }
        return (major, minor);
    }

    private void ReadFields(ByteReader source, int major)
    {
        var left = limits.HeaderBytes;
        var fields = 0;
        using var value = new SecretBuffer();
        HeaderField id;
        do
        {
            var number = source.ReadByte();
            id = (HeaderField)number;
            var size = major == 4 ? source.ReadInt32() : source.ReadUInt16();
            if (size < 0)
            {
                throw new KdbxException(DatabaseError.DamagedHeader);
            }
            // The smallest field counts too, so many empty ones end as well.
            left -= Math.Min(size, limits.HeaderBytes) + 5;
            fields++;
            if (left < 0 || fields > limits.HeaderFields)
            {
                throw new KdbxException(DatabaseError.TooLarge);
            }
            value.Clear();
            source.Read(value, size);
            if (id == HeaderField.End && !IsEndMark(value.Span))
            {
                findings.Add(ReadOnlyReason.UnknownHeaderItem);
            }
            if (!IsKnown(id, major))
            {
                // A field of the other version: a KDBX 4 file with it can be refused by other programs or
                // opened with another key, also after a conversion.
                if (IsKnown(id, 3) || IsKnown(id, 4))
                {
                    findings.Add(ReadOnlyReason.UnknownHeaderItem);
                }
                _unknown.Add(new UnknownField(number, value.Span.ToArray()));
            }
            else if (!_fields.TryAdd(id, value.Span.ToArray()))
            {
                throw new KdbxException(DatabaseError.DamagedHeader);
            }
        } while (id != HeaderField.End);
    }

    /// <summary>
    /// Whether the last field holds one of the values clients write, which mean nothing: none, two
    /// line ends, or those of KeeWeb.
    /// </summary>
    private static bool IsEndMark(ReadOnlySpan<byte> value) =>
        value.IsEmpty
        || value.SequenceEqual("\r\n\r\n"u8)
        || value.SequenceEqual((ReadOnlySpan<byte>)[0x00, 0xD0, 0xAD, 0x0A]);

    private static bool IsKnown(HeaderField id, int major) =>
        id switch
        {
            HeaderField.End
            or HeaderField.Cipher
            or HeaderField.Compression
            or HeaderField.MasterSeed
            or HeaderField.Iv => true,
            HeaderField.KeyDerivation or HeaderField.PublicCustomData => major == 4,
            HeaderField.TransformSeed
            or HeaderField.TransformRounds
            or HeaderField.InnerKey
            or HeaderField.StartBytes
            or HeaderField.InnerCipher => major == 3,
            _ => false,
        };

    private FileHeader Interpret(int major, int minor, byte[] bytes, byte[] hmac)
    {
        var cipher = CipherIds.Find(new Guid(Field(HeaderField.Cipher, 16), bigEndian: true))
            ?? throw new KdbxException(DatabaseError.UnsupportedCipher);
        var compression = Number(HeaderField.Compression);
        if (compression > 1)
        {
            throw new KdbxException(DatabaseError.UnsupportedCompression);
        }
        var (cost, salt) =
            major == 4
                ? KeyDerivationReader.Read(
                    VariantReader.Read(
                        Field(HeaderField.KeyDerivation),
                        limits.DictionaryItems,
                        findings
                    )
                )
                : (
                    new KeyDerivationCost(
                        KeyDerivationFunction.AesKdf,
                        BinaryPrimitives.ReadUInt64LittleEndian(
                            Field(HeaderField.TransformRounds, sizeof(ulong))
                        ),
                        0,
                        1
                    ),
                    Field(HeaderField.TransformSeed, SeedBytes)
                );
        var header = new KdbxHeader
        {
            Summary = new DatabaseHeader(major, minor, cipher, compression == 1, cost),
            PublicCustomData = _fields.TryGetValue(HeaderField.PublicCustomData, out var data)
                ? VariantReader.Read(data, limits.DictionaryItems, findings)
                : null,
            UnknownFields = _unknown,
        };
        return new FileHeader(
            header,
            salt,
            bytes,
            hmac,
            Field(HeaderField.MasterSeed, SeedBytes),
            Field(HeaderField.Iv, cipher == DatabaseCipher.Aes256 ? 16 : 12),
            major == 4
                ? default
                : ((InnerCipherKind)Number(HeaderField.InnerCipher), Field(HeaderField.InnerKey)),
            major == 4 ? [] : Field(HeaderField.StartBytes, SeedBytes)
        );
    }

    private uint Number(HeaderField id) =>
        BinaryPrimitives.ReadUInt32LittleEndian(Field(id, sizeof(uint)));

    private byte[] Field(HeaderField id, int? size = null) =>
        _fields.TryGetValue(id, out var value) && (size is null || value.Length == size)
            ? value
            : throw new KdbxException(_invalid);
}

/// <summary>The fields of the header, by their number in the file.</summary>
internal enum HeaderField
{
    End = 0,
    Cipher = 2,
    Compression = 3,
    MasterSeed = 4,
    TransformSeed = 5,
    TransformRounds = 6,
    Iv = 7,
    InnerKey = 8,
    StartBytes = 9,
    InnerCipher = 10,
    KeyDerivation = 11,
    PublicCustomData = 12,
}

using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Crypto;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>
/// Writes files with valid checksums around content that breaks the format, which no client does.
/// All keys and salts but those a test sets are fixed mock values.
/// </summary>
internal sealed partial class MockFile
{
    internal const byte End = 0;

    private static readonly byte[] _seed = Repeat(0x11, 32);
    private static readonly byte[] _iv = Repeat(0x22, 16);
    private static readonly byte[] _innerKey = Repeat(0x33, 64);
    private static readonly byte[] _start = Repeat(0x44, 32);

    /// <summary>The seed of the content key.</summary>
    internal static byte[] Seed => _seed;

    internal string Password { get; init; } = Fixture.Password;

    /// <summary>The key in the key file, or nothing.</summary>
    internal byte[] KeyFile { get; init; } = [];

    internal int Major { get; init; } = 4;

    internal int Minor { get; init; }

    internal bool IsCompressed { get; init; }

    internal int BlockSize { get; init; } = 200;

    /// <summary>
    /// The document. <c>{p:text}</c> becomes the text encrypted with the key stream, in Base64,
    /// <c>{z:text}</c> the same of the compressed text, and <c>{hash}</c> the hash of the header.
    /// </summary>
    internal string Document { get; init; } = Wrap("");

    /// <summary>The document as bytes, in place of <see cref="Document"/>.</summary>
    internal byte[]? RawDocument { get; init; }

    /// <summary>The fields of the header, which a test changes.</summary>
    internal List<(byte Id, byte[] Value)> Fields { get; } = [];

    /// <summary>The fields of the inner header, which a test changes.</summary>
    internal List<(byte Id, byte[] Value)> InnerFields { get; } = [(1, Int32(3)), (2, _innerKey)];

    /// <summary>Changes the blocks, their checksums included.</summary>
    internal Action<List<byte[]>>? ChangeBlocks { get; init; }

    /// <summary>Changes the content of the blocks before they get their checksums.</summary>
    internal Func<byte[], byte[]>? ChangeContent { get; init; }

    /// <summary>A document with these children of the root group, or of <c>Meta</c>.</summary>
    internal static string Wrap(string inGroup, string inMeta = "", string inRoot = "") =>
        $"<KeePassFile><Meta>{inMeta}</Meta><Root><Group><UUID>AQAAAAAAAAAAAAAAAAAAAA==</UUID>"
        + $"{inGroup}</Group>{inRoot}</Root></KeePassFile>";

    /// <summary>An entry with these children.</summary>
    internal static string Entry(string children) =>
        $"<Entry><UUID>AgAAAAAAAAAAAAAAAAAAAA==</UUID>{children}</Entry>";

    internal static MockFile Version4(string? document = null, bool isCompressed = false)
    {
        var file = new MockFile { Document = document ?? Wrap(""), IsCompressed = isCompressed };
        return file.WithFields4();
    }

    internal static MockFile Version3(string? document = null, bool isCompressed = false) =>
        new MockFile
        {
            Major = 3,
            Minor = 1,
            Document = document ?? Wrap("", "<HeaderHash>{hash}</HeaderHash>"),
            IsCompressed = isCompressed,
        }.WithFields3();

    internal MockFile WithFields4()
    {
        Fields.AddRange([
            (2, Convert.FromHexString("31C1F2E6BF714350BE5805216AFC5AFF")),
            (3, Int32(IsCompressed ? 1 : 0)),
            (4, _seed),
            (7, _iv),
            (11, AesKdf()),
            (End, "\r\n\r\n"u8.ToArray()),
        ]);
        return this;
    }

    internal MockFile WithFields3()
    {
        Fields.AddRange([
            (2, Convert.FromHexString("31C1F2E6BF714350BE5805216AFC5AFF")),
            (3, Int32(IsCompressed ? 1 : 0)),
            (4, _seed),
            (5, _seed),
            (6, [1, 0, 0, 0, 0, 0, 0, 0]),
            (7, _iv),
            (8, _innerKey),
            (9, _start),
            (10, Int32(2)),
            (End, "\r\n\r\n"u8.ToArray()),
        ]);
        return this;
    }

    /// <summary>Puts another value into a field of the header.</summary>
    internal MockFile With(byte id, byte[] value)
    {
        Fields[Fields.FindIndex(field => field.Id == id)] = (id, value);
        return this;
    }

    /// <summary>Takes a field out of the header.</summary>
    internal MockFile Without(byte id)
    {
        Fields.RemoveAll(field => field.Id == id);
        return this;
    }

    /// <summary>Adds a field in front of the header's.</summary>
    internal MockFile Plus(byte id, byte[] value)
    {
        Fields.Insert(0, (id, value));
        return this;
    }

    /// <summary>A dictionary for the header.</summary>
    internal static byte[] Dictionary(params (byte Type, string Name, byte[] Value)[] items) =>
        [
            0,
            1,
            .. items.SelectMany(item =>
                (byte[])
                    [
                        item.Type,
                        .. Int32(Encoding.UTF8.GetByteCount(item.Name)),
                        .. Encoding.UTF8.GetBytes(item.Name),
                        .. Int32(item.Value.Length),
                        .. item.Value,
                    ]
            ),
            0,
        ];

    internal static byte[] AesKdf(ulong rounds = 1) =>
        Dictionary(
            (0x42, "$UUID", Convert.FromHexString("C9D9F39A628A4460BF740D08C18A4FEA")),
            (0x42, "S", _seed),
            (0x05, "R", BitConverter.GetBytes(rounds))
        );

    internal static byte[] Argon2(
        ulong passes,
        ulong memory,
        uint lanes,
        uint version = 0x13,
        int saltLength = 32
    ) =>
        Dictionary(
            (0x42, "$UUID", Convert.FromHexString("EF636DDF8C29444B91F7A9A403E30A0C")),
            (0x04, "V", BitConverter.GetBytes(version)),
            (0x42, "S", Repeat(0x55, saltLength)),
            (0x05, "I", BitConverter.GetBytes(passes)),
            (0x05, "M", BitConverter.GetBytes(memory)),
            (0x04, "P", BitConverter.GetBytes(lanes))
        );

    internal static byte[] Int32(int value) => BitConverter.GetBytes(value);

    internal static byte[] Repeat(byte value, int count) => [.. Enumerable.Repeat(value, count)];

    /// <summary>Writes the file.</summary>
    internal byte[] Build()
    {
        byte[] header =
        [
            0x03,
            0xD9,
            0xA2,
            0x9A,
            0x67,
            0xFB,
            0x4B,
            0xB5,
            .. BitConverter.GetBytes((ushort)Minor),
            .. BitConverter.GetBytes((ushort)Major),
            .. Fields.SelectMany(field => Field(field, Major < 4)),
        ];
        using var keys = Keys();
        var content = ChangeContent?.Invoke(Content(header)) ?? Content(header);
        return Major < 4 ? Version3(header, keys, content) : Version4(header, keys, content);
    }

    private byte[] Content(byte[] header)
    {
        using var cipher = InnerCipher.Start(
            Engine.Ciphers,
            Major < 4 ? InnerCipherKind.Salsa20 : InnerCipherKind.ChaCha20,
            _innerKey
        );
        var document = RawDocument
            ?? Encoding.UTF8.GetBytes(
                Placeholder()
                    .Replace(Document, match =>
                    {
                        if (match.Value == "{hash}")
                        {
                            return Convert.ToBase64String(SHA256.HashData(header));
                        }
                        var bytes = Encoding.UTF8.GetBytes(match.Groups[2].Value);
                        bytes = match.Groups[1].Value == "z" ? Compress(bytes) : bytes;
                        cipher.Process(bytes);
                        return Convert.ToBase64String(bytes);
                    })
            );
        byte[] content =
            Major < 4
                ? document
                :
                [
                    .. InnerFields.SelectMany(field => Field(field, false)),
                    .. Field((End, []), false),
                    .. document,
                ];
        return IsCompressed ? Compress(content) : content;
    }

    internal static byte[] Compress(byte[] bytes)
    {
        using var target = new MemoryStream();
        using (var gzip = new GZipStream(target, CompressionMode.Compress))
        {
            gzip.Write(bytes);
        }
        return target.ToArray();
    }

    private byte[] Version4(byte[] header, DatabaseKeys keys, byte[] content)
    {
        using var aes = Aes.Create();
        aes.Key = keys.Cipher.Span.ToArray();
#pragma warning disable CA5401 // A fixed start value, so that a failure repeats.
        var encrypted = aes.EncryptCbc(content, _iv);
#pragma warning restore CA5401
        var blocks = encrypted
            .Chunk(BlockSize)
            .Append([])
            .Select((block, i) => Block4((ulong)i, block))
            .ToList();
        ChangeBlocks?.Invoke(blocks);
        return
        [
            .. header,
            .. SHA256.HashData(header),
            .. HMACSHA256.HashData(HmacKey(ulong.MaxValue), header),
            .. blocks.SelectMany(block => block),
        ];
    }

    private byte[] Version3(byte[] header, DatabaseKeys keys, byte[] content)
    {
        var blocks = content
            .Chunk(BlockSize)
            .Append([])
            .Select(
                (block, i) =>
                    (byte[])
                        [
                            .. Int32(i),
                            .. block.Length == 0 ? new byte[32] : SHA256.HashData(block),
                            .. Int32(block.Length),
                            .. block,
                        ]
            )
            .ToList();
        ChangeBlocks?.Invoke(blocks);
        using var aes = Aes.Create();
        aes.Key = keys.Cipher.Span.ToArray();
#pragma warning disable CA5401 // A fixed start value, so that a failure repeats.
        return
        [
            .. header,
            .. aes.EncryptCbc((byte[])[.. _start, .. blocks.SelectMany(block => block)], _iv),
        ];
#pragma warning restore CA5401
    }

    /// <summary>A block of KDBX 4 with its HMAC.</summary>
    private byte[] Block4(ulong index, byte[] block)
    {
        byte[] tail = [.. Int32(block.Length), .. block];
        return
        [
            .. HMACSHA256.HashData(
                HmacKey(index),
                (byte[])[.. BitConverter.GetBytes(index), .. tail]
            ),
            .. tail,
        ];
    }

    /// <summary>The keys of a file with one round of AES-KDF.</summary>
    private DatabaseKeys Keys()
    {
        using var derived = Derived();
        return new DatabaseKeys(_seed, derived);
    }

    private SecretBytes Derived()
    {
        var key = SHA256.HashData([
            .. SHA256.HashData(Encoding.UTF8.GetBytes(Password)),
            .. KeyFile,
        ]);
        using var composite = new SecretBytes(key);
        return Kdbx.Crypto.AesKdf.Derive(
            composite,
            _seed,
            1,
            TestContext.Current.CancellationToken
        );
    }

    /// <summary>Computed here from the published formula, not by the code under test.</summary>
    private byte[] HmacKey(ulong index)
    {
        using var derived = Derived();
        var secret = SHA512.HashData([.. _seed, .. derived.Span, 1]);
        return SHA512.HashData([.. BitConverter.GetBytes(index), .. secret]);
    }

    private static byte[] Field((byte Id, byte[] Value) field, bool isShort)
    {
        var size = new byte[isShort ? 2 : 4];
        if (isShort)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(size, (ushort)field.Value.Length);
        }
        else
        {
            BinaryPrimitives.WriteInt32LittleEndian(size, field.Value.Length);
        }
        return [field.Id, .. size, .. field.Value];
    }

    [GeneratedRegex(@"\{([pz]):([^}]*)\}|\{hash\}")]
    private static partial Regex Placeholder();
}

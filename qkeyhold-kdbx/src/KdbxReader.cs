using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Crypto;
using QKeyhold.Kdbx.Format;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Xml;

namespace QKeyhold.Kdbx;

/// <summary>
/// Reads KDBX 3.1, 4.0 and 4.1. A newer minor version of 4 opens for reading only. The database of
/// an <see cref="OpenResult.Opened"/> is a <see cref="KdbxDatabase"/>.
/// </summary>
public sealed class KdbxReader : IDatabaseReader
{
    private readonly KdbxLimits _limits;

    /// <summary>Creates a reader.</summary>
    public KdbxReader()
        : this(new KdbxLimits()) { }

    /// <summary>Creates a reader with other limits, for tests.</summary>
    internal KdbxReader(KdbxLimits limits) => _limits = limits;

    /// <inheritdoc/>
    public InspectResult Inspect(Stream file)
    {
        try
        {
            var header = new HeaderReader(_limits, new Findings()).Read(file);
            return new InspectResult.Header(header.Header.Summary);
        }
        catch (KdbxException e)
        {
            return new InspectResult.Refused(e.Error);
        }
    }

    /// <inheritdoc/>
    public OpenResult Open(
        Stream file,
        DatabaseCredentials credentials,
        KeyDerivationLimits limits,
        CancellationToken cancel
    )
    {
        try
        {
            var findings = new Findings();
            var header = new HeaderReader(_limits, findings).Read(file);
            var cost = header.Header.Summary.KeyDerivation;
            if (!limits.Allow(cost))
            {
                return new OpenResult.OverLimit(cost, limits);
            }
            using var keys = DeriveKeys(header, credentials, cancel);
            var budget = new Budget(_limits, cancel);
#pragma warning disable CA2000 // The receiver of the result disposes the database.
            return new OpenResult.Opened(
                header.Header.Summary.Major == 4
                    ? OpenVersion4(new ByteReader(file), header, keys, budget, findings)
                    : OpenVersion3(new ByteReader(file), file, header, keys, budget, findings)
            );
#pragma warning restore CA2000
        }
        catch (KdbxException e)
        {
            return new OpenResult.Refused(e.Error);
        }
        catch (Exception e) when (e is XmlException or InvalidDataException)
        {
            // Every byte that reached the decompression and the document had passed its checksum.
            return new OpenResult.Refused(DatabaseError.InvalidContent);
        }
        catch (CryptographicException)
        {
            // The padding of AES. KDBX 3.1 has nothing that would have found the damage before.
            return new OpenResult.Refused(DatabaseError.DamagedContent);
        }
        catch (OutOfMemoryException)
        {
            return new OpenResult.Refused(DatabaseError.NotEnoughMemory);
        }
    }

    private static DatabaseKeys DeriveKeys(
        FileHeader header,
        DatabaseCredentials credentials,
        CancellationToken cancel
    )
    {
        var settings = header.Header.KeyDerivation;
        using var composite = CompositeKey.Create(credentials);
        using var derived =
            settings.Cost.Function == KeyDerivationFunction.AesKdf
                ? AesKdf.Derive(composite, settings.Salt.Span, settings.Cost.Passes, cancel)
                : Argon2.Derive(composite, settings, cancel);
        return new DatabaseKeys(header.MasterSeed, derived);
    }

    private static KdbxDatabase OpenVersion4(
        ByteReader file,
        FileHeader header,
        DatabaseKeys keys,
        Budget budget,
        Findings findings
    )
    {
        if (!keys.Verify(DatabaseKeys.Header, header.Bytes, [], header.Hmac))
        {
            throw new KdbxException(DatabaseError.WrongKey);
        }
        using var blocks = new HmacBlockStream(file, keys, budget);
        using var content = Decrypt(blocks, header, keys);
#pragma warning disable CA2000 // The database owns the pool; a failure disposes it below.
        var pool = new SecretPool();
#pragma warning restore CA2000
        try
        {
            using var expanded = Expand(content, header);
            using var bounded = new BudgetStream(expanded, budget);
            var inner = InnerHeaderReader.Read(bounded, pool, budget, findings);
            using var cipher = inner.Cipher;
            var parts = ReadDocument(
                bounded,
                new XmlParts(pool, cipher, inner.Attachments, null),
                budget,
                findings
            );
            Finish(content, blocks, file, findings);
            return Build(
                pool,
                header,
                inner.Kind,
                inner.Unknown,
                inner.Attachments,
                parts,
                findings
            );
        }
        catch
        {
            pool.Dispose();
            throw;
        }
    }

    private static KdbxDatabase OpenVersion3(
        ByteReader rest,
        Stream file,
        FileHeader header,
        DatabaseKeys keys,
        Budget budget,
        Findings findings
    )
    {
        using var content = Decrypt(file, header, keys);
        var decrypted = new ByteReader(content);
        CheckStart(decrypted, header);
        using var blocks = new HashedBlockStream(decrypted, budget);
#pragma warning disable CA2000 // The database owns the pool; a failure disposes it below.
        var pool = new SecretPool();
#pragma warning restore CA2000
        try
        {
            using var expanded = Expand(blocks, header);
            using var bounded = new BudgetStream(expanded, budget);
            var attachments = new Dictionary<int, SecretValue>();
            using var cipher = InnerCipher.Start(header.Inner.Kind, header.Inner.Key);
            var parts = ReadDocument(
                bounded,
                new XmlParts(pool, cipher, attachments, SHA256.HashData(header.Bytes)),
                budget,
                findings
            );
            Finish(blocks, content, rest, findings);
            return Build(pool, header, header.Inner.Kind, [], attachments, parts, findings);
        }
        catch
        {
            pool.Dispose();
            throw;
        }
    }

    /// <summary>Compares the start bytes, the only check of the key in KDBX 3.1.</summary>
    private static void CheckStart(ByteReader content, FileHeader header)
    {
        using var start = new SecretBytes(header.StartBytes.Length);
        try
        {
            content.ReadExactly(start.Span);
        }
        catch (CryptographicException)
        {
            // A short file reaches the padding here, and a wrong key makes that wrong too.
            throw new KdbxException(DatabaseError.WrongKeyOrDamaged);
        }
        if (!CryptographicOperations.FixedTimeEquals(start.Span, header.StartBytes))
        {
            throw new KdbxException(DatabaseError.WrongKeyOrDamaged);
        }
    }

    private static Stream Decrypt(Stream source, FileHeader header, DatabaseKeys keys)
    {
        if (header.Header.Summary.Cipher == DatabaseCipher.ChaCha20)
        {
#pragma warning disable CA2000 // The stream disposes the cipher.
            var cipher = StreamCipher.ChaCha20(keys.Cipher.Span, header.Iv);
#pragma warning restore CA2000
            return new ChaCha20Stream(source, cipher);
        }
        using var aes = Aes.Create();
        aes.SetKey(keys.Cipher.Span);
        aes.IV = header.Iv;
        return new CryptoStream(source, aes.CreateDecryptor(), CryptoStreamMode.Read, true);
    }

    private static Stream Expand(Stream source, FileHeader header) =>
        header.Header.Summary.IsCompressed
            ? new GZipStream(source, CompressionMode.Decompress, leaveOpen: true)
            : source;

    private static DocumentParts ReadDocument(
        Stream content,
        XmlParts parts,
        Budget budget,
        Findings findings
    )
    {
        using var reader = XmlReader.Create(content, XmlCursor.Settings);
        using var cursor = new XmlCursor(reader, parts.Cipher, parts.Pool, budget, findings);
        var file = new KdbxList<UnknownElement>();
        var (meta, root, contents) = new DocumentReader(
            cursor,
            parts.HeaderHash,
            parts.Attachments
        ).Read(file);
        return new DocumentParts(file, meta, root, contents);
    }

    /// <summary>
    /// Reads what the document left, so that every block, the last one and the padding are checked.
    /// </summary>
    private static void Finish(Stream first, Stream second, ByteReader file, Findings findings)
    {
        var rest = new byte[4096];
        var more = false;
        foreach (var stream in (Stream[])[first, second])
        {
            while (stream.Read(rest) > 0)
            {
                more = true;
            }
        }
        if (more || !file.IsAtEnd())
        {
            findings.Add(ReadOnlyReason.TrailingData);
        }
    }

    private static KdbxDatabase Build(
        SecretPool pool,
        FileHeader header,
        InnerCipherKind kind,
        List<UnknownField> unknown,
        Dictionary<int, SecretValue> attachments,
        DocumentParts parts,
        Findings findings
    )
    {
        var database = new KdbxDatabase(pool)
        {
            FileHeader = header.Header,
            InnerCipher = kind,
            UnknownInnerFields = unknown,
            Attachments = attachments,
            Meta = parts.Meta,
            Root = parts.Root,
            Contents = parts.Contents,
            ReadOnlyReasons = findings.Reasons,
        };
        foreach (var element in parts.File.UnknownElements)
        {
            database.AddUnknown(element);
        }
        return database;
    }

    private sealed record XmlParts(
        SecretPool Pool,
        StreamCipher Cipher,
        Dictionary<int, SecretValue> Attachments,
        byte[]? HeaderHash
    );

    private sealed record DocumentParts(
        KdbxNode File,
        KdbxMeta Meta,
        KdbxRoot Root,
        DatabaseContents Contents
    );
}

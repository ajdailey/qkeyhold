using System.Security.Cryptography;
using System.Xml;
using QKeyhold.Core.Cryptography;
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
    private readonly KeyDerivationRunner _derivation;
    private readonly IStreamCiphers _ciphers;
    private readonly KdbxLimits _limits;

    /// <summary>Creates a reader.</summary>
    /// <param name="argon2">Derives keys.</param>
    /// <param name="ciphers">Decrypt content and protected values.</param>
    public KdbxReader(IArgon2 argon2, IStreamCiphers ciphers)
        : this(argon2, ciphers, new KdbxLimits()) { }

    /// <summary>Creates a reader with other limits, for tests.</summary>
    internal KdbxReader(IArgon2 argon2, IStreamCiphers ciphers, KdbxLimits limits)
    {
        _derivation = new KeyDerivationRunner(argon2);
        _ciphers = ciphers;
        _limits = limits;
    }

    /// <inheritdoc/>
    public InspectResult Inspect(Stream file, CancellationToken cancel)
    {
        try
        {
            var header = new HeaderReader(_limits, new Findings(), cancel).Read(file);
            return new InspectResult.Header(header.Header.Summary);
        }
        catch (KdbxException e)
        {
            return new InspectResult.Refused(e.Error);
        }
    }

    /// <inheritdoc/>
    public bool IsDatabase(ReadOnlySpan<byte> file) => HeaderReader.IsDatabase(file);

    /// <inheritdoc/>
    public OpenResult Open(
        Stream file,
        DatabaseCredentials credentials,
        KeyDerivationLimits limits,
        CancellationToken cancel
    )
    {
        KeyDerivationCost? tooHigh = null;
        var result = Open(
            file,
            header =>
            {
                using var composite = CompositeKey.Create(credentials, cancel);
                var cost = header.Header.Summary.KeyDerivation;
                // Before the caller is asked to accept a cost that nothing here can pay.
                _derivation.Check(cost);
                if (!limits.Allow(cost))
                {
                    tooHigh = cost;
                    return null;
                }
                return _derivation.Run(composite, cost, header.Salt, cancel);
            },
            cancel
        );
        return result ?? new OpenResult.OverLimit(tooHigh!, limits);
    }

    /// <inheritdoc/>
    public OpenResult Open(Stream file, DerivedKey key, CancellationToken cancel) =>
        Open(
            file,
            header =>
                IsOf(header, key)
                    ? new DerivedKey(key.Key.Copy(), key.Cost, key.Salt)
                    : throw new KdbxException(DatabaseError.WrongKey),
            cancel
        )!;

    /// <inheritdoc/>
    public DatabaseError? Check(
        DatabaseCredentials credentials,
        DerivedKey key,
        CancellationToken cancel
    )
    {
        try
        {
            using var composite = CompositeKey.Create(credentials, cancel);
            using var again = _derivation.Run(composite, key.Cost, key.Salt, cancel);
            return CryptographicOperations.FixedTimeEquals(again.Key.Span, key.Key.Span)
                ? null
                : DatabaseError.WrongKey;
        }
        catch (KdbxException e)
        {
            return e.Error;
        }
        catch (OutOfMemoryException)
        {
            // What the key derivation of the file asks for.
            return DatabaseError.NotEnoughMemory;
        }
    }

    /// <inheritdoc/>
    public KeyFit Fits(Stream file, DerivedKey key, CancellationToken cancel)
    {
        try
        {
            var header = new HeaderReader(_limits, new Findings(), cancel).Read(file);
            if (!IsOf(header, key))
            {
                return KeyFit.Other;
            }
            using var copy = key.Key.Copy();
            using var keys = new DatabaseKeys(header.MasterSeed, copy);
            if (header.Header.Summary.Major == 4)
            {
                return keys.Verify(DatabaseKeys.Header, header.Bytes, [], header.Hmac)
                    ? KeyFit.Fits
                    : KeyFit.Other;
            }
            using var content = Decrypt(file, header, keys);
            CheckStart(new ByteReader(content, cancel.ThrowIfCancellationRequested), header);
            return KeyFit.Fits;
        }
        catch (KdbxException e)
        {
            return e.Error switch
            {
                DatabaseError.OlderFormat
                or DatabaseError.UnsupportedVersion
                or DatabaseError.UnsupportedCipher
                or DatabaseError.UnsupportedCompression
                or DatabaseError.UnsupportedKeyDerivation
                or DatabaseError.WrongKeyOrDamaged => KeyFit.Other,
                _ => KeyFit.Damaged,
            };
        }
    }

    /// <summary>Whether salt and cost of a file are those of a key.</summary>
    private static bool IsOf(FileHeader header, DerivedKey key) =>
        header.Header.Summary.KeyDerivation == key.Cost
        && header.Salt.Span.SequenceEqual(key.Salt.Span);

    /// <summary>Opens a database with the key a function derives; null when it returns none.</summary>
    private OpenResult? Open(
        Stream file,
        Func<FileHeader, DerivedKey?> derive,
        CancellationToken cancel
    )
    {
        try
        {
            var findings = new Findings();
            var header = new HeaderReader(_limits, findings, cancel).Read(file);
#pragma warning disable CA2000 // The receiver of the result disposes both; a failure disposes the key.
            if (derive(header) is not { } derived)
            {
                return null;
            }
            try
            {
                using var keys = new DatabaseKeys(header.MasterSeed, derived.Key);
                var budget = new Budget(_limits, cancel);
                return new OpenResult.Opened(
                    header.Header.Summary.Major == 4
                        ? OpenVersion4(file, header, keys, budget, findings, cancel)
                        : OpenVersion3(file, header, keys, budget, findings, cancel),
                    derived
                );
            }
            catch
            {
                derived.Dispose();
                throw;
            }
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

    private KdbxDatabase OpenVersion4(
        Stream file,
        FileHeader header,
        DatabaseKeys keys,
        Budget budget,
        Findings findings,
        CancellationToken cancel
    )
    {
        if (!keys.Verify(DatabaseKeys.Header, header.Bytes, [], header.Hmac))
        {
            throw new KdbxException(DatabaseError.WrongKey);
        }
        var rest = new ByteReader(file, budget.CheckSource);
        using var blocks = new HmacBlockStream(rest, keys, budget);
        using var content = Decrypt(blocks, header, keys);
#pragma warning disable CA2000 // The database owns the pool; a failure disposes it below.
        var pool = new SecretPool(budget);
#pragma warning restore CA2000
        try
        {
            using var buffers = new GzipBuffers();
            using var expanded = Expand(content, header, budget, buffers);
            using var bounded = new BudgetStream(expanded, budget);
            var inner = InnerHeaderReader.Read(bounded, pool, budget, findings, _ciphers, cancel);
            using var cipher = inner.Cipher;
            var parts = ReadDocument(
                bounded,
                new XmlParts(pool, cipher, inner.Attachments, null),
                budget,
                findings
            );
            Finish(content, blocks, rest, budget, findings);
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

    private KdbxDatabase OpenVersion3(
        Stream file,
        FileHeader header,
        DatabaseKeys keys,
        Budget budget,
        Findings findings,
        CancellationToken cancel
    )
    {
        using var content = Decrypt(file, header, keys);
        var decrypted = new ByteReader(content, budget.CheckSource);
        CheckStart(decrypted, header);
        using var blocks = new HashedBlockStream(decrypted, budget);
#pragma warning disable CA2000 // The database owns the pool; a failure disposes it below.
        var pool = new SecretPool(budget);
#pragma warning restore CA2000
        try
        {
            using var buffers = new GzipBuffers();
            using var expanded = Expand(blocks, header, budget, buffers);
            using var bounded = new BudgetStream(expanded, budget);
            var attachments = new Dictionary<int, SecretValue>();
            using var cipher = InnerCipher.Start(_ciphers, header.Inner.Kind, header.Inner.Key);
            var parts = ReadDocument(
                bounded,
                new XmlParts(pool, cipher, attachments, SHA256.HashData(header.Bytes)),
                budget,
                findings
            );
            Finish(blocks, content, new ByteReader(file, budget.CheckSource), budget, findings);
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

    private Stream Decrypt(Stream source, FileHeader header, DatabaseKeys keys)
    {
        if (header.Header.Summary.Cipher == DatabaseCipher.ChaCha20)
        {
#pragma warning disable CA2000 // The stream disposes the cipher.
            var cipher = _ciphers.ChaCha20(keys.Cipher.Span, header.Iv);
#pragma warning restore CA2000
            return new ChaCha20Stream(source, cipher);
        }
        using var aes = Aes.Create();
        aes.SetKey(keys.Cipher.Span);
        aes.IV = header.Iv;
        return new AesStream(source, aes.CreateDecryptor());
    }

    private static Stream Expand(
        Stream source,
        FileHeader header,
        Budget budget,
        GzipBuffers buffers
    ) =>
        header.Header.Summary.IsCompressed
            ? new GzipContentStream(source, budget, buffers)
            : source;

    private static DocumentParts ReadDocument(
        Stream content,
        XmlParts parts,
        Budget budget,
        Findings findings
    )
    {
        using var input = new ParserInput(content);
        using var reader = XmlCursor.CreateReader(input);
        using var cursor = new XmlCursor(reader, parts.Cipher, parts.Pool, budget, findings);
        var file = new KdbxList<UnknownElement>();
        var (meta, root) = new DocumentReader(cursor, parts.HeaderHash, parts.Attachments).Read(
            file
        );
        return new DocumentParts(file, meta, root);
    }

    /// <summary>
    /// Reads what the document left, so that every block, the last one and the padding are checked.
    /// </summary>
    private static void Finish(
        Stream first,
        Stream second,
        ByteReader file,
        Budget budget,
        Findings findings
    )
    {
        var rest = new byte[4096];
        var more = false;
        foreach (var stream in (Stream[])[first, second])
        {
            while (true)
            {
                budget.CheckCancel();
                if (stream.Read(rest) == 0)
                {
                    break;
                }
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
        List<UnknownInnerField> unknown,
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
        IStreamCipher Cipher,
        Dictionary<int, SecretValue> Attachments,
        byte[]? HeaderHash
    );

    private sealed record DocumentParts(KdbxNode File, KdbxMeta Meta, KdbxRoot Root);
}

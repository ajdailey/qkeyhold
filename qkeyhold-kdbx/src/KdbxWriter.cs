using System.Security.Cryptography;
using QKeyhold.Core.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Crypto;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Format;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Xml;

namespace QKeyhold.Kdbx;

/// <summary>
/// Writes KDBX 4.0 and 4.1 and creates databases. It takes a <see cref="KdbxDatabase"/> only, which
/// <see cref="KdbxReader"/> and <see cref="Create"/> give.
/// </summary>
public sealed class KdbxWriter : IDatabaseWriter
{
    private const int SaltBytes = 32;
    private const int SeedBytes = 32;
    private const int KeyBytes = 32;

    /// <summary>The length the format recommends for ChaCha20.</summary>
    internal const int InnerKeyBytes = 64;

    private readonly KeyDerivationRunner _derivation;
    private readonly IStreamCiphers _ciphers;
    private readonly KdbxLimits _limits;

    /// <summary>Creates a writer.</summary>
    /// <param name="argon2">Derives keys.</param>
    /// <param name="ciphers">Encrypt content and protected values.</param>
    public KdbxWriter(IArgon2 argon2, IStreamCiphers ciphers)
        : this(argon2, ciphers, new KdbxLimits()) { }

    /// <summary>Creates a writer with other limits, for tests.</summary>
    /// <param name="argon2">Derives keys.</param>
    /// <param name="ciphers">Encrypt content and protected values.</param>
    /// <param name="limits">The limits of the reader that is to open the files.</param>
    internal KdbxWriter(IArgon2 argon2, IStreamCiphers ciphers, KdbxLimits limits)
    {
        _derivation = new KeyDerivationRunner(argon2);
        _ciphers = ciphers;
        _limits = limits;
    }

    /// <inheritdoc/>
    public IOpenDatabase Create(NewDatabase settings) =>
        DatabaseFactory.Create(settings, _limits, DateTimeOffset.UtcNow);

    /// <inheritdoc/>
    public DeriveResult DeriveKey(
        DatabaseCredentials credentials,
        KeyDerivationCost cost,
        CancellationToken cancel
    )
    {
        try
        {
            _derivation.CheckNew(cost);
            using var composite = CompositeKey.Create(credentials, cancel);
#pragma warning disable CA2000 // The receiver of the result disposes the key.
            return new DeriveResult.Derived(
                _derivation.Run(
                    composite,
                    // As it is read back: AES-KDF stores nothing but the passes.
                    cost.Function == KeyDerivationFunction.AesKdf
                        ? new KeyDerivationCost(cost.Function, cost.Passes, 0, 1)
                        : cost,
                    RandomNumberGenerator.GetBytes(SaltBytes),
                    cancel
                )
            );
#pragma warning restore CA2000
        }
        catch (KdbxException e)
        {
            return new DeriveResult.Refused(e.Error);
        }
        catch (OutOfMemoryException)
        {
            return new DeriveResult.Refused(DatabaseError.NotEnoughMemory);
        }
    }

    /// <inheritdoc/>
    public WriteResult Write(
        IOpenDatabase database,
        Stream target,
        DerivedKey key,
        bool convertsOldVersion,
        CancellationToken cancel
    )
    {
        if (database is not KdbxDatabase content)
        {
            throw new ArgumentException("No KDBX database.", nameof(database));
        }
        CheckSettings(content.Header, key);
        using var use = content.Use();
        if (content.ReadOnlyReasons.Count > 0)
        {
            return new WriteResult.Refused(WriteError.ReadOnly);
        }
        if (content.Header.Major < 4 && !convertsOldVersion)
        {
            return new WriteResult.Refused(WriteError.OldVersion);
        }
        try
        {
            var newer = VersionNeeds.Of(content);
            var header = Header(content.Header, key.Cost, newer.Count > 0);
            Write(content, target, key, header, cancel);
            target.Flush();
            return new WriteResult.Written(header, newer);
        }
        catch (WriteException e)
        {
            return new WriteResult.Refused(e.Error);
        }
        catch (KdbxException e) when (e.Error == DatabaseError.TooLarge)
        {
            return new WriteResult.Refused(WriteError.TooLarge);
        }
        catch (ObjectDisposedException) when (content.IsClosed)
        {
            return new WriteResult.Refused(WriteError.Closed);
        }
        catch (OutOfMemoryException)
        {
            return new WriteResult.Refused(WriteError.NotEnoughMemory);
        }
    }

    /// <summary>
    /// Checks what callers can make themselves. An undefined value would become another one in the file,
    /// which nobody could open.
    /// </summary>
    private static void CheckSettings(DatabaseHeader header, DerivedKey key)
    {
        if (!Enum.IsDefined(header.Cipher))
        {
            throw new ArgumentException("The cipher is unknown.", nameof(header));
        }
        if (
            key.Key.Length != KeyBytes
            || !(
                key.Cost.Function == KeyDerivationFunction.AesKdf
                    ? key.Salt.Length == SaltBytes
                    : Enum.IsDefined(key.Cost.Function)
                        && Argon2Range.Holds(key.Cost)
                        && key.Cost.Argon2Version is 0x10 or 0x13
                        && key.Salt.Length >= Argon2Range.LeastSalt
            )
        )
        {
            throw new ArgumentException("The key is none of this format.", nameof(key));
        }
    }

    /// <summary>
    /// The header to write: that of the database with the cost of the key, in the lowest version that
    /// holds the content and is not below its own.
    /// </summary>
    private static DatabaseHeader Header(
        DatabaseHeader old,
        KeyDerivationCost cost,
        bool isNewer
    ) =>
        old with
        {
            Major = 4,
            Minor = isNewer || old is { Major: 4, Minor: > 0 } ? 1 : 0,
            KeyDerivation = cost,
        };

    private void Write(
        KdbxDatabase database,
        Stream target,
        DerivedKey key,
        DatabaseHeader header,
        CancellationToken cancel
    )
    {
        var seed = RandomNumberGenerator.GetBytes(SeedBytes);
        var iv = RandomNumberGenerator.GetBytes(header.Cipher == DatabaseCipher.Aes256 ? 16 : 12);
        using var keys = Keys(seed, key);
        var budget = new Budget(_limits, cancel);
        var start = HeaderWriter.Write(header, key, seed, iv, database.FileHeader, budget);
        target.Write(start);
        target.Write(SHA256.HashData(start));
        Span<byte> hmac = stackalloc byte[HMACSHA256.HashSizeInBytes];
        keys.Sign(DatabaseKeys.Header, start, [], hmac);
        target.Write(hmac);

        using var blocks = new HmacBlockWriter(target, keys, cancel);
        using var encryption = Encrypt(blocks, header.Cipher, keys, iv);
        using var gzip = header.IsCompressed ? new GzipWriter(encryption) : null;
        using var output = new ContentOutput((WriteOnlyStream?)gzip ?? encryption, budget);
        WriteContent(database, output);
        output.Complete();
    }

    /// <summary>
    /// The keys of one file, from a copy, because another thread can dispose the key: one of zeros would
    /// encrypt. The copy opens every file with this password, so it does not live until the drive has taken
    /// the content.
    /// </summary>
    private static DatabaseKeys Keys(ReadOnlySpan<byte> seed, DerivedKey key)
    {
        using var copy = key.Key.Copy();
        return new DatabaseKeys(seed, copy);
    }

    private EncryptionStream Encrypt(
        WriteOnlyStream next,
        DatabaseCipher cipher,
        DatabaseKeys keys,
        byte[] iv
    )
    {
#pragma warning disable CA2000 // The stream disposes the cipher.
        if (cipher == DatabaseCipher.ChaCha20)
        {
            return new ChaCha20EncryptionStream(next, _ciphers.ChaCha20(keys.Cipher.Span, iv));
        }
        using var aes = Aes.Create();
        aes.SetKey(keys.Cipher.Span);
#pragma warning disable CA5401 // The start value is random and new for each file.
        aes.IV = iv;
        return new AesEncryptionStream(next, aes.CreateEncryptor());
#pragma warning restore CA5401
#pragma warning restore CA2000
    }

    private void WriteContent(KdbxDatabase database, ContentOutput output)
    {
        using var innerKey = new SecretBytes(InnerKeyBytes);
        RandomNumberGenerator.Fill(innerKey.Span);
        using var cipher = InnerCipher.Start(_ciphers, InnerCipherKind.ChaCha20, innerKey.Span);
        WriteContent(database, output, innerKey, cipher);
    }

    /// <summary>Writes the inner header and the document.</summary>
    /// <param name="database">The database.</param>
    /// <param name="output">The content; it counts against the limits.</param>
    /// <param name="innerKey">The key of the protected values.</param>
    /// <param name="cipher">Their key stream.</param>
    internal static void WriteContent(
        KdbxDatabase database,
        ContentOutput output,
        SecretBytes innerKey,
        IStreamCipher cipher
    )
    {
        var attachments = Attachments(database);
        InnerHeaderWriter.Write(
            output,
            innerKey.Span,
            attachments.OrderBy(each => each.Value).Select(each => each.Key),
            database.UnknownInnerFields
        );
        using var document = new XmlOutput(output, cipher);
        new DocumentWriter(document, attachments).Write(database);
    }

    /// <summary>
    /// Numbers the contents that entries and their versions refer to, each once. One that nothing refers
    /// to any more is left out, so a deleted attachment does not stay in the file.
    /// </summary>
    private static Dictionary<SecretValue, int> Attachments(KdbxDatabase database)
    {
        var numbers = new Dictionary<SecretValue, int>();
        foreach (
            var attachment in database
                .Root.Group.AllVersions()
                .SelectMany(version => version.AttachmentList)
        )
        {
            if (attachment.Content is { } content)
            {
                numbers.TryAdd(content, numbers.Count);
            }
        }
        return numbers;
    }
}

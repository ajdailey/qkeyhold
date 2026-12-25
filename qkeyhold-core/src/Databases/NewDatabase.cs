namespace QKeyhold.Core.Databases;

/// <summary>The settings of a new database. All come from the caller.</summary>
public sealed record NewDatabase
{
    /// <summary>
    /// What a new database gets unless the user chooses otherwise: KDBX 4.0, AES-256, compressed,
    /// Argon2id with 64 MiB, 10 passes and 2 lanes. More memory would keep phones from opening it where
    /// the system gives a program little.
    /// </summary>
    public static DatabaseHeader DefaultHeader { get; } =
        new(
            4,
            0,
            DatabaseCipher.Aes256,
            IsCompressed: true,
            new KeyDerivationCost(KeyDerivationFunction.Argon2id, 10, 64 << 20, 2)
        );

    /// <summary>
    /// Version, cipher, compression and key derivation. The version is KDBX 4.0 or 4.1.
    /// </summary>
    public required DatabaseHeader Header { get; init; }

    /// <summary>The name of the database.</summary>
    public required string Name { get; init; }

    /// <summary>The name of the root group.</summary>
    public required string RootGroupName { get; init; }

    /// <summary>The most earlier versions of an entry; -1 is no limit.</summary>
    public required int HistoryMaxItems { get; init; }

    /// <summary>The most bytes of the earlier versions of an entry; -1 is no limit.</summary>
    public required long HistoryMaxSize { get; init; }

    /// <summary>Whether deleted entries and groups go to a recycle bin.</summary>
    public required bool HasRecycleBin { get; init; }
}

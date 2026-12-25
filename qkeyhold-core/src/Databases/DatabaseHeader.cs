namespace QKeyhold.Core.Databases;

/// <summary>What the unencrypted start of a database says.</summary>
/// <param name="Major">The major version of the format, 3 or 4.</param>
/// <param name="Minor">The minor version.</param>
/// <param name="Cipher">What encrypts the content.</param>
/// <param name="IsCompressed">True when the content is compressed.</param>
/// <param name="KeyDerivation">What turning the password into the key costs.</param>
public sealed record DatabaseHeader(
    int Major,
    int Minor,
    DatabaseCipher Cipher,
    bool IsCompressed,
    KeyDerivationCost KeyDerivation
);

/// <summary>The cipher of a database.</summary>
public enum DatabaseCipher
{
    /// <summary>AES with a 256-bit key, CBC mode.</summary>
    Aes256,

    /// <summary>ChaCha20.</summary>
    ChaCha20,
}

/// <summary>The outcome of <see cref="IDatabaseReader.Inspect"/>.</summary>
public abstract record InspectResult
{
    private InspectResult() { }

    /// <summary>The header.</summary>
    /// <param name="Value">What it says.</param>
    public sealed record Header(DatabaseHeader Value) : InspectResult;

    /// <summary>The file cannot be read.</summary>
    /// <param name="Error">Why.</param>
    public sealed record Refused(DatabaseError Error) : InspectResult;
}

using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx.Model;

/// <summary>The settings in the header of a database.</summary>
public sealed class KdbxHeader
{
    /// <summary>What every reader of the header needs.</summary>
    public required DatabaseHeader Summary { get; init; }

    /// <summary>The key derivation with its salt.</summary>
    public required KeyDerivationSettings KeyDerivation { get; init; }

    /// <summary>The unencrypted data of other programs, or null.</summary>
    public VariantItems? PublicCustomData { get; init; }

    /// <summary>Fields this program does not know, in the order of the file.</summary>
    public IReadOnlyList<UnknownField> UnknownFields { get; init; } = [];
}

/// <summary>A field of the header that this program does not know.</summary>
/// <param name="Id">Its number.</param>
/// <param name="Value">Its bytes.</param>
public sealed record UnknownField(byte Id, ReadOnlyMemory<byte> Value);

/// <summary>A field of the inner header that this program does not know. Its value was encrypted.</summary>
/// <param name="Id">Its number.</param>
/// <param name="Value">Its bytes.</param>
public sealed record UnknownInnerField(byte Id, SecretValue Value);

/// <summary>A key derivation as the file sets it.</summary>
/// <param name="Cost">The function and what it costs.</param>
/// <param name="Salt">The salt of Argon2 or the seed of AES-KDF.</param>
/// <param name="Argon2Version">0x10 or 0x13; 0 for AES-KDF.</param>
public sealed record KeyDerivationSettings(
    KeyDerivationCost Cost,
    ReadOnlyMemory<byte> Salt,
    uint Argon2Version
);

/// <summary>The cipher of the protected values, by its number in the file.</summary>
public enum InnerCipherKind
{
    /// <summary>None; this program does not read such a file.</summary>
    None = 0,

    /// <summary>Salsa20.</summary>
    Salsa20 = 2,

    /// <summary>ChaCha20.</summary>
    ChaCha20 = 3,
}

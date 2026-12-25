using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx.Model;

/// <summary>The settings in the header of a database.</summary>
public sealed class KdbxHeader
{
    /// <summary>What every reader of the header needs.</summary>
    public required DatabaseHeader Summary { get; init; }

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

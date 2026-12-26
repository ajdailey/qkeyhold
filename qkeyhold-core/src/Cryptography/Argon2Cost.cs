namespace QKeyhold.Core.Cryptography;

/// <summary>The variants of Argon2, with their numbers in RFC 9106.</summary>
public enum Argon2Variant
{
    /// <summary>Argon2d: every memory address depends on the password.</summary>
    D = 0,

    /// <summary>Argon2i: no memory address depends on the password.</summary>
    I = 1,

    /// <summary>Argon2id: Argon2i in the first half of the first pass, Argon2d after it.</summary>
    Id = 2,
}

/// <summary>The versions of Argon2, with their numbers in RFC 9106.</summary>
public enum Argon2Version
{
    /// <summary>1.0: a later pass replaces a block.</summary>
    V10 = 0x10,

    /// <summary>1.3: a later pass mixes into the block. The version of the RFC.</summary>
    V13 = 0x13,
}

/// <summary>What one derivation with Argon2 costs.</summary>
/// <param name="Variant">The variant.</param>
/// <param name="Passes">The passes over the memory, at least 1.</param>
/// <param name="Kibibytes">The memory in KiB, at least 8 for each lane.</param>
/// <param name="Lanes">The lanes, 1 to 2^24 - 1. They change the result.</param>
public sealed record Argon2Cost(Argon2Variant Variant, uint Passes, uint Kibibytes, uint Lanes)
{
    /// <summary>The version, 1.3 unless set.</summary>
    public Argon2Version Version { get; init; } = Argon2Version.V13;
}

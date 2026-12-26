namespace QKeyhold.Core.Databases;

/// <summary>A function that turns the credentials into a key slowly.</summary>
public enum KeyDerivationFunction
{
    /// <summary>AES-KDF.</summary>
    AesKdf,

    /// <summary>Argon2d.</summary>
    Argon2d,

    /// <summary>Argon2id.</summary>
    Argon2id,
}

/// <summary>What a database asks for, exactly as its file says.</summary>
/// <param name="Function">The function.</param>
/// <param name="Passes">The rounds of AES-KDF or the passes of Argon2.</param>
/// <param name="Memory">The memory in bytes; 0 for AES-KDF.</param>
/// <param name="Lanes">The degree of parallelism; 1 for AES-KDF.</param>
public sealed record KeyDerivationCost(
    KeyDerivationFunction Function,
    ulong Passes,
    ulong Memory,
    uint Lanes
)
{
    /// <summary>The version of Argon2, 0x10 or 0x13. Without a meaning for AES-KDF.</summary>
    public uint Argon2Version { get; init; } = 0x13;
}

/// <summary>
/// The most a key derivation may cost. The values come from a file nobody has authenticated yet,
/// so they are compared before any memory or time is spent.
/// </summary>
/// <param name="Rounds">The most rounds of AES-KDF.</param>
/// <param name="Memory">The most memory of Argon2 in bytes.</param>
/// <param name="Work">The most bytes Argon2 fills: memory times passes.</param>
/// <param name="Lanes">The most lanes of Argon2, each of which can run on a thread.</param>
public sealed record KeyDerivationLimits(ulong Rounds, ulong Memory, ulong Work, uint Lanes)
{
    /// <summary>What opens without a question. The module README of the reader has the reasons.</summary>
    public static KeyDerivationLimits Default { get; } = new(500_000_000, 1UL << 30, 1UL << 34, 64);

    /// <summary>Tells whether a cost is within these limits.</summary>
    /// <param name="cost">What the file asks for.</param>
    public bool Allow(KeyDerivationCost cost) =>
        cost.Function == KeyDerivationFunction.AesKdf
            ? cost.Passes <= Rounds
            : cost.Memory <= Memory
                && cost.Lanes <= Lanes
                // A division, because the product can pass 64 bits.
                && cost.Passes <= Work / Math.Max(cost.Memory, 1);
}

using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx.Crypto;

/// <summary>What the format and its RFC allow for Argon2.</summary>
internal static class Argon2Range
{
    /// <summary>The shortest salt of RFC 9106.</summary>
    internal const int LeastSalt = 8;

    /// <summary>Whether a cost is one the format has.</summary>
    internal static bool Holds(KeyDerivationCost cost) =>
        cost
            is {
                Passes: >= 1 and <= uint.MaxValue,
                // The KDBX format allows 2^31 - 1 bytes, but clients accept more. This is the most of
                // RFC 9106; what a computer can give is up to the limits.
                Memory: >= 8192 and <= uint.MaxValue * 1024UL,
                Lanes: >= 1 and <= 0x00FFFFFF
            }
        // RFC 9106: at least 8 KiB for each lane.
        && cost.Memory / 1024 >= 8UL * cost.Lanes;
}

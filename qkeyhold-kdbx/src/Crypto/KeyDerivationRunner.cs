using QKeyhold.Core.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;

namespace QKeyhold.Kdbx.Crypto;

/// <summary>Runs the key derivation a cost names.</summary>
/// <param name="argon2">Derives the keys that are not of AES-KDF.</param>
internal sealed class KeyDerivationRunner(IArgon2 argon2)
{
    private const int KeyBytes = 32;

    /// <summary>Checks that the code here can pay a cost.</summary>
    /// <param name="cost">A cost within the format's ranges.</param>
    /// <exception cref="KdbxException">It cannot.</exception>
    internal void Check(KeyDerivationCost cost)
    {
        if (cost.Function != KeyDerivationFunction.AesKdf && !argon2.Supports(Argon2(cost)))
        {
            throw new KdbxException(DatabaseError.UnsupportedKeyDerivation);
        }
    }

    /// <summary>
    /// Checks a cost for a new key. It has to be one other programs take too: <c>docs/format.md</c> has
    /// their limits. A file that has another one keeps it.
    /// </summary>
    /// <exception cref="KdbxException">It is not.</exception>
    internal void CheckNew(KeyDerivationCost cost)
    {
        if (
            cost.Passes is 0 or >= int.MaxValue
            || !Enum.IsDefined(cost.Function)
            || (
                cost.Function != KeyDerivationFunction.AesKdf
                && !(Argon2Range.Holds(cost) && cost.Argon2Version is 0x10 or 0x13)
            )
        )
        {
            throw new KdbxException(DatabaseError.UnsupportedKeyDerivation);
        }
        Check(cost);
    }

    /// <summary>Derives a key.</summary>
    /// <param name="composite">
    /// The credentials, joined. No other thread can dispose them: Argon2 would give the key of zeros.
    /// </param>
    /// <param name="cost">A cost <see cref="Check"/> accepts.</param>
    /// <param name="salt">The salt.</param>
    /// <param name="cancel">Ends the work.</param>
    internal DerivedKey Run(
        SecretBytes composite,
        KeyDerivationCost cost,
        ReadOnlyMemory<byte> salt,
        CancellationToken cancel
    )
    {
#pragma warning disable CA2000 // The derived key disposes its bytes, and the receiver the derived key.
        var key =
            cost.Function == KeyDerivationFunction.AesKdf
                ? AesKdf.Derive(composite, salt.Span, cost.Passes, cancel)
                : argon2.Derive(composite.Span, salt.Span, Argon2(cost), KeyBytes, cancel);
#pragma warning restore CA2000
        return new DerivedKey(key, cost, salt);
    }

    private static Argon2Cost Argon2(KeyDerivationCost cost) =>
        new(
            cost.Function == KeyDerivationFunction.Argon2id ? Argon2Variant.Id : Argon2Variant.D,
            (uint)cost.Passes,
            (uint)(cost.Memory / 1024),
            cost.Lanes
        )
        {
            Version = (Argon2Version)cost.Argon2Version,
        };
}

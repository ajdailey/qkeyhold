using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;

namespace QKeyhold.Kdbx.Crypto;

/// <summary>Runs the key derivation a cost names.</summary>
internal static class KeyDerivationRunner
{
    /// <summary>Checks that the code here can pay a cost.</summary>
    /// <exception cref="KdbxException">It cannot.</exception>
    internal static void Check(KeyDerivationCost cost)
    {
        if (cost.Function != KeyDerivationFunction.AesKdf && !Argon2.Supports(cost))
        {
            throw new KdbxException(DatabaseError.UnsupportedKeyDerivation);
        }
    }

    /// <summary>
    /// Checks a cost for a new key. It has to be one other programs take too: <c>docs/format.md</c> has
    /// their limits. A file that has another one keeps it.
    /// </summary>
    /// <exception cref="KdbxException">It is not.</exception>
    internal static void CheckNew(KeyDerivationCost cost)
    {
        if (
            cost.Passes is 0 or >= int.MaxValue
            || !Enum.IsDefined(cost.Function)
            || (
                cost.Function != KeyDerivationFunction.AesKdf
                && !(Argon2.IsInRange(cost) && cost.Argon2Version is 0x10 or 0x13)
            )
        )
        {
            throw new KdbxException(DatabaseError.UnsupportedKeyDerivation);
        }
        Check(cost);
    }

    /// <summary>Derives a key.</summary>
    /// <param name="composite">The credentials, joined.</param>
    /// <param name="cost">A cost <see cref="Check"/> accepts.</param>
    /// <param name="salt">The salt.</param>
    /// <param name="cancel">Ends the work.</param>
    internal static DerivedKey Run(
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
                : Argon2.Derive(composite, cost, salt, cancel);
#pragma warning restore CA2000
        return new DerivedKey(key, cost, salt);
    }
}

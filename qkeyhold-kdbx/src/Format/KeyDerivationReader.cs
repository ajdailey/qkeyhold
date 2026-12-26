using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Crypto;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Format;

/// <summary>Reads the key derivation of KDBX 4 and checks the ranges the format sets.</summary>
internal static class KeyDerivationReader
{
    /// <summary>Reads the parameters.</summary>
    /// <remarks>
    /// An unknown item would change the derived key, so it is refused instead of a message about a
    /// wrong password.
    /// </remarks>
    internal static (KeyDerivationCost Cost, ReadOnlyMemory<byte> Salt) Read(
        VariantItems parameters
    )
    {
        var id = parameters.GetBytes("$UUID");
        Demand(id is { Length: 16 });
        var number = new Guid(id!.Value.Span, bigEndian: true);
        return number == KeyDerivationIds.AesKdf ? ReadAes(parameters)
            : number == KeyDerivationIds.Argon2d
                ? ReadArgon2(parameters, KeyDerivationFunction.Argon2d)
            : number == KeyDerivationIds.Argon2id
                ? ReadArgon2(parameters, KeyDerivationFunction.Argon2id)
            : throw new KdbxException(DatabaseError.UnsupportedKeyDerivation);
    }

    private static (KeyDerivationCost, ReadOnlyMemory<byte>) ReadAes(VariantItems parameters)
    {
        DemandOnly(parameters, ["$UUID", "S", "R"]);
        var seed = parameters.GetBytes("S");
        var rounds = parameters.GetUInt64("R");
        Demand(seed is { Length: 32 } && rounds is not null);
        return (
            new KeyDerivationCost(KeyDerivationFunction.AesKdf, rounds!.Value, 0, 1),
            seed!.Value
        );
    }

    private static (KeyDerivationCost, ReadOnlyMemory<byte>) ReadArgon2(
        VariantItems parameters,
        KeyDerivationFunction function
    )
    {
        DemandOnly(parameters, ["$UUID", "V", "S", "I", "M", "P"]);
        var salt = parameters.GetBytes("S");
        Demand(
            salt is { Length: >= Argon2Range.LeastSalt }
                && parameters.GetUInt64("I") is not null
                && parameters.GetUInt64("M") is not null
                && parameters.GetUInt32("P") is not null
                && parameters.GetUInt32("V") is not null
        );
        var cost = new KeyDerivationCost(
            function,
            parameters.GetUInt64("I")!.Value,
            parameters.GetUInt64("M")!.Value,
            parameters.GetUInt32("P")!.Value
        )
        {
            Argon2Version = parameters.GetUInt32("V")!.Value,
        };
        Demand(Argon2Range.Holds(cost));
        if (cost.Argon2Version is not (0x10 or 0x13))
        {
            throw new KdbxException(DatabaseError.UnsupportedKeyDerivation);
        }
        return (cost, salt!.Value);
    }

    private static void DemandOnly(VariantItems parameters, string[] names)
    {
        if (parameters.Items.Any(item => !names.Contains(item.Name, StringComparer.Ordinal)))
        {
            throw new KdbxException(DatabaseError.UnsupportedKeyDerivation);
        }
    }

    private static void Demand(bool valid)
    {
        if (!valid)
        {
            throw new KdbxException(DatabaseError.InvalidContent);
        }
    }
}

/// <summary>The numbers of the key derivations in the file.</summary>
internal static class KeyDerivationIds
{
    internal static readonly Guid AesKdf = new("C9D9F39A-628A-4460-BF74-0D08C18A4FEA");
    internal static readonly Guid Argon2d = new("EF636DDF-8C29-444B-91F7-A9A403E30A0C");
    internal static readonly Guid Argon2id = new("9E298B19-56DB-4773-B23D-FC3EC6F0A1E6");
}

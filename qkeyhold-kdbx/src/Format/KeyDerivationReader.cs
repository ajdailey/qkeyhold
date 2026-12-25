using QKeyhold.Core.Databases;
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
    internal static KeyDerivationSettings Read(VariantItems parameters)
    {
        var id = parameters.GetBytes("$UUID");
        Demand(id is { Length: 16 });
        return new Guid(id!.Value.Span, bigEndian: true).ToString("N").ToUpperInvariant() switch
        {
            "C9D9F39A628A4460BF740D08C18A4FEA" => ReadAes(parameters),
            "EF636DDF8C29444B91F7A9A403E30A0C" => ReadArgon2(
                parameters,
                KeyDerivationFunction.Argon2d
            ),
            "9E298B1956DB4773B23DFC3EC6F0A1E6" => ReadArgon2(
                parameters,
                KeyDerivationFunction.Argon2id
            ),
            _ => throw new KdbxException(DatabaseError.UnsupportedKeyDerivation),
        };
    }

    private static KeyDerivationSettings ReadAes(VariantItems parameters)
    {
        DemandOnly(parameters, ["$UUID", "S", "R"]);
        var seed = parameters.GetBytes("S");
        var rounds = parameters.GetUInt64("R");
        Demand(seed is { Length: 32 } && rounds is not null);
        return new KeyDerivationSettings(
            new KeyDerivationCost(KeyDerivationFunction.AesKdf, rounds!.Value, 0, 1),
            seed!.Value,
            0
        );
    }

    private static KeyDerivationSettings ReadArgon2(
        VariantItems parameters,
        KeyDerivationFunction function
    )
    {
        DemandOnly(parameters, ["$UUID", "V", "S", "I", "M", "P"]);
        var version = parameters.GetUInt32("V");
        var salt = parameters.GetBytes("S");
        var passes = parameters.GetUInt64("I");
        var memory = parameters.GetUInt64("M");
        var lanes = parameters.GetUInt32("P");
        Demand(
            version is not null
                && salt is { Length: >= 8 }
                && passes is >= 1 and <= uint.MaxValue
                // The KDBX format allows 2^31 - 1 bytes, but clients accept more. This is the most of
                // RFC 9106; what a computer can give is up to the limits.
                && memory is >= 8192 and <= uint.MaxValue * 1024UL
                && lanes is >= 1 and <= 0x00FFFFFF
                // RFC 9106: at least 8 KiB for each lane. BouncyCastle takes that much whatever the
                // file says, up to 128 GiB.
                && memory / 1024 >= 8UL * lanes
        );
        if (version is not (0x10 or 0x13))
        {
            throw new KdbxException(DatabaseError.UnsupportedKeyDerivation);
        }
        return new KeyDerivationSettings(
            new KeyDerivationCost(function, passes!.Value, memory!.Value, lanes!.Value),
            salt!.Value,
            version.Value
        );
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

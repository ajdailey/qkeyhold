using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using QKeyhold.Core.Cryptography;
using QKeyhold.Core.Security;

namespace QKeyhold.Crypto.Tests;

/// <summary>Argon2 of BouncyCastle, to compare with. It has no cancel.</summary>
internal sealed class BouncyArgon2 : IArgon2
{
    public bool Supports(Argon2Cost cost) => cost.Passes <= int.MaxValue;

    public SecretBytes Derive(
        ReadOnlySpan<byte> password,
        ReadOnlySpan<byte> salt,
        Argon2Cost cost,
        int tagLength,
        CancellationToken cancel
    )
    {
        var generator = new Argon2BytesGenerator();
        generator.Init(
            new Argon2Parameters.Builder((int)cost.Variant)
                .WithVersion((int)cost.Version)
                .WithSalt(salt.ToArray())
                .WithIterations((int)cost.Passes)
                .WithMemoryAsKB((int)cost.Kibibytes)
                .WithParallelism((int)cost.Lanes)
                .Build()
        );
        var tag = new byte[tagLength];
        generator.GenerateBytes(password.ToArray(), tag);
        return new SecretBytes(tag);
    }
}

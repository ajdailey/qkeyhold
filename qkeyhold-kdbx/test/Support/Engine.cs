using QKeyhold.Core.Cryptography;
using QKeyhold.Crypto;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>Readers and writers with the cryptography the program uses.</summary>
internal static class Engine
{
    internal static IArgon2 Argon2 { get; } = new Argon2();

    internal static IStreamCiphers Ciphers { get; } = new StreamCiphers();

    internal static KdbxReader Reader(KdbxLimits? limits = null) =>
        limits is null ? new(Argon2, Ciphers) : new(Argon2, Ciphers, limits);

    internal static KdbxWriter Writer(KdbxLimits? limits = null) =>
        limits is null ? new(Argon2, Ciphers) : new(Argon2, Ciphers, limits);
}

using QKeyhold.Core.Security;

namespace QKeyhold.Core.Databases;

/// <summary>
/// The result of a key derivation, with the salt and the cost it belongs to. It opens a database as
/// the password does. Whoever receives one disposes it, which clears it.
/// </summary>
/// <remarks>
/// A write takes a copy with <see cref="SecretBytes.Copy"/> at its start. A dispose on another thread
/// before that ends the write with an exception, and a later one does not touch it.
/// </remarks>
/// <param name="key">The 32 bytes; this object disposes them.</param>
/// <param name="cost">The function and what it cost.</param>
/// <param name="salt">The salt of Argon2 or the seed of AES-KDF, which is no secret.</param>
public sealed class DerivedKey(SecretBytes key, KeyDerivationCost cost, ReadOnlyMemory<byte> salt)
    : IDisposable
{
    /// <summary>The key.</summary>
    public SecretBytes Key { get; } = key;

    /// <summary>The function and what it cost.</summary>
    public KeyDerivationCost Cost { get; } = cost;

    /// <summary>The salt.</summary>
    public ReadOnlyMemory<byte> Salt { get; } = salt;

    /// <summary>Clears the key.</summary>
    public void Dispose() => Key.Dispose();
}

/// <summary>The outcome of <see cref="IDatabaseWriter.DeriveKey"/>.</summary>
public abstract record DeriveResult
{
    private DeriveResult() { }

    /// <summary>There is a key.</summary>
    /// <param name="Key">The receiver disposes it.</param>
    public sealed record Derived(DerivedKey Key) : DeriveResult;

    /// <summary>There is none.</summary>
    /// <param name="Error">Why.</param>
    public sealed record Refused(DatabaseError Error) : DeriveResult;
}

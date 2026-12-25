using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;

namespace QKeyhold.Kdbx.Crypto;

/// <summary>Argon2d and Argon2id, versions 0x10 and 0x13.</summary>
internal static class Argon2
{
    private const int KeyBytes = 32;

    /// <summary>The shortest salt of RFC 9106.</summary>
    internal const int LeastSalt = 8;

    /// <summary>The most memory BouncyCastle accepts, in KiB: 16 GiB.</summary>
    private const ulong MostKibibytes = 1 << 24;

    /// <summary>Whether a cost is one the format has.</summary>
    internal static bool IsInRange(KeyDerivationCost cost) =>
        cost
            is {
                Passes: >= 1 and <= uint.MaxValue,
                // The KDBX format allows 2^31 - 1 bytes, but clients accept more. This is the most of
                // RFC 9106; what a computer can give is up to the limits.
                Memory: >= 8192 and <= uint.MaxValue * 1024UL,
                Lanes: >= 1 and <= 0x00FFFFFF
            }
        // RFC 9106: at least 8 KiB for each lane. BouncyCastle takes that much whatever the file
        // says, up to 128 GiB.
        && cost.Memory / 1024 >= 8UL * cost.Lanes;

    /// <summary>
    /// Whether BouncyCastle can pay a cost. Its limit on lanes is that of the format, and it has none
    /// on the salt.
    /// </summary>
    /// <param name="cost">A cost within the format's ranges.</param>
    internal static bool Supports(KeyDerivationCost cost) =>
        cost.Passes <= int.MaxValue && cost.Memory / 1024 <= MostKibibytes;

    /// <summary>
    /// Derives a key. With two lanes or more, the lanes are tasks on the thread pool that this call
    /// waits for, and a cancel ends it at the next quarter of a pass. BouncyCastle cannot be stopped
    /// with one lane: the call then runs to its end and the result is dropped.
    /// </summary>
    /// <param name="key">The input.</param>
    /// <param name="cost">Within the format's ranges, and <see cref="Supports"/> is true.</param>
    /// <param name="salt">At least 8 bytes.</param>
    /// <param name="cancel">Ends the work.</param>
    internal static SecretBytes Derive(
        SecretBytes key,
        KeyDerivationCost cost,
        ReadOnlyMemory<byte> salt,
        CancellationToken cancel
    )
    {
        cancel.ThrowIfCancellationRequested();
        var type =
            cost.Function == KeyDerivationFunction.Argon2id
                ? Argon2Parameters.Argon2id
                : Argon2Parameters.Argon2d;
        var generator = new Argon2BytesGenerator(
            new TaskFactory(
                cancel,
                TaskCreationOptions.DenyChildAttach,
                TaskContinuationOptions.None,
                TaskScheduler.Default
            )
        );
        // BouncyCastle takes arrays only.
        var input = GC.AllocateArray<byte>(key.Length, pinned: true);
        var output = GC.AllocateArray<byte>(KeyBytes, pinned: true);
        try
        {
            generator.Init(
                new Argon2Parameters.Builder(type)
                    .WithVersion((int)cost.Argon2Version)
                    .WithSalt(salt.ToArray())
                    .WithIterations((int)cost.Passes)
                    .WithMemoryAsKB((int)(cost.Memory / 1024))
                    .WithParallelism((int)cost.Lanes)
                    .Build()
            );
            key.Span.CopyTo(input);
            generator.GenerateBytes(input, output);
            cancel.ThrowIfCancellationRequested();
            return new SecretBytes(output);
        }
        catch (AggregateException) when (cancel.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancel);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(input);
            CryptographicOperations.ZeroMemory(output);
        }
    }
}

using QKeyhold.Core.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Format;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Tells whether a database could be saved and opened again: it is written as in a save, to nowhere and
/// without encryption, so that every limit is counted by the same code.
/// </summary>
internal static class SizeCheck
{
    private const int SaltBytes = 32;

    /// <summary>Checks a database.</summary>
    /// <exception cref="KdbxException">It is beyond a limit.</exception>
    internal static void Run(KdbxDatabase database, KdbxLimits limits, CancellationToken cancel)
    {
        var budget = new Budget(limits, cancel);
        using var innerKey = new SecretBytes(KdbxWriter.InnerKeyBytes);
        var cost = database.Header.KeyDerivation;
        using var zeros = new SecretBytes(SaltBytes);
        using var key = new DerivedKey(zeros, cost, new byte[SaltBytes]);
        HeaderWriter.Write(
            database.Header,
            key,
            innerKey.Span[..SaltBytes],
            innerKey.Span[..16],
            database.FileHeader,
            budget
        );
        using var nowhere = new Nowhere();
        using var output = new ContentOutput(nowhere, budget);
        using var cipher = new NoCipher();
        KdbxWriter.WriteContent(database, output, innerKey, cipher);
        output.Complete();
    }

    private sealed class Nowhere : WriteOnlyStream
    {
        public override void Write(ReadOnlySpan<byte> buffer) { }

        internal override void Complete() { }
    }

    /// <summary>Leaves the values as they are: nothing keeps what is written.</summary>
    private sealed class NoCipher : IStreamCipher
    {
        public void Process(Span<byte> data) { }

        public void Dispose() { }
    }
}

using QKeyhold.Core.Databases;

namespace QKeyhold.Tool.Tests;

/// <summary>Refuses every file as too costly, and notes what the limits allow.</summary>
internal sealed class CostlyReader : IDatabaseReader
{
    private static readonly KeyDerivationCost _cost = new(
        KeyDerivationFunction.Argon2d,
        3,
        1UL << 32,
        5
    );

    internal List<bool> Allowed { get; } = [];

    public InspectResult Inspect(Stream file, CancellationToken cancel) =>
        throw new NotSupportedException();

    public KeyFit Fits(Stream file, DerivedKey key, CancellationToken cancel) =>
        throw new NotSupportedException();

    public OpenResult Open(
        Stream file,
        DatabaseCredentials credentials,
        KeyDerivationLimits limits,
        CancellationToken cancel
    )
    {
        Allowed.Add(limits.Allow(_cost));
        return new OpenResult.OverLimit(_cost, limits);
    }

    public bool IsDatabase(ReadOnlySpan<byte> file) => throw new NotSupportedException();

    public OpenResult Open(Stream file, DerivedKey key, CancellationToken cancel) =>
        throw new NotSupportedException();

    public DatabaseError? Check(
        DatabaseCredentials credentials,
        DerivedKey key,
        CancellationToken cancel
    ) => throw new NotSupportedException();
}

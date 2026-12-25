namespace QKeyhold.Core.Databases;

/// <summary>The outcome of <see cref="IDatabaseReader.Open(Stream, DatabaseCredentials, KeyDerivationLimits, CancellationToken)"/>.</summary>
public abstract record OpenResult
{
    private OpenResult() { }

    /// <summary>The database is open.</summary>
    /// <param name="Database">The receiver disposes it.</param>
    /// <param name="Key">
    /// The key the file was opened with, for <see cref="IDatabaseWriter.Write"/>. The receiver disposes
    /// it, at once when it will not write.
    /// </param>
    public sealed record Opened(IOpenDatabase Database, DerivedKey Key) : OpenResult;

    /// <summary>
    /// The key derivation costs more than the limits allow, and nothing was derived. Show the cost
    /// and ask; to go on, open again with higher limits.
    /// </summary>
    /// <param name="Cost">What the file asks for.</param>
    /// <param name="Limits">The limits of the call.</param>
    public sealed record OverLimit(KeyDerivationCost Cost, KeyDerivationLimits Limits) : OpenResult;

    /// <summary>The file cannot be opened.</summary>
    /// <param name="Error">Why.</param>
    public sealed record Refused(DatabaseError Error) : OpenResult;
}

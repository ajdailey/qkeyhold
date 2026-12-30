using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Databases;

/// <summary>The outcome of <see cref="DatabaseSession.OpenAsync"/>.</summary>
public abstract record SessionResult
{
    private SessionResult() { }

    /// <summary>The database is open.</summary>
    /// <param name="Session">The receiver disposes it.</param>
    public sealed record Opened(DatabaseSession Session) : SessionResult;

    /// <summary>The store did not give the database.</summary>
    /// <param name="Error">Why.</param>
    public sealed record NotLoaded(LoadError Error) : SessionResult;

    /// <summary>The key file is missing, too large or cannot be read.</summary>
    public sealed record NoKeyFile : SessionResult;

    /// <summary>The database was read and not opened.</summary>
    /// <param name="Result">
    /// An <see cref="OpenResult.OverLimit"/> or <see cref="OpenResult.Refused"/>.
    /// </param>
    public sealed record NotOpened(OpenResult Result) : SessionResult;

    /// <summary>
    /// A recovery file opens, and names a database on another computer. Nothing has contacted that one: ask
    /// the user first.
    /// </summary>
    /// <param name="Place">What the file names.</param>
    public sealed record OnNetwork(DatabaseReference Place) : SessionResult;
}

/// <summary>The outcome of <see cref="DatabaseSession.CreateAsync"/>.</summary>
public abstract record CreateResult
{
    private CreateResult() { }

    /// <summary>The database is in its place and open.</summary>
    /// <param name="Session">The receiver disposes it.</param>
    public sealed record Created(DatabaseSession Session) : CreateResult;

    /// <summary>The database has no key.</summary>
    /// <param name="Reason">
    /// <see cref="KeyChangeResult.NoKeyFile"/>, <see cref="KeyChangeResult.KeyFileIsDatabase"/>,
    /// <see cref="KeyChangeResult.OverLimit"/> or <see cref="KeyChangeResult.Refused"/>.
    /// </param>
    public sealed record NoKey(KeyChangeResult Reason) : CreateResult;

    /// <summary>The store did not save it, or does not know: <see cref="SaveResult.Unknown"/>.</summary>
    /// <param name="Save">Never <see cref="SaveResult.Saved"/>.</param>
    public sealed record NotSaved(SaveResult Save) : CreateResult;
}

/// <summary>
/// The outcome of <see cref="DatabaseSession.ChangeKeyAsync"/> and
/// <see cref="DatabaseSession.ChangeCostAsync"/>.
/// </summary>
public abstract record KeyChangeResult
{
    private KeyChangeResult() { }

    /// <summary>There was a new key.</summary>
    /// <param name="Save">
    /// Whether the database has it: yes after <see cref="SaveResult.Saved"/>, and open after
    /// <see cref="SaveResult.Unknown"/>. <see cref="SaveResult.KeptAside"/> names a file that has it.
    /// </param>
    public sealed record Done(SaveResult Save) : KeyChangeResult;

    /// <summary>
    /// An earlier save or key change is still open, so this one was not tried: its password and key file were
    /// neither checked nor used, and no file has them.
    /// </summary>
    /// <param name="Earlier">
    /// The state of the earlier one: <see cref="SaveResult.Unknown"/> while the file cannot be read, or
    /// <see cref="SaveResult.Changed"/> when it has neither version.
    /// </param>
    public sealed record Unsettled(SaveResult Earlier) : KeyChangeResult;

    /// <summary>The key file is missing, too large or cannot be read. Nothing was saved.</summary>
    public sealed record NoKeyFile : KeyChangeResult;

    /// <summary>
    /// The key file is a KeePass database. One gets another content with each save, and the key would be
    /// lost with the old one. Nothing was saved.
    /// </summary>
    public sealed record KeyFileIsDatabase : KeyChangeResult;

    /// <summary>
    /// The new cost is above the limits under which files open without a question, and it is not the one the
    /// database has. Nothing was derived or saved.
    /// </summary>
    /// <param name="Cost">What was asked for.</param>
    /// <param name="Limits">The limits.</param>
    public sealed record OverLimit(KeyDerivationCost Cost, KeyDerivationLimits Limits)
        : KeyChangeResult;

    /// <summary>There is no new key. Nothing was saved.</summary>
    /// <param name="Error">Why.</param>
    public sealed record Refused(DatabaseError Error) : KeyChangeResult;
}

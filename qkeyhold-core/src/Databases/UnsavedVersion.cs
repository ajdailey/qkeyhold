using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Databases;

/// <summary>
/// A version of a database that never took its place: a recovery file, or a file that a save left beside the
/// database. Dispose it to decide later: it stays and is found at the next unlock.
/// </summary>
public sealed class UnsavedVersion : IDisposable
{
    private RecoverySlot? _slot;

    internal UnsavedVersion(
        DateTime written,
        RecoverySlot? slot,
        (DatabaseReference, DatabaseStamp)? kept,
        DatabaseReference? source,
        bool isBasedOnPresent
    )
    {
        (Written, _slot, Kept) = (written, slot, kept);
        (Source, IsBasedOnPresent) = (source, isBasedOnPresent);
    }

    /// <summary>When it was written, in UTC.</summary>
    public DateTime Written { get; }

    /// <summary>True for a recovery file, false for a file beside the database.</summary>
    public bool IsRecovery => Kept is null;

    /// <summary>
    /// The place of the database the edits were made in, or null when the file does not say. It differs
    /// from the open one after a move, and for a copy of a database, which has the same key. It is for
    /// display: nothing has looked at it.
    /// </summary>
    public DatabaseReference? Source { get; }

    /// <summary>
    /// True when the edits were made to the version that was open at the look. Otherwise the save of the
    /// recovered session returns <see cref="SaveResult.Changed"/>.
    /// </summary>
    public bool IsBasedOnPresent { get; }

    /// <summary>The file beside the database and its version, or null.</summary>
    internal (DatabaseReference Database, DatabaseStamp Stamp)? Kept { get; }

    /// <summary>The recovery file, or null.</summary>
    internal RecoverySlot? Slot => _slot;

    /// <summary>Hands the recovery file over to a session.</summary>
    internal RecoverySlot? TakeSlot() => Interlocked.Exchange(ref _slot, null);

    /// <summary>Lets other sessions find it again. The file stays.</summary>
    public void Dispose() => TakeSlot()?.Dispose();
}

/// <summary>What a look for the versions of a database found.</summary>
/// <param name="Versions">The newest first.</param>
/// <param name="Skipped">
/// The files that are not offered. Only one with <see cref="SkipReason.OtherSession"/> surely belongs to this
/// database.
/// </param>
public sealed record FoundVersions(
    IReadOnlyList<UnsavedVersion> Versions,
    IReadOnlyList<SkippedVersion> Skipped
) : IDisposable
{
    /// <summary>Disposes each version. The files stay.</summary>
    public void Dispose()
    {
        foreach (var version in Versions)
        {
            version.Dispose();
        }
    }
}

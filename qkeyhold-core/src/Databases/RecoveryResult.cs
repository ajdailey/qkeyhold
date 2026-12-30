namespace QKeyhold.Core.Databases;

/// <summary>What became of a recovery file that was due.</summary>
public enum RecoveryResult
{
    /// <summary>Every edit is in the database, a saved copy or the recovery file already.</summary>
    NotNeeded,

    /// <summary>The file has the edits.</summary>
    Written,

    /// <summary>An edit or another write was running, so nothing was tried.</summary>
    Busy,

    /// <summary>The drive or the quota of the account is full.</summary>
    DiskFull,

    /// <summary>The database could not be written; <see cref="DatabaseSession.SaveAsync"/> tells more.</summary>
    Refused,

    /// <summary>The folder or the drive failed.</summary>
    Failed,

    /// <summary>The time was up, or the session ended.</summary>
    Ended,

    /// <summary>There is no folder for recovery files.</summary>
    Off,
}

/// <summary>What became of the edits when a session was locked. The key is cleared in every case.</summary>
public abstract record LockResult
{
    private LockResult() { }

    /// <summary>Every edit is in the database or in a saved copy.</summary>
    public sealed record Complete : LockResult;

    /// <summary>
    /// The edits that are not saved are in the recovery file, which
    /// <see cref="UnsavedVersions.FindAsync"/> finds at the next unlock.
    /// </summary>
    public sealed record Kept : LockResult;

    /// <summary>The recovery file has an earlier state. Edits after it are lost.</summary>
    /// <param name="Written">When it was written, in UTC.</param>
    /// <param name="Reason">Why the last state is not in it.</param>
    public sealed record KeptInPart(DateTime Written, RecoveryResult Reason) : LockResult;

    /// <summary>The edits that were not saved are lost.</summary>
    /// <param name="Reason">Why there is no recovery file.</param>
    public sealed record Lost(RecoveryResult Reason) : LockResult;
}

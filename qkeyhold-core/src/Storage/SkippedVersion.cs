namespace QKeyhold.Core.Storage;

/// <summary>A file with edits that is, or can be, of the open database and is not offered.</summary>
/// <param name="Written">When it was written, in UTC, or null when that is not known.</param>
/// <param name="Reason">Why not.</param>
public sealed record SkippedVersion(DateTime? Written, SkipReason Reason);

/// <summary>Why a file is not offered. It stays in each case.</summary>
public enum SkipReason
{
    /// <summary>
    /// A session of another process has it, one of this process that has ended still writes it, or a save has
    /// the turn of the database. It belongs to the open database, or its start cannot be read.
    /// </summary>
    InUse,

    /// <summary>
    /// A session of another process has it, and its start has another key. It is of another database, or of
    /// this one with an earlier or later key. That is news and no failure: the other process keeps its edits, or
    /// only looks through the files for a moment.
    /// </summary>
    HeldUnknown,

    /// <summary>
    /// Another session of this process, which has not ended, has it or offers it to the user. It belongs to
    /// the open database.
    /// </summary>
    OtherSession,

    /// <summary>
    /// A save on another computer can still use it. The next look after five minutes tells.
    /// </summary>
    TooNew,

    /// <summary>
    /// The account may not read it, or may not write its lock, as on a drive with write protection.
    /// </summary>
    NoAccess,

    /// <summary>
    /// The drive failed or went away, or something else than a file has a name, or than a folder that of the
    /// folder.
    /// </summary>
    Unreadable,

    /// <summary>It is no whole database.</summary>
    Damaged,

    /// <summary>The look had read as much as it may.</summary>
    TooMany,
}

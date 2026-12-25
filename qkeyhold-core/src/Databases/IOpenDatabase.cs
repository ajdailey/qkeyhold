namespace QKeyhold.Core.Databases;

/// <summary>
/// An open database, used by one thread at a time, so nothing changes it during a write. Any thread
/// may dispose it, which clears its protected values, entry fields and attachments; a read of a value
/// that is running still sees the whole value, and a later one fails with
/// <see cref="ObjectDisposedException"/>.
/// </summary>
public interface IOpenDatabase : IDisposable
{
    /// <summary>What the file's header says, checked with the key.</summary>
    DatabaseHeader Header { get; }

    /// <summary>
    /// Takes over the header of a file that was written from this database and is its file now. A
    /// converted database needs no further consent then.
    /// </summary>
    /// <param name="header">The header of <see cref="WriteResult.Written"/>.</param>
    void MarkSaved(DatabaseHeader header);

    /// <summary>
    /// Why the database must not be saved, each reason once: a save would lose or change something. What
    /// this program does not know but keeps whole is no reason. Empty when it can be saved.
    /// </summary>
    IReadOnlyList<ReadOnlyReason> ReadOnlyReasons { get; }

    /// <summary>How much the database holds, counted at each call.</summary>
    DatabaseContents Contents { get; }
}

/// <summary>The number of things in a database.</summary>
/// <param name="Groups">Groups, the root included.</param>
/// <param name="Entries">Entries without their history.</param>
/// <param name="HistoryEntries">Earlier versions of entries, versions inside a version included.</param>
/// <param name="Attachments">Attachments of entries, all versions included.</param>
public sealed record DatabaseContents(int Groups, int Entries, int HistoryEntries, int Attachments);

/// <summary>Why a database is open for reading only.</summary>
public enum ReadOnlyReason
{
    /// <summary>The file has a newer minor version of the format.</summary>
    NewerVersion,

    /// <summary>
    /// The header holds something a save would not write back: a dictionary of a newer version or with
    /// bytes behind its end, an unknown end mark, or a field that only another version of the format has.
    /// </summary>
    UnknownHeaderItem,

    /// <summary>An attachment in the inner header has an unknown flag.</summary>
    UnknownInnerHeaderItem,

    /// <summary>
    /// The document holds something a save would lose or change: an unknown attribute of a known
    /// element, a text between elements, or a known element twice, in a wrong place or in a namespace,
    /// of which programs take different ones. Other unknown elements are kept whole and are no reason,
    /// unless they refer to an attachment by its number.
    /// </summary>
    UnknownContent,

    /// <summary>A value does not have the form the format demands.</summary>
    UnreadableValue,

    /// <summary>A group or an entry has no UUID, or an attachment has no content.</summary>
    MissingContent,

    /// <summary>Bytes follow the end of the database.</summary>
    TrailingData,
}

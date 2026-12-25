namespace QKeyhold.Core.Databases;

/// <summary>
/// An open database, changed by one thread at a time. Any thread may dispose it, which clears its
/// protected values, entry fields and attachments; a read of a value that is running still sees the
/// whole value, and a later one fails with <see cref="ObjectDisposedException"/>.
/// </summary>
public interface IOpenDatabase : IDisposable
{
    /// <summary>What the file's header says, checked with the key.</summary>
    DatabaseHeader Header { get; }

    /// <summary>
    /// Why the database must not be saved, each reason once: it holds something this program does not
    /// understand and could lose. Empty when it can be saved.
    /// </summary>
    IReadOnlyList<ReadOnlyReason> ReadOnlyReasons { get; }

    /// <summary>How much the database holds.</summary>
    DatabaseContents Contents { get; }
}

/// <summary>The number of things in a database.</summary>
/// <param name="Groups">Groups, the root included.</param>
/// <param name="Entries">Entries without their history.</param>
/// <param name="HistoryEntries">Earlier versions of entries.</param>
/// <param name="Attachments">Attachments of entries, history included.</param>
public sealed record DatabaseContents(int Groups, int Entries, int HistoryEntries, int Attachments);

/// <summary>Why a database is open for reading only.</summary>
public enum ReadOnlyReason
{
    /// <summary>The file has a newer minor version of the format.</summary>
    NewerVersion,

    /// <summary>The header, or a dictionary in it, holds an unknown item.</summary>
    UnknownHeaderItem,

    /// <summary>The inner header holds an unknown field or flag.</summary>
    UnknownInnerHeaderItem,

    /// <summary>
    /// The document holds an unknown element, attribute or text, or one twice that belongs there
    /// once.
    /// </summary>
    UnknownContent,

    /// <summary>A value does not have the form the format demands.</summary>
    UnreadableValue,

    /// <summary>A group or an entry has no UUID, or an attachment has no content.</summary>
    MissingContent,

    /// <summary>Bytes follow the end of the database.</summary>
    TrailingData,
}

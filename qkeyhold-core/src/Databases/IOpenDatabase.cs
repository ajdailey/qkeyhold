using QKeyhold.Core.Security;

namespace QKeyhold.Core.Databases;

/// <summary>
/// An open database, used by one thread at a time. An edit fails while something else uses it. Any thread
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
    /// Counts the edits. One that fails or changes nothing leaves it; so does <see cref="KeyChanged"/>,
    /// which belongs to a save.
    /// </summary>
    long Revision { get; }

    /// <summary>
    /// Refuses edits with <see cref="InvalidOperationException"/> until the result is disposed, so that a
    /// file can be written and compared with the same content.
    /// </summary>
    /// <exception cref="InvalidOperationException">An edit runs, or someone else holds it.</exception>
    IDisposable Hold();

    /// <summary>
    /// Refuses each later edit with <see cref="InvalidOperationException"/> for good. One that runs goes on
    /// to its end. Callable from any thread.
    /// </summary>
    void Freeze();

    /// <summary>
    /// Copies the database with its revision, so that it can be written while the original is
    /// edited. An edit that starts meanwhile waits. The copy shares the values: it is of no use once the
    /// original was disposed, and its own dispose leaves the original as it is.
    /// </summary>
    /// <param name="note">
    /// A text in UTF-8 that a file written from the copy holds in its encrypted part, for
    /// <see cref="TakeNote"/>.
    /// </param>
    /// <returns>The receiver disposes it. Null while an edit runs.</returns>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    IOpenDatabase? Snapshot(ReadOnlySpan<byte> note);

    /// <summary>
    /// Takes the note out of a database that was opened from the file of a <see cref="Snapshot"/>.
    /// Afterwards content and version are those of the database that was copied.
    /// </summary>
    /// <returns>The receiver disposes it. Null when the database has none.</returns>
    /// <exception cref="InvalidOperationException">Another operation uses the database.</exception>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    SecretBytes? TakeNote();

    /// <summary>
    /// When the password, the key file or both changed last, in UTC, or null. Set it before the save that
    /// changes the key. It is stored in whole seconds.
    /// </summary>
    DateTime? KeyChanged { get; set; }

    /// <summary>
    /// Compares everything a save has to keep, protected values included, with another database. Left out
    /// is what a save changes on purpose, such as the name of the program that wrote the file.
    /// </summary>
    /// <param name="other">A database of the same format, such as one read back after a write.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <exception cref="ObjectDisposedException">One of the two was disposed.</exception>
    bool HasSameContent(IOpenDatabase other, CancellationToken cancel);

    /// <summary>
    /// Lists groups and entries to browse them. An edit that starts meanwhile waits. The list is of no use
    /// once the database was disposed.
    /// </summary>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>Null while an edit runs.</returns>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    DatabaseList? List(CancellationToken cancel);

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

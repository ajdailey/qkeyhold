namespace QKeyhold.Core.Databases;

/// <summary>The outcome of <see cref="IDatabaseWriter.Write"/>.</summary>
public abstract record WriteResult
{
    private WriteResult() { }

    /// <summary>The target holds the whole database.</summary>
    /// <param name="Header">
    /// What its header says. Give it to <see cref="IOpenDatabase.MarkSaved"/> once the file has taken the
    /// place of the old one.
    /// </param>
    /// <param name="NewerContent">
    /// The content that needs KDBX 4.1, each kind once. The file has that version when there is any.
    /// </param>
    public sealed record Written(DatabaseHeader Header, IReadOnlyList<NewerContent> NewerContent)
        : WriteResult;

    /// <summary>There is no file. The caller discards what the target holds.</summary>
    /// <param name="Error">Why.</param>
    public sealed record Refused(WriteError Error) : WriteResult;
}

/// <summary>Why a database was not written.</summary>
public enum WriteError
{
    /// <summary>
    /// <see cref="IOpenDatabase.ReadOnlyReasons"/> is not empty, so something could be lost. Nothing was
    /// written.
    /// </summary>
    ReadOnly,

    /// <summary>
    /// The database has a version this program does not write, and nobody agreed to a newer one.
    /// Nothing was written.
    /// </summary>
    OldVersion,

    /// <summary>The database was disposed before the end.</summary>
    Closed,

    /// <summary>A text holds a character the format cannot store.</summary>
    InvalidText,

    /// <summary>The content is beyond a size or count this program could read again.</summary>
    TooLarge,

    /// <summary>The computer has too little free memory.</summary>
    NotEnoughMemory,
}

/// <summary>Content that KDBX 4.0 does not have.</summary>
public enum NewerContent
{
    /// <summary>A group has tags.</summary>
    GroupTags,

    /// <summary>The quality of an entry's password is not judged.</summary>
    QualityCheck,

    /// <summary>An icon has a name or a time.</summary>
    IconDetails,

    /// <summary>An item of custom data has a time.</summary>
    CustomDataTimes,
}

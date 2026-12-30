using QKeyhold.Core.Databases;

namespace QKeyhold.Core.Storage;

/// <summary>The outcome of <see cref="IDatabaseStore.SaveAsync"/>.</summary>
public abstract record SaveResult
{
    private SaveResult() { }

    /// <summary>The new version stands whole in the place of the old one.</summary>
    /// <param name="Stamp">The new version.</param>
    public sealed record Saved(DatabaseStamp Stamp) : SaveResult;

    /// <summary>
    /// Another program changed the database since it was opened. Nothing was saved and its version is
    /// untouched. The user decides what happens next. A backup that this save made is kept.
    /// </summary>
    /// <param name="IsMissing">True when the database was deleted, renamed or moved away.</param>
    public sealed record Changed(bool IsMissing) : SaveResult;

    /// <summary>Nothing was saved, and this program left the old version as it was.</summary>
    /// <param name="Error">Why.</param>
    /// <param name="Refusal">What the writer said when the error is <see cref="SaveError.Refused"/>.</param>
    public sealed record Failed(SaveError Error, WriteError? Refusal = null) : SaveResult;

    /// <summary>
    /// The last step failed and the database cannot be read since, so either version can be in place. The
    /// backup of the old one is kept, if the settings ask for backups. Read the database again; never save
    /// a second time without that.
    /// </summary>
    /// <param name="Written">
    /// The new version, which tells the two apart; see <see cref="IDatabaseStore.LookAsync"/>.
    /// </param>
    /// <param name="Kept">
    /// The file that has the new version when it is not in place, which nothing here deletes; null when the
    /// store has none.
    /// </param>
    public sealed record Unknown(DatabaseStamp Written, DatabaseReference? Kept) : SaveResult;

    /// <summary>
    /// The last step failed, and neither the old nor the new version has the name of the database: nothing
    /// has it, or a file that another program or the failed step put there. The new version is whole and
    /// stays in another file, which nothing here deletes.
    /// </summary>
    /// <param name="Database">That file. Its name, not its place, is for the user to see.</param>
    /// <param name="Written">The new version, which tells later whether the file still has it.</param>
    public sealed record KeptAside(DatabaseReference Database, DatabaseStamp Written) : SaveResult;
}

/// <summary>Why a database was not saved.</summary>
public enum SaveError
{
    /// <summary>The writer refused the content.</summary>
    Refused,

    /// <summary>What was read back is not what is in memory, or does not open.</summary>
    Incorrect,

    /// <summary>The computer had too little free memory to check what was written.</summary>
    NotEnoughMemory,

    /// <summary>The key file that becomes part of the key has another content than before, or is missing.</summary>
    KeyFileChanged,

    /// <summary>The database may not be written, or its drive is for reading only.</summary>
    ReadOnly,

    /// <summary>No file can be created in the folder of the database.</summary>
    FolderReadOnly,

    /// <summary>The drive or the quota of the account is full.</summary>
    DiskFull,

    /// <summary>The file is larger than the drive or the account allows.</summary>
    TooLarge,

    /// <summary>Another program holds the database open or keeps changing it.</summary>
    Held,

    /// <summary>The old version could not be copied to the backups.</summary>
    BackupFailed,

    /// <summary>The new version could not get the access rights of the old one.</summary>
    RightsNotCopied,

    /// <summary>A new database would have replaced a file that is there.</summary>
    Exists,

    /// <summary>The database is one of the backups, which are deleted when their number is reached.</summary>
    IsBackup,

    /// <summary>The drive or the network failed.</summary>
    Failed,
}

using QKeyhold.Core.Databases;
using QKeyhold.Core.IO;

namespace QKeyhold.Core.Storage;

/// <summary>
/// Keeps databases. It sees encrypted bytes only, never a password or an entry. A database is a
/// reference that only its own store can read, so a store need not be made of files. The methods can
/// block for as long as the drive takes: call them from a worker. Calls may overlap.
/// </summary>
public interface IDatabaseStore
{
    /// <summary>Reads a database whole, together with the stamp of the version read.</summary>
    /// <param name="database">A reference of this store.</param>
    /// <param name="cancel">Ends the work; <see cref="OperationCanceledException"/> follows.</param>
    Task<LoadResult> OpenAsync(DatabaseReference database, CancellationToken cancel);

    /// <summary>Finds out which of some versions a database has.</summary>
    /// <param name="database">A reference of this store.</param>
    /// <param name="versions">Stamps of this store.</param>
    /// <param name="cancel">Ends the work; <see cref="OperationCanceledException"/> follows.</param>
    Task<VersionResult> LookAsync(
        DatabaseReference database,
        IReadOnlyList<DatabaseStamp> versions,
        CancellationToken cancel
    );

    /// <summary>
    /// Writes a new version. The content is read back and checked, and the version that is replaced has to
    /// be the one the new version is based on. Until the last step the old version stays in place.
    /// </summary>
    /// <param name="database">A reference of this store.</param>
    /// <param name="content">Writes the new version and checks what was written.</param>
    /// <param name="basedOn">
    /// The version the content came from, or null for a database that must not exist yet.
    /// </param>
    /// <param name="cancel">
    /// Ends the work. <see cref="OperationCanceledException"/> means: not saved, the old version is whole
    /// and nothing is left behind. A cancel that comes too late has no effect.
    /// </param>
    Task<SaveResult> SaveAsync(
        DatabaseReference database,
        IStoredContent content,
        DatabaseStamp? basedOn,
        CancellationToken cancel
    );

    /// <summary>
    /// Opens a database to look at its start, before it is worth reading whole. Another program can change
    /// it meanwhile.
    /// </summary>
    /// <param name="database">A reference of this store.</param>
    /// <returns>The receiver disposes it.</returns>
    /// <exception cref="IOException">It cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not read it.</exception>
    Stream OpenStart(DatabaseReference database);

    /// <summary>
    /// Finds the versions that saves of this program left beside a database because its place could not be
    /// taken. Whether they belong to it, only its key tells. A version a running save works on is left out.
    /// </summary>
    /// <param name="database">A reference of this store.</param>
    /// <param name="cancel">Ends the work; <see cref="OperationCanceledException"/> follows.</param>
    Task<KeptVersions> FindKeptAsync(DatabaseReference database, CancellationToken cancel);

    /// <summary>
    /// Deletes such a version, if it is still the one that was read and the database still has the version
    /// that makes it needless.
    /// </summary>
    /// <param name="kept">The version and its stamp.</param>
    /// <param name="database">The database beside it.</param>
    /// <param name="holder">
    /// The version of the database that has the content, or null when the user gave the content up.
    /// </param>
    /// <param name="cancel">Ends the work; <see cref="OperationCanceledException"/> follows.</param>
    /// <returns>Whether it is gone.</returns>
    Task<bool> DeleteKeptAsync(
        (DatabaseReference Database, DatabaseStamp Stamp) kept,
        DatabaseReference database,
        DatabaseStamp? holder,
        CancellationToken cancel
    );

    /// <summary>
    /// Writes down a place and a version, for the encrypted part of a recovery file.
    /// </summary>
    /// <param name="database">A reference of this store.</param>
    /// <param name="stamp">A stamp of this store.</param>
    /// <returns>UTF-8 text. It holds the place, which is private.</returns>
    byte[] Describe(DatabaseReference database, DatabaseStamp stamp);

    /// <summary>
    /// Reads what <see cref="Describe"/> wrote, also in another process. The text can come from somebody
    /// else, so nothing looks at the place: ask <see cref="IsOnNetwork"/> first.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Null when this store cannot read it. <see cref="Locate"/> makes the stamp whole.</returns>
    (DatabaseReference Database, DatabaseStamp Stamp)? Recall(ReadOnlySpan<byte> text);

    /// <summary>
    /// Whether a use of a place can make this computer contact another one, which would learn of it and can
    /// get the sign-in of the account. The answer itself contacts nobody.
    /// </summary>
    /// <param name="database">A reference of this store.</param>
    bool IsOnNetwork(DatabaseReference database);

    /// <summary>Gives a stamp of <see cref="Recall"/> what the drive says about the place.</summary>
    /// <param name="database">The place.</param>
    /// <param name="stamp">The stamp.</param>
    /// <returns>
    /// A stamp of the same version. A save can be based on it once the folder is there.
    /// </returns>
    DatabaseStamp Locate(DatabaseReference database, DatabaseStamp stamp);

    /// <summary>Tells whether a database is the file in a place for recovery, under any name.</summary>
    /// <param name="database">A reference of this store.</param>
    /// <param name="slot">The place.</param>
    /// <returns>Null when the drive cannot tell.</returns>
    /// <exception cref="IOException">The place of the database cannot be followed.</exception>
    bool? IsAt(DatabaseReference database, RecoverySlot slot);

    /// <summary>
    /// A stamp that no version has, for content of an unknown one: a save based on it always finds a change.
    /// </summary>
    /// <param name="database">A reference of this store.</param>
    DatabaseStamp UnknownVersion(DatabaseReference database);

    /// <summary>
    /// Starts to watch a database for changes by other programs. Dispose the result to end it. A drive that
    /// does not answer can hold up this call.
    /// </summary>
    /// <param name="database">A reference of this store.</param>
    /// <returns>Null when the system cannot watch it. The caller then looks at times of its own.</returns>
    IDatabaseWatch? Watch(DatabaseReference database);
}

/// <summary>Tells that a database may have changed.</summary>
public interface IDatabaseWatch : IDisposable
{
    /// <summary>
    /// Whether the watch still sees the place of the database. It does not once the folder was moved or
    /// made again. It asks the drive.
    /// </summary>
    bool IsInPlace();

    /// <summary>
    /// Waits for a possible change, one of this program included, or for the drive to go away or come back
    /// where the system tells that. Changes that follow at once are one. The caller compares the stamp to
    /// find out more.
    /// </summary>
    /// <param name="cancel">Ends the wait; <see cref="OperationCanceledException"/> follows.</param>
    /// <returns>False when the watch has ended, by its dispose or a failure.</returns>
    Task<bool> NextAsync(CancellationToken cancel);
}

/// <summary>A version that a save left beside a database.</summary>
/// <param name="Database">Its file, which opens like any database.</param>
/// <param name="Written">When it was written, in UTC.</param>
public sealed record KeptVersion(DatabaseReference Database, DateTime Written);

/// <summary>What a look for such versions found.</summary>
/// <param name="Versions">The newest first.</param>
/// <param name="Skipped">The files that could not be looked at.</param>
public sealed record KeptVersions(
    IReadOnlyList<KeptVersion> Versions,
    IReadOnlyList<SkippedVersion> Skipped
);

/// <summary>Names a database to the store it came from.</summary>
public abstract class DatabaseReference
{
    /// <summary>
    /// The name without its place, for a title. Untrusted: clean it with <c>HostText</c> to show it.
    /// </summary>
    public abstract string Name { get; }

    /// <summary>Never the place, which is private.</summary>
    public sealed override string ToString() => "(database)";
}

/// <summary>Identifies a version of a database to the store it came from.</summary>
public abstract record DatabaseStamp
{
    /// <summary>Whether two versions of the same store have the same bytes.</summary>
    /// <param name="other">The other stamp.</param>
    public abstract bool HasSameContent(DatabaseStamp other);
}

/// <summary>A new version of a database, as the store asks for it.</summary>
public interface IStoredContent
{
    /// <summary>
    /// True when the version that is replaced has a format this program does not write, so that its
    /// backup is kept for good.
    /// </summary>
    bool ReplacesOldFormat { get; }

    /// <summary>Writes the database.</summary>
    /// <param name="target">An empty stream.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>Null when it was written, or why not.</returns>
    WriteError? Write(Stream target, CancellationToken cancel);

    /// <summary>
    /// Opens what was written and compares it with the content in memory. The store saves nothing
    /// without this call, and nothing after another result than null.
    /// </summary>
    /// <param name="written">The bytes, read back from their start.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>Null when the bytes hold the content, or why they must not replace the old version.</returns>
    Task<SaveError?> CheckAsync(Stream written, CancellationToken cancel);
}

/// <summary>The outcome of <see cref="IDatabaseStore.LookAsync"/>.</summary>
public abstract record VersionResult
{
    private VersionResult() { }

    /// <summary>It has one of them.</summary>
    /// <param name="Index">Which.</param>
    public sealed record Found(int Index) : VersionResult;

    /// <summary>It has none of them.</summary>
    /// <param name="IsMissing">True when there is no database.</param>
    public sealed record Other(bool IsMissing) : VersionResult;

    /// <summary>It could not be read, so nothing is known.</summary>
    public sealed record Unreadable : VersionResult;
}

/// <summary>The outcome of <see cref="IDatabaseStore.OpenAsync"/>.</summary>
public abstract record LoadResult
{
    private LoadResult() { }

    /// <summary>The database was read.</summary>
    /// <param name="Content">The encrypted bytes; the receiver disposes them.</param>
    /// <param name="Stamp">The version of exactly these bytes.</param>
    public sealed record Loaded(SteadyContent Content, DatabaseStamp Stamp) : LoadResult;

    /// <summary>The database was not read.</summary>
    /// <param name="Error">Why.</param>
    public sealed record Failed(LoadError Error) : LoadResult;
}

/// <summary>Why a database was not read from its store.</summary>
public enum LoadError
{
    /// <summary>It does not exist.</summary>
    Missing,

    /// <summary>It is a pipe, a socket or a device.</summary>
    NotAFile,

    /// <summary>It is larger than any database this program opens.</summary>
    TooLarge,

    /// <summary>Another program changed it at every try.</summary>
    Busy,

    /// <summary>The account may not read it, or on Windows another program holds it.</summary>
    NoAccess,

    /// <summary>The drive or the network failed, or another program holds it.</summary>
    Unreadable,
}

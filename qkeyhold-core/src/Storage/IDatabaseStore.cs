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
}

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
public abstract record DatabaseStamp;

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

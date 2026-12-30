using QKeyhold.Core.Storage;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>A store of which a test changes a part.</summary>
internal abstract class PassThroughStore(IDatabaseStore store) : IDatabaseStore
{
    public virtual Task<LoadResult> OpenAsync(
        DatabaseReference database,
        CancellationToken cancel
    ) => store.OpenAsync(database, cancel);

    public virtual Task<VersionResult> LookAsync(
        DatabaseReference database,
        IReadOnlyList<DatabaseStamp> versions,
        CancellationToken cancel
    ) => store.LookAsync(database, versions, cancel);

    public virtual Task<SaveResult> SaveAsync(
        DatabaseReference database,
        IStoredContent content,
        DatabaseStamp? basedOn,
        CancellationToken cancel
    ) => store.SaveAsync(database, content, basedOn, cancel);

    public virtual Task<KeptVersions> FindKeptAsync(
        DatabaseReference database,
        CancellationToken cancel
    ) => store.FindKeptAsync(database, cancel);

    public virtual Task<bool> DeleteKeptAsync(
        (DatabaseReference Database, DatabaseStamp Stamp) kept,
        DatabaseReference database,
        DatabaseStamp? holder,
        CancellationToken cancel
    ) => store.DeleteKeptAsync(kept, database, holder, cancel);

    public virtual byte[] Describe(DatabaseReference database, DatabaseStamp stamp) =>
        store.Describe(database, stamp);

    public virtual (DatabaseReference Database, DatabaseStamp Stamp)? Recall(
        ReadOnlySpan<byte> text
    ) => store.Recall(text);

    public virtual DatabaseStamp UnknownVersion(DatabaseReference database) =>
        store.UnknownVersion(database);

    public virtual Stream OpenStart(DatabaseReference database) => store.OpenStart(database);

    public virtual bool IsOnNetwork(DatabaseReference database) => store.IsOnNetwork(database);

    public virtual DatabaseStamp Locate(DatabaseReference database, DatabaseStamp stamp) =>
        store.Locate(database, stamp);

    public virtual bool? IsAt(DatabaseReference database, RecoverySlot slot) =>
        store.IsAt(database, slot);

    public virtual IDatabaseWatch? Watch(DatabaseReference database) => store.Watch(database);
}

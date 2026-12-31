using QKeyhold.Core.Storage;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>Reports that it does not know how a save ended.</summary>
internal sealed class DoubtfulStore(LocalStore store, string path, bool isMade)
    : PassThroughStore(store)
{
    internal bool IsDown { get; set; }

    /// <summary>Any reference; nothing opens it.</summary>
    internal DatabaseReference Kept { get; } =
        store.Refer("kept.kdbx", Path.GetDirectoryName(path)!);

    public override async Task<VersionResult> LookAsync(
        DatabaseReference database,
        IReadOnlyList<DatabaseStamp> versions,
        CancellationToken cancel
    ) => IsDown ? new VersionResult.Unreadable() : await base.LookAsync(database, versions, cancel);

    public override async Task<SaveResult> SaveAsync(
        DatabaseReference database,
        IStoredContent content,
        DatabaseStamp? basedOn,
        CancellationToken cancel
    )
    {
        if (!IsDown)
        {
            return await base.SaveAsync(database, content, basedOn, cancel);
        }
        var before = File.ReadAllBytes(path);
        var saved = (SaveResult.Saved)await base.SaveAsync(database, content, basedOn, cancel);
        if (!isMade)
        {
            File.WriteAllBytes(path, before);
        }
        return new SaveResult.Unknown(saved.Stamp, Kept);
    }
}

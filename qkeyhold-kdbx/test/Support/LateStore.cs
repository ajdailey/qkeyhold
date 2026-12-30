using QKeyhold.Core.Storage;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>Does something between the end of a save and the moment the session learns of it.</summary>
internal sealed class LateStore(IDatabaseStore store) : PassThroughStore(store)
{
    internal Action? AfterSave { get; set; }

    public override async Task<SaveResult> SaveAsync(
        DatabaseReference database,
        IStoredContent content,
        DatabaseStamp? basedOn,
        CancellationToken cancel
    )
    {
        var result = await base.SaveAsync(database, content, basedOn, cancel);
        AfterSave?.Invoke();
        return result;
    }
}

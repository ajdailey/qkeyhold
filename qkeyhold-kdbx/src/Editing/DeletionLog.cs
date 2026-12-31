using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>Notes what is deleted for good, so that a merge does not bring it back.</summary>
/// <param name="database">Has the list.</param>
internal sealed class DeletionLog(KdbxDatabase database)
{
    /// <summary>
    /// Notes everything one edit deletes, also at the limit of the memory: otherwise a full database
    /// could not become smaller. A list as long as the reader takes loses its oldest notes, and of more
    /// new ones than that only the first are kept.
    /// </summary>
    internal void Note(IEnumerable<Guid?> ids, DateTime now)
    {
        var budget = database.Pool.Budget;
        KdbxDeletedObject[] added =
        [
            .. ids.Take(budget.MostObjects)
                .Select(id => new KdbxDeletedObject { Id = id, DeletionTime = now }),
        ];
        var notes = (database.Root.DeletedObjects ??= new()).ItemList;
        var dropped = Oldest(notes, notes.Count + added.Length - budget.MostObjects);
        // First the one that can fail for want of memory, so that no old note is gone without a new one.
        notes.AddRange(added);
        notes.RemoveAll(dropped.Contains);
        // The unknown elements of a dropped note stay counted: the pool still has their texts.
        budget.RetainAlways(
            added.Sum(each => ModelSize.Of(each)) - dropped.Sum(each => ModelSize.Of(each))
        );
        // A deletion is never refused for its count of elements.
        database.Counter.Forget();
    }

    /// <summary>
    /// The notes of the earliest deletions. One without a time comes before all others, and equal times
    /// keep the order of the list.
    /// </summary>
    internal static HashSet<KdbxDeletedObject> Oldest(List<KdbxDeletedObject> notes, int count) =>
        count <= 0
            ? []
            : [.. notes.OrderBy(each => each.DeletionTime ?? DateTime.MinValue).Take(count)];

    /// <summary>The identities of groups, each before those of its entries.</summary>
    internal static IEnumerable<Guid?> Ids(IEnumerable<KdbxGroup> groups) =>
        groups.SelectMany(group => group.EntryList.Select(entry => entry.Id).Prepend(group.Id));

    /// <summary>Drops what refers to deleted groups.</summary>
    internal void Forget(IEnumerable<KdbxGroup> groups, DateTime now)
    {
        var meta = database.Meta;
        foreach (var group in groups)
        {
            if (group.Id == meta.RecycleBin)
            {
                (meta.RecycleBin, meta.RecycleBinChanged) = (Guid.Empty, now);
            }
            if (group.Id == meta.EntryTemplatesGroup)
            {
                (meta.EntryTemplatesGroup, meta.EntryTemplatesGroupChanged) = (Guid.Empty, now);
            }
        }
    }
}

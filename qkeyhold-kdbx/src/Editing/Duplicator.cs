using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>Copies items with new identities and times and without their history.</summary>
/// <param name="database">Counts the memory.</param>
internal sealed class Duplicator(KdbxDatabase database)
{
    internal KdbxEntry Copy(KdbxEntry entry, DateTime now)
    {
        var copy = new KdbxEntry();
        ModelCopy.Copy(entry, copy);
        copy.Id = DatabaseFactory.NewId();
        copy.PreviousParentGroup = null;
        copy.Times = Copy(copy.Times, now);
        database.Pool.Budget.Retain(ModelCopy.Memory(copy));
        return copy;
    }

    internal KdbxGroup Copy(KdbxGroup group, DateTime now)
    {
        var copy = new KdbxGroup();
        ModelCopy.Copy(group, copy);
        copy.Id = DatabaseFactory.NewId();
        copy.PreviousParentGroup = null;
        copy.LastTopVisibleEntry = null;
        copy.Times = Copy(copy.Times, now);
        database.Pool.Budget.Retain(ModelSize.Of(copy) + ModelSize.Of(copy.Times));
        copy.EntryList.AddRange(group.EntryList.Select(entry => Copy(entry, now)));
        copy.GroupList.AddRange(group.GroupList.Select(each => Copy(each, now)));
        return copy;
    }

    /// <summary>The times of a new item with the expiry and the unknown elements of another.</summary>
    private static KdbxTimes Copy(KdbxTimes? times, DateTime now)
    {
        var copy = DatabaseFactory.NewTimes(now);
        if (times is not null)
        {
            copy.Expires = times.Expires ?? false;
            copy.Expiry = times.Expiry ?? now;
            copy.ShareUnknown(times);
        }
        return copy;
    }
}

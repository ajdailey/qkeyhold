using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>Keeps earlier versions of entries within the limits of the database.</summary>
/// <param name="database">Has the limits.</param>
internal sealed class HistoryKeeper(KdbxDatabase database)
{
    /// <summary>
    /// Adds the present content of an entry to its history, then drops the oldest versions above a
    /// limit. A database without a limit in the file, and -1, keep all.
    /// </summary>
    internal static void Keep(KdbxEntry entry, KdbxEntry version, int drop)
    {
        var versions = (entry.History ??= new()).ItemList;
        versions.Add(version);
        versions.RemoveRange(0, drop);
    }

    /// <summary>Finds what <see cref="Keep"/> does and changes nothing.</summary>
    /// <returns>The new version, how many of the oldest go, and what that adds.</returns>
    internal (KdbxEntry Version, int Drop, ModelCount Difference) Plan(KdbxEntry entry)
    {
        var version = new KdbxEntry();
        ModelCopy.Copy(entry, version);
        KdbxEntry[] versions = [.. entry.History?.ItemList ?? [], version];
        var drop = 0;
        if (database.Meta.HistoryMaxItems is { } items and >= 0)
        {
            drop = Math.Max(0, versions.Length - items);
        }
        if (database.Meta.HistoryMaxSize is { } most and >= 0)
        {
            var size = versions.Skip(drop).Sum(ModelCopy.Size);
            while (size > most)
            {
                size -= ModelCopy.Size(versions[drop]);
                drop++;
            }
        }
        var difference =
            ModelCount.Of(version) + ModelCount.OfElements(entry.History is null ? 1 : 0);
        foreach (var dropped in versions.Take(drop))
        {
            difference -= ModelCount.Of(dropped);
        }
        return (version, drop, difference);
    }
}

using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>An item of custom data that is not the same in both versions.</summary>
internal readonly record struct DataDifference(string? Key, MergeSide Source, MergeEffect Effect);

/// <summary>
/// Merges the custom data of the database or of a group item by item. The format notes no deletion of one, so
/// an item that only one version has stays.
/// </summary>
/// <param name="digest">Compares the values.</param>
internal sealed class DataMerger(ContentDigest digest)
{
    /// <summary>
    /// KeePassXC writes the time of a change here, also when it only saves what another client wrote. It is a
    /// trace and no content.
    /// </summary>
    internal const string ClientTime = "_LAST_MODIFIED";

    /// <summary>Merges two lists.</summary>
    /// <param name="open">That of the open database, or null.</param>
    /// <param name="other">That of the other version, or null.</param>
    /// <param name="newer">The version that is newer as a whole, for items without a time, or null.</param>
    /// <param name="differences">Gets what is not the same.</param>
    internal KdbxList<KdbxCustomData>? Merge(
        KdbxList<KdbxCustomData>? open,
        KdbxList<KdbxCustomData>? other,
        MergeSide? newer,
        List<DataDifference> differences
    )
    {
        if (open is null && other is null)
        {
            return null;
        }
        var result = new KdbxList<KdbxCustomData>();
        var effect = UnknownMerger.Merge(digest, result, open, other, newer);
        if (!effect.IsNone)
        {
            differences.Add(new(null, newer ?? MergeSide.Open, effect));
        }
        var others = Numbered(other);
        foreach (var (key, item) in Numbered(open).Until(digest.Cancel))
        {
            if (others.Remove(key, out var second))
            {
                result.ItemList.Add(Merge(item, second, newer, differences));
                continue;
            }
            result.ItemList.Add(item);
            differences.Add(new(item.Key, MergeSide.Open, new(false, true, false)));
        }
        foreach (var item in others.Values.Until(digest.Cancel))
        {
            result.ItemList.Add(Copy(item));
            differences.Add(new(item.Key, MergeSide.Other, new(true, false, false)));
        }
        differences.RemoveAll(each => each.Key == ClientTime);
        return result;
    }

    private KdbxCustomData Merge(
        KdbxCustomData open,
        KdbxCustomData other,
        MergeSide? newer,
        List<DataDifference> differences
    )
    {
        var order = MergeTime.Compare(open.LastModificationTime, other.LastModificationTime);
        var isSame = digest.Value(open.Value) == digest.Value(other.Value);
        var side =
            order > 0 || (order == 0 && isSame) ? MergeSide.Open
            : order < 0 ? MergeSide.Other
            : newer
                ?? (digest.Compare(open.Value, other.Value) > 0 ? MergeSide.Open : MergeSide.Other);
        var result = Copy(side == MergeSide.Open ? open : other);
        var effect = UnknownMerger.Merge(digest, result, open, other, side);
        if (!isSame)
        {
            effect |= new MergeEffect(side == MergeSide.Other, side == MergeSide.Open, true);
        }
        if (!effect.IsNone)
        {
            differences.Add(new(open.Key, side, effect));
        }
        return result;
    }

    private static KdbxCustomData Copy(KdbxCustomData item)
    {
        var copy = new KdbxCustomData
        {
            Key = item.Key,
            Value = item.Value,
            LastModificationTime = item.LastModificationTime,
        };
        copy.ShareUnknown(item);
        return copy;
    }

    /// <summary>A file can have a name twice: the first of each belong together, and so on.</summary>
    private Dictionary<(string?, int), KdbxCustomData> Numbered(KdbxList<KdbxCustomData>? list)
    {
        Dictionary<string, int> counts = [];
        Dictionary<(string?, int), KdbxCustomData> items = [];
        foreach (var item in (list?.ItemList ?? []).Until(digest.Cancel))
        {
            var name = item.Key ?? "";
            var number = counts.GetValueOrDefault(name);
            counts[name] = number + 1;
            items.Add((name, number), item);
        }
        return items;
    }
}

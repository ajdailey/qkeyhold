using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>What a merge of parts says about them.</summary>
/// <param name="ChangesOpen">Whether the open database gets something.</param>
/// <param name="ChangesOther">Whether the other version does not have all of the result.</param>
/// <param name="IsLost">Whether a value is gone.</param>
internal readonly record struct MergeEffect(bool ChangesOpen, bool ChangesOther, bool IsLost)
{
    internal bool IsNone => this == default;

    public static MergeEffect operator |(MergeEffect one, MergeEffect other) =>
        new(
            one.ChangesOpen || other.ChangesOpen,
            one.ChangesOther || other.ChangesOther,
            one.IsLost || other.IsLost
        );
}

/// <summary>
/// Merges what this program does not know, outside of entries: an element that only one version has stays, and
/// of two with the same name the one of the newer part wins.
/// </summary>
internal static class UnknownMerger
{
    /// <summary>Gives a node of the result the unknown elements of both versions.</summary>
    /// <param name="digest">Compares them.</param>
    /// <param name="result">The node, which can be that of the open database.</param>
    /// <param name="open">The node of the open database, or null.</param>
    /// <param name="other">That of the other version, or null.</param>
    /// <param name="newer">The version that is newer, or null when nobody can tell.</param>
    internal static MergeEffect Merge(
        ContentDigest digest,
        KdbxNode result,
        KdbxNode? open,
        KdbxNode? other,
        MergeSide? newer
    )
    {
        var (own, others) = (open?.UnknownElements ?? [], other?.UnknownElements ?? []);
        if (own.Count == 0 && others.Count == 0)
        {
            result.SetUnknown(null);
            return default;
        }
        var (ownNames, otherNames) = (Group(digest, own), Group(digest, others));
        List<UnknownElement> elements = [];
        var effect = default(MergeEffect);
        foreach (var name in ownNames.Keys.Union(otherNames.Keys))
        {
            var one = ownNames.GetValueOrDefault(name) ?? [];
            var two = otherNames.GetValueOrDefault(name) ?? [];
            var isSame = one.Select(each => each.Mark).SequenceEqual(two.Select(each => each.Mark));
            var takesOpen =
                isSame
                || two.Count == 0
                || (one.Count > 0 && (newer ?? Order(digest, one, two)) == MergeSide.Open);
            elements.AddRange((takesOpen ? one : two).Select(each => each.Element));
            effect |= new MergeEffect(
                !takesOpen,
                takesOpen && !isSame,
                !isSame && one.Count > 0 && two.Count > 0
            );
        }
        result.SetUnknown(Placed(elements));
        return effect;
    }

    /// <summary>
    /// Joins what stands unknown beside the earlier versions of an entry, which are merged one by one.
    /// </summary>
    /// <param name="digest">Compares the elements.</param>
    /// <param name="node">The entry; it becomes a copy when it is that of the open database and changes.</param>
    /// <param name="open">It in the open database.</param>
    /// <param name="other">It in the other version.</param>
    /// <param name="newer">The version that wins.</param>
    internal static MergeEffect Join(
        ContentDigest digest,
        ref KdbxEntry node,
        KdbxEntry open,
        KdbxEntry other,
        MergeSide newer
    )
    {
        if (
            (open.History?.UnknownElements.Count ?? 0) + (other.History?.UnknownElements.Count ?? 0)
            == 0
        )
        {
            return default;
        }
        var list = new KdbxList<KdbxEntry>();
        list.ItemList.AddRange(node.History?.ItemList ?? []);
        var effect = Merge(digest, list, open.History, other.History, newer);
        if (node == open)
        {
            node = new KdbxEntry();
            ModelCopy.Copy(open, node);
        }
        node.History = list;
        return effect;
    }

    /// <summary>Two elements of different versions can have the same place among their neighbors.</summary>
    private static List<UnknownElement> Placed(List<UnknownElement> elements)
    {
        List<UnknownElement> placed = [];
        var next = 0;
        foreach (var element in elements.OrderBy(element => element.Index))
        {
            placed.Add(element.Index >= next ? element : element with { Index = next });
            next = placed[^1].Index + 1;
        }
        return placed;
    }

    /// <summary>As different names are few, their order in the file does not matter here.</summary>
    private static Dictionary<string, List<(ContentMark Mark, UnknownElement Element)>> Group(
        ContentDigest digest,
        IReadOnlyList<UnknownElement> elements
    )
    {
        Dictionary<string, List<(ContentMark, UnknownElement)>> names = [];
        foreach (var element in elements)
        {
            if (!names.TryGetValue(element.Name, out var list))
            {
                names.Add(element.Name, list = []);
            }
            list.Add((digest.Unknown(element), element));
        }
        return names;
    }

    private static MergeSide Order(
        ContentDigest digest,
        List<(ContentMark Mark, UnknownElement Element)> one,
        List<(ContentMark Mark, UnknownElement Element)> two
    )
    {
        for (var i = 0; i < Math.Min(one.Count, two.Count); i++)
        {
            if (one[i].Mark != two[i].Mark)
            {
                return digest.Compare(one[i].Element, two[i].Element) > 0
                    ? MergeSide.Open
                    : MergeSide.Other;
            }
        }
        return one.Count > two.Count ? MergeSide.Open : MergeSide.Other;
    }
}

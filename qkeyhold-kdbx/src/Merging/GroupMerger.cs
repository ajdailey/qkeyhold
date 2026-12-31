using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>A group of the result without its content.</summary>
/// <param name="Node">The group.</param>
/// <param name="Winner">The version whose properties it has.</param>
/// <param name="Parts">What differed, or nothing.</param>
/// <param name="Effect">What that changes.</param>
internal readonly record struct GroupResult(
    KdbxGroup Node,
    MergeSide Winner,
    MergeParts Parts,
    MergeEffect Effect
);

/// <summary>
/// Merges the properties of two versions of a group. Those of the version changed last are taken as a whole. A
/// group has no history, so the others are gone; only custom data is merged item by item.
/// </summary>
/// <param name="digest">Compares contents.</param>
internal sealed class GroupMerger(ContentDigest digest)
{
    private readonly DataMerger _data = new(digest);

    /// <summary>Merges the two, but for their place.</summary>
    internal GroupResult Merge(KdbxGroup open, KdbxGroup other)
    {
        var isSame = digest.Group(open) == digest.Group(other);
        var order = MergeTime.Compare(open.Times?.Modified, other.Times?.Modified);
        var side =
            order > 0 || (order == 0 && (isSame || digest.Compare(open, other) > 0))
                ? MergeSide.Open
                : MergeSide.Other;
        var newer = order == 0 && isSame ? (MergeSide?)null : side;
        var node = new KdbxGroup();
        ModelCopy.Copy(side == MergeSide.Open ? open : other, node);

        List<DataDifference> differences = [];
        node.CustomData = _data.Merge(open.CustomData, other.CustomData, newer, differences);
        var effect = UnknownMerger.Merge(digest, node, open, other, newer);
        if (node.Times is not null)
        {
            effect |= UnknownMerger.Merge(digest, node.Times, open.Times, other.Times, newer);
        }
        effect = differences.Aggregate(effect, (all, each) => all | each.Effect);
        var parts = effect.IsNone ? MergeParts.None : MergeParts.OtherData;
        if (isSame && order != 0)
        {
            parts = parts == MergeParts.None ? MergeParts.Time : parts;
            effect |= new MergeEffect(side == MergeSide.Other, side == MergeSide.Open, false);
        }
        if (!isSame)
        {
            parts |= digest.Differences(open, other);
            effect |= new MergeEffect(side == MergeSide.Other, side == MergeSide.Open, true);
        }
        return new(node, side, parts, effect);
    }
}

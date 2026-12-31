using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Merges the custom icons by their UUID. The same image under two of them stays twice, because the entries
/// of a client that merges later name the one or the other.
/// </summary>
/// <param name="open">The open database.</param>
/// <param name="other">The other version.</param>
/// <param name="meta">Gets the icons and the differences.</param>
/// <param name="digest">Compares images.</param>
/// <param name="unused">Deleted icons that nothing in the result needs, from an earlier pass.</param>
internal sealed class IconMerger(
    SideIndex open,
    SideIndex other,
    MetaMerger meta,
    ContentDigest digest,
    HashSet<Guid> unused
)
{
    /// <summary>Deleted icons that stay because something shows them, with the time of the deletion.</summary>
    private readonly Dictionary<Guid, DateTime?> _saved = new(open.Ids);

    /// <summary>Merges the lists.</summary>
    /// <returns>The icons that one version deleted and the result does not have.</returns>
    internal HashSet<Guid> Merge()
    {
        var (own, others) = (open.Database.Meta.CustomIcons, other.Database.Meta.CustomIcons);
        HashSet<Guid> dead = new(open.Ids);
        if (own is null && others is null)
        {
            return dead;
        }
        var (ownIcons, otherIcons) = (ById(own), ById(others));
        dead.UnionWith(Dead(open, ownIcons, otherIcons, other));
        dead.UnionWith(Dead(other, otherIcons, ownIcons, open));

        var result = new KdbxList<KdbxIcon>();
        var unknown = UnknownMerger.Merge(digest, result, own, others, null);
        foreach (var icon in (own?.ItemList ?? []).Until(digest.Cancel))
        {
            if (
                icon.Id is { } id
                && otherIcons.TryGetValue(id, out var second)
                && ownIcons[id] == icon
            )
            {
                result.ItemList.Add(Merge(icon, second));
            }
            else
            {
                AddOne(result, dead, icon, MergeSide.Open);
            }
        }
        foreach (var icon in (others?.ItemList ?? []).Until(digest.Cancel))
        {
            if (
                icon.Id is not { } id
                || !ownIcons.ContainsKey(id)
                // A second one with the same UUID, which no known client writes.
                || otherIcons[id] != icon
            )
            {
                AddOne(result, dead, icon, MergeSide.Other);
            }
        }
        if (!unknown.IsNone)
        {
            meta.Add(MergeSettingKind.UnknownContent, MergeSide.Open, unknown);
        }
        meta.SetIcons(result);
        return dead;
    }

    /// <summary>
    /// The icons of a version that the other one deleted after they were changed, and after the last change
    /// of everything that shows them.
    /// </summary>
    private IEnumerable<Guid> Dead(
        SideIndex side,
        Dictionary<Guid, KdbxIcon> icons,
        Dictionary<Guid, KdbxIcon> others,
        SideIndex without
    )
    {
        var candidates = icons
            .Until(digest.Cancel)
            .Where(each =>
                !others.ContainsKey(each.Key)
                && without.DeletedAt(each.Key) is { } deletion
                && (
                    each.Value.LastModificationTime is null
                    || MergeTime.IsDeleted(deletion, each.Value.LastModificationTime)
                )
            )
            .ToDictionary(each => each.Key, each => without.DeletedAt(each.Key), open.Ids);
        var saved = Shown(candidates, side.Database.Root.Group);
        saved.ExceptWith(unused);
        foreach (var id in saved)
        {
            _saved.Add(id, candidates[id]);
        }
        return candidates.Keys.Except(saved, open.Ids);
    }

    /// <summary>
    /// The icons that stay in the result although only a version that lost its place there had a reason for
    /// it. The next merge would delete them.
    /// </summary>
    internal IEnumerable<Guid> Unused(KdbxGroup root) =>
        _saved.Keys.Except(Shown(_saved, root), open.Ids);

    /// <summary>The deleted icons that something shows which was changed since.</summary>
    private HashSet<Guid> Shown(Dictionary<Guid, DateTime?> deleted, KdbxGroup root)
    {
        HashSet<Guid> shown = new(open.Ids);
        if (deleted.Count == 0)
        {
            return shown;
        }
        foreach (var group in root.WithGroups().Until(digest.Cancel))
        {
            Note(group.CustomIcon, group.Times);
        }
        foreach (var version in root.AllVersions().Until(digest.Cancel))
        {
            Note(version.CustomIcon, version.Times);
        }
        return shown;

        void Note(Guid? icon, KdbxTimes? times)
        {
            if (
                icon is { } id
                && deleted.TryGetValue(id, out var deletion)
                && !MergeTime.IsDeleted(deletion, times?.Modified)
            )
            {
                shown.Add(id);
            }
        }
    }

    private KdbxIcon Merge(KdbxIcon open, KdbxIcon other)
    {
        var order = MergeTime.Compare(open.LastModificationTime, other.LastModificationTime);
        var isSameImage = digest.Value(open.Data) == digest.Value(other.Data);
        var isSame = isSameImage && (open.Name ?? "") == (other.Name ?? "");
        order =
            order != 0 || isSame ? order
            : !isSameImage ? digest.Compare(open.Data, other.Data)
            : string.CompareOrdinal(open.Name, other.Name);
        var side = order >= 0 ? MergeSide.Open : MergeSide.Other;
        var result = Copy(side == MergeSide.Open ? open : other);
        var effect = UnknownMerger.Merge(digest, result, open, other, side);
        if (!isSame)
        {
            effect |= new MergeEffect(side == MergeSide.Other, side == MergeSide.Open, true);
        }
        if (!effect.IsNone)
        {
            meta.Add(MergeSettingKind.CustomIcon, side, effect, result.Name);
        }
        return result;
    }

    private void AddOne(
        KdbxList<KdbxIcon> result,
        HashSet<Guid> dead,
        KdbxIcon icon,
        MergeSide side
    )
    {
        var isDead = icon.Id is { } id && dead.Contains(id);
        if (!isDead)
        {
            result.ItemList.Add(Copy(icon));
        }
        meta.Differences.Add(
            new MergeSetting
            {
                Kind = MergeSettingKind.CustomIcon,
                // The version that deleted it is the other one.
                Source = isDead == (side == MergeSide.Open) ? MergeSide.Other : MergeSide.Open,
                ChangesDatabase = isDead || side == MergeSide.Other,
                IsLost = isDead,
                IsDeleted = isDead,
                ItemName = icon.Name,
            }
        );
    }

    private static KdbxIcon Copy(KdbxIcon icon)
    {
        var copy = new KdbxIcon
        {
            Id = icon.Id,
            Data = icon.Data,
            Name = icon.Name,
            LastModificationTime = icon.LastModificationTime,
        };
        copy.ShareUnknown(icon);
        return copy;
    }

    private Dictionary<Guid, KdbxIcon> ById(KdbxList<KdbxIcon>? icons)
    {
        Dictionary<Guid, KdbxIcon> found = new(open.Ids);
        foreach (var icon in (icons?.ItemList ?? []).Until(digest.Cancel))
        {
            if (icon.Id is { } id)
            {
                found.TryAdd(id, icon);
            }
        }
        return found;
    }
}

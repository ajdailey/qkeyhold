using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>Collects what a plan names of the groups and entries.</summary>
/// <param name="open">The open database.</param>
/// <param name="other">The other version.</param>
internal sealed class ItemList(SideIndex open, SideIndex other)
{
    /// <summary>The items, a group before its content.</summary>
    internal List<MergeItem> Items { get; } = [];

    /// <summary>Names another content of a group.</summary>
    internal void AddChange(MergedGroup group, GroupResult result)
    {
        if (result.Parts != MergeParts.None)
        {
            Items.Add(
                new MergeItem(Name(group), Place(group))
                {
                    Kind = MergeKind.Changed,
                    IsGroup = true,
                    Id = group.Id,
                    Source = result.Winner,
                    ChangesDatabase = result.Effect.ChangesOpen || result.Effect.IsLost,
                    Parts = result.Parts,
                    Loser = result.Effect.IsLost ? MergeLoser.Lost : MergeLoser.None,
                    OpenTime = group.Open!.Group.Times?.Modified,
                    OtherTime = group.Other!.Group.Times?.Modified,
                }
            );
        }
    }

    /// <summary>Names another content or history of an entry.</summary>
    internal void AddChange(MergedEntry entry, EntryResult result)
    {
        if (result.Parts != MergeParts.None)
        {
            Items.Add(
                new MergeItem(Title(entry), Place(entry))
                {
                    Kind = MergeKind.Changed,
                    IsGroup = false,
                    Id = entry.Id,
                    Source = result.Winner,
                    ChangesDatabase = result.ChangesOpen || result.Loser == MergeLoser.Lost,
                    Parts = result.Parts,
                    Loser = result.Loser,
                    DroppedVersions = result.Dropped,
                    OpenTime = entry.Open!.Entry.Times?.Modified,
                    OtherTime = entry.Other!.Entry.Times?.Modified,
                }
            );
        }
    }

    /// <summary>Names another order in a group.</summary>
    internal void AddOrder(MergedGroup group) =>
        Items.Add(
            new MergeItem(Name(group), Place(group))
            {
                Kind = MergeKind.Reordered,
                IsGroup = true,
                Id = group.Id,
                Source = MergeSide.Open,
                ChangesDatabase = false,
            }
        );

    /// <summary>Names a group that is only in one version, in another group or moved at another time.</summary>
    /// <param name="group">The group.</param>
    /// <param name="move">Its last move in the result.</param>
    internal void AddPlace(MergedGroup group, LastMove move)
    {
        // The two root groups are the same one.
        if (group.Parent is { } parent)
        {
            AddPlace(
                (Name(group), Place(group)),
                (group.Id, true, group.IsAlive, group.PlaceSide, parent, move),
                group.Open is { } own ? (own.Parent!, own.Group.Times, open.Move(own.Group)) : null,
                group.Other is { } second
                    ? (second.Parent!, second.Group.Times, other.Move(second.Group))
                    : null
            );
        }
    }

    /// <summary>The same for an entry.</summary>
    internal void AddPlace(MergedEntry entry, LastMove move) =>
        AddPlace(
            (Title(entry), Place(entry)),
            (entry.Id, false, entry.IsAlive, entry.PlaceSide, entry.Parent, move),
            entry.Open is { } own ? (own.Parent, own.Entry.Times, open.Move(own.Entry)) : null,
            entry.Other is { } second
                ? (second.Parent, second.Entry.Times, other.Move(second.Entry))
                : null
        );

    private void AddPlace(
        (Func<MergeSide, SecretText?> Title, Func<MergeSide?, IReadOnlyList<string>?> Place) texts,
        (
            Guid Id,
            bool IsGroup,
            bool IsAlive,
            MergeSide Side,
            MergedGroup Parent,
            LastMove Move
        ) item,
        (GroupPlace Parent, KdbxTimes? Times, LastMove Move)? own,
        (GroupPlace Parent, KdbxTimes? Times, LastMove Move)? second
    )
    {
        MergeKind kind;
        MergeSide source;
        bool changes;
        if (own is null || second is null)
        {
            // For a deletion the version without it wins, else the one that has it.
            var isInOther = own is null;
            kind = item.IsAlive ? MergeKind.Added : MergeKind.Deleted;
            source = isInOther == item.IsAlive ? MergeSide.Other : MergeSide.Open;
            changes = source == MergeSide.Other;
        }
        else if (
            own.Value.Parent.Id == second.Value.Parent.Id
            && own.Value.Parent.Id == item.Parent.Id
        )
        {
            if (own.Value.Move.IsSame(second.Value.Move))
            {
                return;
            }
            kind = MergeKind.MovedAgain;
            source = item.Side;
            changes = !item.Move.IsSame(own.Value.Move);
        }
        else
        {
            kind = MergeKind.Moved;
            source = item.Side;
            // Also when it stays where it is and only gets the time of the rescue.
            changes = item.Parent.Id != own.Value.Parent.Id || !item.Move.IsSame(own.Value.Move);
        }
        var isMove = kind is MergeKind.Moved or MergeKind.MovedAgain;
        Items.Add(
            new MergeItem(texts.Title, texts.Place)
            {
                Kind = kind,
                IsGroup = item.IsGroup,
                Id = item.Id,
                Source = source,
                ChangesDatabase = changes,
                OpenTime = own is { } one ? Time(one.Times) : open.DeletedAt(item.Id),
                OtherTime = second is { } two ? Time(two.Times) : other.DeletedAt(item.Id),
            }
        );

        DateTime? Time(KdbxTimes? times) =>
            isMove ? times?.LocationChanged : MergeTime.Action(times);
    }

    private static Func<MergeSide, SecretText?> Name(MergedGroup group) =>
        side => group.At(side)?.Group.Name is { } name ? new SecretText(name) : null;

    /// <summary>Made when they are asked for: many deep groups have long ones.</summary>
    private static Func<MergeSide?, IReadOnlyList<string>?> Place(MergedGroup group) =>
        side =>
            side is { } version ? group.At(version)?.Parent?.Path
            : group.IsAlive ? group.Parent?.Path
            : null;

    private static Func<MergeSide?, IReadOnlyList<string>?> Place(MergedEntry entry) =>
        side =>
            side is { } version ? entry.At(version)?.Parent.Path
            : entry.IsAlive ? entry.Parent.Path
            : null;

    /// <summary>A protected value never leaves the engine.</summary>
    private static Func<MergeSide, SecretText?> Title(MergedEntry entry) =>
        side =>
            entry.At(side)?.Entry.FieldList.Find(field => field.Key == "Title")?.Value
                is { IsProtected: false } title
                ? title.ToText()
                : null;
}

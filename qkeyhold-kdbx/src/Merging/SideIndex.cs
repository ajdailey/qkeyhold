using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>A group of one version.</summary>
/// <param name="group">The group.</param>
/// <param name="id">Its UUID, or that of the open root group for the root group.</param>
/// <param name="parent">The group it is in, or null for the root group.</param>
/// <param name="side">The version.</param>
internal sealed class GroupPlace(KdbxGroup group, Guid id, GroupPlace? parent, SideIndex side)
{
    internal KdbxGroup Group => group;

    internal Guid Id => id;

    internal GroupPlace? Parent => parent;

    internal SideIndex Side => side;

    /// <summary>The number of groups around it.</summary>
    internal int Depth { get; } = parent is null ? 0 : parent.Depth + 1;

    /// <summary>Whether it is in the recycle bin. The bin itself is not.</summary>
    internal bool IsRecycled { get; init; }

    /// <summary>The names from the root group to this one.</summary>
    internal IReadOnlyList<string> Path => [.. parent?.Path ?? [], group.Name ?? ""];
}

/// <summary>An entry of one version.</summary>
/// <param name="Entry">The entry.</param>
/// <param name="Parent">The group it is in.</param>
internal sealed record EntryPlace(KdbxEntry Entry, GroupPlace Parent);

/// <summary>Finds everything in one version by its UUID.</summary>
internal sealed class SideIndex
{
    private readonly Dictionary<Guid, DateTime?> _deleted;

    /// <summary>Reads a version.</summary>
    /// <param name="database">The version.</param>
    /// <param name="rootId">The UUID the root group of the result has.</param>
    /// <param name="ids">Compares UUIDs, for everything that works with this version.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <exception cref="MergeRefusedException">A UUID is there twice.</exception>
    internal SideIndex(KdbxDatabase database, Guid rootId, IdComparer ids, CancellationToken cancel)
    {
        (Database, RootId, Ids) = (database, rootId, ids);
        (Groups, Entries, _deleted) = (new(ids), new(ids), new(ids));
        var binId = database.Meta.RecycleBin;
        // The parent comes before its groups, so each can ask it.
        var open = new Stack<(KdbxGroup, GroupPlace?)>([(database.Root.Group, null)]);
        while (open.TryPop(out var next))
        {
            cancel.ThrowIfCancellationRequested();
            var (group, parent) = next;
            var place = Place(group, parent);
            if (parent is not null && group.Id == rootId && database.Root.Group.Id != rootId)
            {
                throw new MergeRefusedException(MergeRefusal.RootMoved);
            }
            if (
                (parent is not null && group.Id == database.Root.Group.Id)
                || !Groups.TryAdd(place.Id, place)
            )
            {
                throw new MergeRefusedException(MergeRefusal.RepeatedId);
            }
            GroupOrder.Add(place);
            if (
                parent is not null
                && binId is { } known
                && known != Guid.Empty
                && group.Id == known
            )
            {
                Bin = place;
            }
            foreach (var entry in group.EntryList.Until(cancel))
            {
                if (!Entries.TryAdd(entry.Id!.Value, new EntryPlace(entry, place)))
                {
                    throw new MergeRefusedException(MergeRefusal.RepeatedId);
                }
            }
            for (var i = group.GroupList.Count - 1; i >= 0; i--)
            {
                open.Push((group.GroupList[i], place));
            }
        }
        foreach (var note in (database.Root.DeletedObjects?.ItemList ?? []).Until(cancel))
        {
            if (note.Id is { } id)
            {
                _deleted[id] = MergeTime.Latest(note.DeletionTime, _deleted.GetValueOrDefault(id));
            }
        }
        SweptAt = MoveSweep.Find(GroupOrder, Entries.Values, cancel);
    }

    internal KdbxDatabase Database { get; }

    /// <summary>The UUID the root group of the result has.</summary>
    internal Guid RootId { get; }

    /// <summary>Compares UUIDs in every table of this merge.</summary>
    internal IdComparer Ids { get; }

    internal Dictionary<Guid, GroupPlace> Groups { get; }

    /// <summary>The groups, each before those in it.</summary>
    internal List<GroupPlace> GroupOrder { get; } = [];

    internal Dictionary<Guid, EntryPlace> Entries { get; }

    /// <summary>The recycle bin, or null when there is none.</summary>
    internal GroupPlace? Bin { get; }

    /// <summary>Whether a group is the recycle bin or in it.</summary>
    internal bool IsInBin(Guid id) =>
        Groups.GetValueOrDefault(id) is { } group && (group == Bin || group.IsRecycled);

    /// <summary>The <see cref="MoveSweep"/>, or null when there is none.</summary>
    internal DateTime? SweptAt { get; }

    /// <summary>
    /// When a setting without a time of its own was changed last, or null when that is not known: some programs
    /// date that by the sweep too.
    /// </summary>
    internal DateTime? SettingsChanged =>
        Database.Meta.SettingsChanged is { } time && MergeTime.Compare(time, SweptAt) != 0
            ? time
            : null;

    /// <summary>Whether the time of the last move of an item is that of the sweep.</summary>
    internal bool IsSwept(KdbxTimes? times) =>
        SweptAt is { } swept && MergeTime.Compare(times?.LocationChanged, swept) == 0;

    /// <summary>When an item other than the root group was changed or moved last, as far as that is known.</summary>
    internal DateTime? Action(KdbxTimes? times) =>
        IsSwept(times) ? times!.Modified : MergeTime.Action(times);

    /// <summary>Whether this version has a group or notes it as deleted.</summary>
    internal bool Knows(Guid id) => Groups.ContainsKey(id) || HasNote(id);

    /// <summary>The UUIDs that this version notes as deleted.</summary>
    internal IReadOnlyCollection<Guid> Deleted => _deleted.Keys;

    /// <summary>Whether this version notes something as deleted.</summary>
    internal bool HasNote(Guid id) => _deleted.ContainsKey(id);

    /// <summary>When something was deleted here, or null when that is not known.</summary>
    internal DateTime? DeletedAt(Guid id) => _deleted.GetValueOrDefault(id);

    /// <summary>
    /// The UUID a reference to a group has in the result: only that of the root group can be another one.
    /// </summary>
    internal Guid? Translate(Guid? id) =>
        id is not null && id == Database.Root.Group.Id ? RootId : id;

    private GroupPlace Place(KdbxGroup group, GroupPlace? parent) =>
        new(group, parent is null ? RootId : group.Id!.Value, parent, this)
        {
            IsRecycled = parent is not null && (parent.IsRecycled || parent == Bin),
        };
}

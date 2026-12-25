using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Xml;

namespace QKeyhold.Kdbx.Editing;

/// <summary>
/// Changes a database. Each method is one operation: it is made as a whole and leaves the model
/// valid, or throws an <see cref="EditException"/> and changes nothing. An exception of the caller's
/// function changes nothing either. Values that were replaced or deleted stay in memory until the
/// database is disposed.
/// </summary>
/// <param name="database">The database; one thread at a time uses it.</param>
/// <param name="clock">Gives the times.</param>
public sealed class KdbxEditor(KdbxDatabase database, TimeProvider clock)
{
    private readonly HistoryKeeper _history = new(database);
    private readonly GroupTree _tree = new(database.Root.Group);
    private readonly RecycleBin _bin = new(database);
    private readonly DeletionLog _log = new(database);
    private readonly Duplicator _duplicator = new(database);

    private KdbxGroup Root => database.Root.Group;

    /// <summary>
    /// Tells whether the format can store a text that is not protected. A protected value can hold
    /// control characters too.
    /// </summary>
    /// <param name="text">The text.</param>
    public static bool IsStorable(ReadOnlySpan<char> text) => XmlText.IsStorable(text);

    /// <summary>Adds a group behind the others of its parent.</summary>
    /// <param name="parent">The parent.</param>
    /// <param name="name">The name.</param>
    public KdbxGroup AddGroup(KdbxGroup parent, string name) =>
        Edit(now =>
        {
            _tree.CheckLevel(parent);
            Draft.CheckText(database, name);
            var group = DatabaseFactory.NewGroup(name, now);
            database.Pool.Budget.Retain(ModelSize.Of(group) + ModelSize.Of(group.Times!));
            database.Counter.Check(ModelCount.Of(group));
            parent.GroupList.Add(group);
            return group;
        });

    /// <summary>Adds an entry behind the others of its group.</summary>
    /// <param name="group">The group.</param>
    /// <param name="fill">Sets its content.</param>
    public KdbxEntry AddEntry(KdbxGroup group, Action<EntryDraft> fill) =>
        Edit(now =>
        {
            var level = _tree.Level(group);
            var entry = new KdbxEntry
            {
                Id = DatabaseFactory.NewId(),
                Icon = 0,
                Times = DatabaseFactory.NewTimes(now),
            };
            database.Pool.Budget.Retain(ModelSize.Of(entry) + ModelSize.Of(entry.Times));
            Fill(new EntryDraft(database, entry, now), fill);
            GroupTree.CheckDepth(level, ModelDepth.Of(entry));
            database.Counter.Check(ModelCount.Of(entry));
            group.EntryList.Add(entry);
            return entry;
        });

    /// <summary>
    /// Changes an entry and keeps its old content as a version, within the limits of the history.
    /// </summary>
    /// <param name="entry">The entry, not a version of one.</param>
    /// <param name="change">Sets the new content.</param>
    /// <returns>False when nothing is different; no version was made then.</returns>
    public bool Change(KdbxEntry entry, Action<EntryDraft> change) =>
        Edit(now =>
        {
            var parent = _tree.Parent(entry);
            var changed = new KdbxEntry();
            ModelCopy.Copy(entry, changed);
            if (!Fill(new EntryDraft(database, changed, now), change))
            {
                return false;
            }
            Replace(entry, changed, parent, now);
            return true;
        });

    /// <summary>Changes the properties of a group.</summary>
    /// <param name="group">The group.</param>
    /// <param name="change">Sets the new properties.</param>
    /// <returns>False when nothing is different.</returns>
    public bool Change(KdbxGroup group, Action<GroupDraft> change) =>
        Edit(now =>
        {
            var level = _tree.Level(group);
            var changed = new KdbxGroup();
            ModelCopy.Copy(group, changed);
            if (!Fill(new GroupDraft(database, changed, now), change))
            {
                return false;
            }
            GroupTree.CheckDepth(level - 1, ModelDepth.OfContent(changed));
            Touch(changed.Times ??= new KdbxTimes(), now);
            database.Counter.Check(ModelCount.OfContent(changed) - ModelCount.OfContent(group));
            ModelCopy.Copy(changed, group);
            return true;
        });

    /// <summary>Changes the name, the description, the icons and the custom data of the database.</summary>
    /// <param name="change">Sets the new content.</param>
    /// <returns>False when nothing is different.</returns>
    public bool Change(Action<DatabaseDraft> change) =>
        Edit(now =>
        {
            var changed = new KdbxMeta();
            ModelCopy.Copy(database.Meta, changed);
            var draft = new DatabaseDraft(database, changed, now);
            if (!Fill(draft, change))
            {
                return false;
            }
            DatabaseDraft.Date(database.Meta, changed, now);
            database.Counter.Check(
                ModelCount.OfShared(changed) - ModelCount.OfShared(database.Meta)
            );
            if (draft.Removed.Count > 0)
            {
                _log.Note(draft.Removed.Select(id => (Guid?)id), now);
                ClearIcons([.. draft.Removed]);
            }
            DatabaseDraft.Replace(database.Meta, changed);
            return true;
        });

    /// <summary>
    /// Moves an entry behind the others of a group. Within its own group only the order changes.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="target">The group.</param>
    public void Move(KdbxEntry entry, KdbxGroup target) =>
        Edit(now =>
        {
            var parent = _tree.Parent(entry);
            GroupTree.CheckDepth(_tree.Level(target), ModelDepth.Of(entry));
            return Move(entry, parent, target, now);
        });

    /// <summary>Moves a group with its content behind the others of a group, as for an entry.</summary>
    /// <param name="group">The group.</param>
    /// <param name="target">The group that becomes its parent.</param>
    public void Move(KdbxGroup group, KdbxGroup target) =>
        Edit(now =>
        {
            var parent = _tree.Parent(group);
            _tree.CheckMove(group, target);
            return Move(group, parent, target, now);
        });

    /// <summary>Adds a copy of an entry with a new identity and without its history.</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The copy, which stands behind the others of the group.</returns>
    public KdbxEntry Duplicate(KdbxEntry entry) =>
        Edit(now =>
        {
            var parent = _tree.Parent(entry);
            var copy = _duplicator.Copy(entry, now);
            GroupTree.CheckDepth(_tree.Level(parent), ModelDepth.Of(copy));
            database.Counter.Check(ModelCount.Of(copy));
            parent.EntryList.Add(copy);
            return copy;
        });

    /// <summary>
    /// Adds a copy of a group and everything in it with new identities, the entries without their
    /// history.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <returns>The copy, which stands behind the others of the parent.</returns>
    public KdbxGroup Duplicate(KdbxGroup group) =>
        Edit(now =>
        {
            var parent = _tree.Parent(group);
            var copy = _duplicator.Copy(group, now);
            GroupTree.CheckDepth(_tree.Level(parent), ModelDepth.Of(copy));
            database.Counter.Check(ModelCount.Of(copy));
            parent.GroupList.Add(copy);
            return copy;
        });

    /// <summary>
    /// Moves an entry to the recycle bin, which is created when there is none.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="binName">The name of a new recycle bin.</param>
    /// <returns>
    /// False when nothing changed, because the database uses no bin or the entry is in it. Then only
    /// <see cref="Delete(KdbxEntry)"/> deletes it, for good.
    /// </returns>
    public bool Recycle(KdbxEntry entry, string binName) =>
        Edit(now =>
        {
            var parent = _tree.Parent(entry);
            if (!_bin.IsUsed || _bin.Holds(parent))
            {
                return false;
            }
            var bin = _bin.Group;
            GroupTree.CheckDepth(bin is null ? 2 : _tree.Level(bin), ModelDepth.Of(entry));
            return Move(entry, parent, bin ?? _bin.Add(binName, now), now);
        });

    /// <summary>Moves a group with its content to the recycle bin, as for an entry.</summary>
    /// <param name="group">The group; one that holds the bin cannot go into it.</param>
    /// <param name="binName">The name of a new recycle bin.</param>
    /// <returns>False when nothing changed, because there is no bin or the group is in or is it.</returns>
    public bool Recycle(KdbxGroup group, string binName) =>
        Edit(now =>
        {
            var parent = _tree.Parent(group);
            if (!_bin.IsUsed || _bin.Holds(group))
            {
                return false;
            }
            var bin = _bin.Group;
            if (bin is not null)
            {
                _tree.CheckMove(group, bin);
            }
            else
            {
                // The new one is below the root group.
                GroupTree.CheckRoom(2, group);
            }
            return Move(group, parent, bin ?? _bin.Add(binName, now), now);
        });

    /// <summary>
    /// Deletes an entry with its history for good and notes it, so that a merge does not bring it back.
    /// </summary>
    /// <param name="entry">The entry.</param>
    public void Delete(KdbxEntry entry) =>
        Edit(now =>
        {
            var parent = _tree.Parent(entry);
            _log.Note([entry.Id], now);
            return parent.EntryList.Remove(entry);
        });

    /// <summary>Deletes a group with everything in it for good, as for an entry.</summary>
    /// <param name="group">The group.</param>
    public void Delete(KdbxGroup group) =>
        Edit(now =>
        {
            var parent = _tree.Parent(group);
            _log.Note(DeletionLog.Ids(group.WithGroups()), now);
            _log.Forget(group.WithGroups(), now);
            return parent.GroupList.Remove(group);
        });

    /// <summary>Deletes everything in the recycle bin for good. The bin stays.</summary>
    /// <returns>False when there is no bin or nothing in it.</returns>
    public bool EmptyBin() =>
        Edit(now =>
        {
            if (_bin.Group is not { } bin || (bin.EntryList.Count == 0 && bin.GroupList.Count == 0))
            {
                return false;
            }
            KdbxGroup[] groups = [.. bin.GroupList.SelectMany(group => group.WithGroups())];
            _log.Note(bin.EntryList.Select(entry => entry.Id).Concat(DeletionLog.Ids(groups)), now);
            _log.Forget(groups, now);
            bin.EntryList.Clear();
            bin.GroupList.Clear();
            return true;
        });

    /// <summary>Moves an entry back to the group it came from, for one in the recycle bin.</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>
    /// The group it is in now: the one it came from, or the root group when that is unknown, gone, in the
    /// bin itself or in the group that is restored.
    /// </returns>
    public KdbxGroup Restore(KdbxEntry entry) =>
        Edit(now =>
        {
            var parent = _tree.Parent(entry);
            var target = Origin(entry.PreviousParentGroup);
            if (target != parent)
            {
                GroupTree.CheckDepth(_tree.Level(target), ModelDepth.Of(entry));
                Move(entry, parent, target, now);
            }
            return target;
        });

    /// <summary>Moves a group back to the group it came from, as for an entry.</summary>
    /// <param name="group">The group.</param>
    /// <returns>The group it is in now.</returns>
    public KdbxGroup Restore(KdbxGroup group) =>
        Edit(now =>
        {
            var parent = _tree.Parent(group);
            var target = Origin(group.PreviousParentGroup);
            if (group.WithGroups().Contains(target))
            {
                target = Root;
            }
            if (target != parent)
            {
                _tree.CheckMove(group, target);
                Move(group, parent, target, now);
            }
            return target;
        });

    /// <summary>
    /// Gives an entry the content of an earlier version. The present content becomes a version, and the
    /// earlier one stays.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="version">A version in its history.</param>
    public void RestoreVersion(KdbxEntry entry, KdbxEntry version) =>
        Edit(now =>
        {
            var parent = _tree.Parent(entry);
            CheckVersion(entry, version);
            var changed = new KdbxEntry();
            ModelCopy.Copy(version, changed);
            // Where the entry is and was belongs to the entry, not to its content.
            changed.Id = entry.Id;
            changed.PreviousParentGroup = entry.PreviousParentGroup;
            changed.Times ??= new KdbxTimes();
            changed.Times.Created = entry.Times?.Created;
            changed.Times.LocationChanged = entry.Times?.LocationChanged;
            changed.Times.UsageCount = entry.Times?.UsageCount;
            Replace(entry, changed, parent, now);
            return true;
        });

    /// <summary>Deletes an earlier version of an entry for good.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="version">A version in its history.</param>
    public void DeleteVersion(KdbxEntry entry, KdbxEntry version) =>
        Edit(_ =>
        {
            _tree.Parent(entry);
            CheckVersion(entry, version);
            return entry.History!.ItemList.Remove(version);
        });

    /// <summary>
    /// Sets the limits of the history. Each entry is cut to them with its next change.
    /// </summary>
    /// <param name="items">The most versions of an entry; -1 is no limit.</param>
    /// <param name="size">The most bytes of them; -1 is no limit.</param>
    public void SetHistoryLimits(int items, long size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(items, -1);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, -1);
        Edit(now =>
        {
            var meta = database.Meta;
            database.Counter.Check(ModelCount.OfElements(3));
            (meta.HistoryMaxItems, meta.HistoryMaxSize) = (items, size);
            meta.SettingsChanged = now;
            return true;
        });
    }

    /// <summary>Notes that the next save uses another password, key file or salt.</summary>
    public void NoteKeyChange() =>
        Edit(now =>
        {
            database.Counter.Check(ModelCount.OfElements(1));
            database.Meta.MasterKeyChanged = now;
            return true;
        });

    /// <summary>Runs an operation while nothing else uses the database.</summary>
    /// <param name="edit">Checks and prepares everything before it changes the model.</param>
    private T Edit<T>(Func<DateTime, T> edit)
    {
        using var use = database.UseForEdit();
        ObjectDisposedException.ThrowIf(database.IsClosed, database);
        if (database.ReadOnlyReasons.Count > 0)
        {
            throw new EditException(EditError.ReadOnly);
        }
        var mark = database.Pool.Start();
        try
        {
            var result = edit(Clock.Seconds(clock.GetUtcNow()));
            if (result is not false)
            {
                database.NoteEdit();
            }
            return result;
        }
        catch (OutOfMemoryException)
        {
            // The first change can have been made.
            database.NoteEdit();
            throw;
        }
        catch (Exception e)
        {
            // The checks come before the first change, so nothing refers to a value of this edit. Only a
            // lack of memory can end one later: then the values stay.
            database.Pool.Undo(mark);
            if (e is KdbxException { Error: DatabaseError.TooLarge })
            {
                throw new EditException(EditError.TooLarge);
            }
            throw;
        }
    }

    /// <summary>Runs the function of the caller on a draft and returns whether it changed something.</summary>
    private static bool Fill<T>(T draft, Action<T> change)
        where T : Draft
    {
        try
        {
            change(draft);
            return draft.IsChanged;
        }
        finally
        {
            draft.Close();
        }
    }

    private void Replace(KdbxEntry entry, KdbxEntry changed, KdbxGroup parent, DateTime now)
    {
        // The old content becomes a version, two elements deeper.
        GroupTree.CheckDepth(
            _tree.Level(parent),
            Math.Max(ModelDepth.OfContent(changed), 2 + ModelDepth.OfContent(entry))
        );
        Touch(changed.Times ??= new KdbxTimes(), now);
        database.Pool.Budget.Retain(ModelCopy.Memory(changed));
        var (version, drop, difference) = _history.Plan(entry);
        database.Counter.Check(
            difference + ModelCount.OfContent(changed) - ModelCount.OfContent(entry)
        );
        HistoryKeeper.Keep(entry, version, drop);
        ModelCopy.Copy(changed, entry);
    }

    private static void Touch(KdbxTimes times, DateTime now) =>
        (times.Modified, times.Accessed) = (now, now);

    /// <summary>Takes removed icons from everything that has them.</summary>
    private void ClearIcons(HashSet<Guid?> removed)
    {
        foreach (var group in Root.WithGroups().Where(each => removed.Contains(each.CustomIcon)))
        {
            group.CustomIcon = null;
        }
        foreach (var entry in Root.AllVersions().Where(each => removed.Contains(each.CustomIcon)))
        {
            entry.CustomIcon = null;
        }
    }

    private bool Move(KdbxEntry entry, KdbxGroup parent, KdbxGroup target, DateTime now)
    {
        database.Counter.CheckMove(parent, target);
        parent.EntryList.Remove(entry);
        target.EntryList.Add(entry);
        if (parent == target)
        {
            return true;
        }
        entry.PreviousParentGroup = parent.Id;
        (entry.Times ??= new KdbxTimes()).LocationChanged = now;
        return true;
    }

    private bool Move(KdbxGroup group, KdbxGroup parent, KdbxGroup target, DateTime now)
    {
        database.Counter.CheckMove(parent, target);
        parent.GroupList.Remove(group);
        target.GroupList.Add(group);
        if (parent == target)
        {
            return true;
        }
        group.PreviousParentGroup = parent.Id;
        (group.Times ??= new KdbxTimes()).LocationChanged = now;
        return true;
    }

    private KdbxGroup Origin(Guid? id) =>
        id is { } known && _tree.FindGroup(known) is { } group && !_bin.Holds(group) ? group : Root;

    private static void CheckVersion(KdbxEntry entry, KdbxEntry version)
    {
        if (entry.History?.ItemList.Contains(version) != true)
        {
            throw new EditException(EditError.NotFound);
        }
    }
}

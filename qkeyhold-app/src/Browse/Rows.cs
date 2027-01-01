using QKeyhold.App.View;
using QKeyhold.Core.Databases;

namespace QKeyhold.App.Browse;

/// <summary>
/// The list of an open database for the rows a view holds. <see cref="Dispose"/> takes it away from all of
/// them, also from old ones. Confined to the UI thread.
/// </summary>
/// <param name="list">The list.</param>
/// <param name="clock">Tells the time.</param>
/// <param name="name">The name of the file, clean, for a root group without a name.</param>
internal sealed class RowSource(DatabaseList list, TimeProvider clock, string name) : IDisposable
{
    /// <summary>The name of the file.</summary>
    internal string Name => name;

    /// <summary>The list, or null after the dispose.</summary>
    internal DatabaseList? List { get; private set; } = list;

    /// <summary>Makes the texts.</summary>
    internal EntryTexts Texts { get; } = new(clock);

    /// <summary>Empties every row.</summary>
    public void Dispose()
    {
        List = null;
        Texts.Dispose();
    }
}

/// <summary>The rows of the table.</summary>
/// <param name="source">The list.</param>
/// <param name="places">The places of the entries, in the order of the rows.</param>
internal sealed class EntryRows(RowSource source, int[] places) : IRows<EntryRow>
{
    public int Count => source.List is null ? 0 : places.Length;

    public EntryRow this[int index]
    {
        get
        {
            if (EntryAt(index) is not { } entry)
            {
                return EntryRow.Empty;
            }
            var texts = source.Texts;
            return new EntryRow(
                texts.Cell(entry, EntryColumn.Title),
                texts.Cell(entry, EntryColumn.UserName),
                texts.Cell(entry, EntryColumn.Address),
                texts.Day(entry.Changed),
                StandardIcon.Choose(entry.Icon, StandardIcon.Key),
                texts.HasPassed(entry.Expiry)
            );
        }
    }

    /// <summary>The entry of a row, or null when there is none.</summary>
    internal EntryItem? EntryAt(int row) =>
        source.List is { } list && (uint)row < (uint)places.Length
            ? list.Entries[places[row]]
            : null;

    /// <summary>The row of an entry, or null when the table does not list it.</summary>
    internal int? RowOf(EntryItem? entry) =>
        entry is not null && Array.IndexOf(places, entry.Index) is >= 0 and var row ? row : null;
}

/// <summary>The rows of the tree at one moment.</summary>
/// <param name="source">The list.</param>
/// <param name="visible">The places of the groups that show.</param>
/// <param name="expanded">Which groups are open.</param>
internal sealed class GroupRows(RowSource source, int[] visible, bool[] expanded) : IRows<GroupRow>
{
    private int? _deepest;

    public int Count => source.List is null ? 0 : visible.Length;

    public GroupRow this[int index]
    {
        get
        {
            if (GroupAt(index) is not { } group)
            {
                return GroupRow.Empty;
            }
            var name = EntryTexts.Name(group.Name.AsSpan());
            _deepest ??= visible.Max(place => source.List!.Groups[place].Level);
            return new GroupRow(
                group.Index == 0 && string.IsNullOrWhiteSpace(name.Text)
                    ? name with
                    {
                        Text = source.Name,
                    }
                    : name,
                group.Level,
                _deepest.Value,
                group.Count,
                StandardIcon.Choose(group.Icon, StandardIcon.Folder),
                HasGroups(group),
                expanded[group.Index],
                group.IsBin,
                source.Texts.HasPassed(group.Expiry)
            );
        }
    }

    /// <summary>The group of a row, or null when there is none.</summary>
    internal GroupItem? GroupAt(int row) =>
        source.List is { } list && (uint)row < (uint)visible.Length
            ? list.Groups[visible[row]]
            : null;

    /// <summary>The row of a group, or of the closed group it is in.</summary>
    internal int RowOf(GroupItem group)
    {
        // The places grow, and a group that does not show follows the one it is in.
        var row = Array.BinarySearch(visible, group.Index);
        if (row >= 0 || source.List is not { } list)
        {
            return Math.Max(row, 0);
        }
        var place = group.Index;
        while (row < 0 && place > 0)
        {
            place = list.Groups[place].Parent;
            row = Array.BinarySearch(visible, place);
        }
        return Math.Max(row, 0);
    }

    /// <summary>Returns the rows with a group opened or closed, or these for a group without subgroups.</summary>
    internal GroupRows Toggle(GroupItem group)
    {
        if (source.List is not { } list || !HasGroups(group))
        {
            return this;
        }
        expanded[group.Index] = !expanded[group.Index];
        return new GroupRows(source, Visible(list, expanded), expanded);
    }

    /// <summary>Which groups are open at the start: the root, and those the file names.</summary>
    internal static bool[] Expanded(DatabaseList list) =>
        [.. list.Groups.Select(group => group.Index == 0 || group.IsExpanded)];

    /// <summary>The groups that show.</summary>
    internal static int[] Visible(DatabaseList list, bool[] expanded)
    {
        var visible = new List<int>();
        for (var i = 0; i < expanded.Length; i = expanded[i] ? i + 1 : list.Groups[i].End)
        {
            visible.Add(i);
        }
        return [.. visible];
    }

    private static bool HasGroups(GroupItem group) => group.End > group.Index + 1;
}

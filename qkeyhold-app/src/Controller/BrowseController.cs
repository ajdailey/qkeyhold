using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using QKeyhold.App.Browse;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;

namespace QKeyhold.App.Controller;

/// <summary>Shows groups, entries and details of one open database. Runs on the UI thread.</summary>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "End disposes it, and the next unlock has a new one."
)]
internal sealed class BrowseController
{
    /// <summary>The order of a database that was just opened.</summary>
    internal static readonly EntryOrder FirstOrder = new(EntryColumn.Title);

    private readonly IDatabaseView _view;
    private readonly TimeProvider _clock;
    private readonly Lane _sorting;
    private readonly Lane _reading;
    private readonly SearchController _search;
    private readonly Action _entryChanged;
    private RowSource? _source;
    private GroupRows? _groups;
    private EntryRows? _entries;

    /// <summary>The places of all entries in the order that shows.</summary>
    private int[] _sorted = [];
    private EntryOrder _order;

    /// <summary>The order asked for last, which can still be on its way.</summary>
    private EntryOrder _wanted;
    private GroupItem? _group;
    private EntryItem? _entry;
    private bool _hasDetails;

    /// <summary>Connects the controller to its view.</summary>
    /// <param name="view">The tab.</param>
    /// <param name="clock">Tells the time.</param>
    /// <param name="lane">Makes a lane for one kind of work.</param>
    /// <param name="entryChanged">Called when <see cref="Entry"/> has changed.</param>
    internal BrowseController(
        IDatabaseView view,
        TimeProvider clock,
        Func<Lane> lane,
        Action entryChanged
    )
    {
        (_view, _clock, _sorting, _reading) = (view, clock, lane(), lane());
        _entryChanged = entryChanged;
        _search = new SearchController(view, lane(), ShowFound);
        view.GroupSelected += SelectGroup;
        view.GroupToggled += ToggleGroup;
        view.GroupLeft += LeaveGroup;
        view.EntrySelected += SelectEntry;
        view.SortRequested += Sort;
        view.SearchChanged += Search;
    }

    /// <summary>The list that shows, or null.</summary>
    internal DatabaseList? List => _source?.List;

    /// <summary>The selected entry, or null.</summary>
    internal EntryItem? Entry => _entry;

    /// <summary>Whether the view has the details of <see cref="Entry"/>.</summary>
    internal bool HasDetails => _hasDetails;

    /// <summary>The entry of a row, or null.</summary>
    internal EntryItem? EntryAt(int row) => _entries?.EntryAt(row);

    /// <summary>The day of the last change as the table shows it.</summary>
    internal string? DayOf(EntryItem entry) => _source?.Texts.Day(entry.Changed);

    /// <summary>Shows a database that was just opened, with its root group.</summary>
    /// <param name="opened">An open one.</param>
    /// <param name="name">The name for a root group without one.</param>
    internal void Show(UnlockOutcome opened, string name)
    {
        var list = opened.List!;
        _source = new RowSource(list, _clock, name);
        _groups = new GroupRows(_source, opened.Visible, opened.Expanded);
        _sorted = opened.Sorted;
        _order = _wanted = FirstOrder;
        _group = list.Groups[0];
        _view.ShowGroups(_groups, 0);
        ShowEntries();
    }

    /// <summary>
    /// Ends all work and empties the rows, also those the view still holds. The caller clears the view.
    /// </summary>
    internal void End()
    {
        _sorting.End();
        _reading.End();
        _search.End();
        _source?.Dispose();
        (_source, _groups, _entries, _group, _entry) = (null, null, null, null, null);
        _hasDetails = false;
        _sorted = [];
    }

    private void SelectGroup(int row)
    {
        if (_groups?.GroupAt(row) is not { } group || group == _group)
        {
            return;
        }
        _group = group;
        if (!_search.Follow(List!, group))
        {
            ShowFound();
        }
    }

    private void Search(SearchForm form)
    {
        if (List is { } list)
        {
            _search.Run(list, _group!, form);
        }
    }

    /// <summary>Shows other entries. The selected one stays when it is among them.</summary>
    private void ShowFound()
    {
        if (_entry is { } entry && !IsListed(entry.Index))
        {
            ForgetEntry();
        }
        ShowEntries();
    }

    private bool IsListed(int place) =>
        _search.Hits is { } hits ? hits[place] : List!.Lists(_group!, place);

    private void ToggleGroup(int row)
    {
        if (_groups?.GroupAt(row) is not { } toggled)
        {
            return;
        }
        _groups = _groups.Toggle(toggled);
        // A closed group takes the place of the selected one in it.
        var selected = _groups.RowOf(_group!);
        _view.ShowGroups(_groups, selected);
        SelectGroup(selected);
    }

    private void LeaveGroup(int row)
    {
        if (_groups?.GroupAt(row) is not { Index: > 0 } group)
        {
            return;
        }
        var outer = _groups.RowOf(List!.Groups[group.Parent]);
        _view.ShowGroups(_groups, outer);
        SelectGroup(outer);
    }

    private void SelectEntry(int row)
    {
        if (_entries?.EntryAt(row) is not { } entry || entry == _entry)
        {
            return;
        }
        // The details of the entry before must not stand beside this one.
        ForgetEntry();
        _entry = entry;
        var list = List!;
        _reading.Start(
            "read-entry",
            cancel => Task.FromResult(DetailsReader.Read(list, entry, _clock, cancel)),
            details =>
            {
                _view.ShowDetails(details);
                _hasDetails = true;
            },
            () =>
            {
                _entry = null;
                _entryChanged();
            }
        );
        _entryChanged();
    }

    private void Sort(EntryColumn column)
    {
        if (List is not { } list)
        {
            return;
        }
        _wanted =
            _wanted.Column == column
                ? _wanted with
                {
                    IsDescending = !_wanted.IsDescending,
                }
                : new EntryOrder(column);
        var (wanted, culture) = (_wanted, CultureInfo.CurrentCulture);
        _sorting.Start<int[]>(
            "sort-entries",
            cancel =>
                Task.FromResult<int[]?>(EntrySorter.Sort(list.Entries, wanted, culture, cancel)),
            sorted =>
            {
                (_sorted, _order) = (sorted, wanted);
                ShowEntries();
            },
            () => _wanted = _order
        );
    }

    private void ShowEntries()
    {
        // The whole table is sorted already, so another group is quick also for a large database.
        _entries = new EntryRows(_source!, Array.FindAll(_sorted, IsListed));
        _view.ShowEntries(_entries, _entries.RowOf(_entry), _order);
    }

    private void ForgetEntry()
    {
        _reading.End();
        (_entry, _hasDetails) = (null, false);
        _view.ClearDetails();
        _entryChanged();
    }
}

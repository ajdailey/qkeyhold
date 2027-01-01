using QKeyhold.App.View;
using QKeyhold.Core.Security;

namespace QKeyhold.App.Tests.Databases;

/// <summary>Records what a tab shows, and holds what was typed into it.</summary>
internal sealed class FakeDatabaseView : IDatabaseView
{
    private string _typed = "";
    private Action<bool>? _answered;

    public event Action? UnlockRequested;

    public event Action? UnlockCanceled;

    public event Action? KeyFileRequested;

    public event Action? KeyFileRemoved;

    public event Action<int>? GroupSelected;

    public event Action<int>? GroupToggled;

    public event Action<int>? GroupLeft;

    public event Action<int>? EntrySelected;

    public event Action<EntryColumn>? SortRequested;

    public event Action<SearchForm>? SearchChanged;

    public event Action<FieldPlace>? CopyRequested;

    public event Action<int, EntryColumn>? CellCopyRequested;

    public event Action<FieldPlace>? ShowRequested;

    /// <summary>The calls that fail, by name.</summary>
    internal HashSet<string> Fails { get; } = [];

    /// <summary>The calls in their order, from the last <see cref="List{T}.Clear"/> on.</summary>
    internal List<string> Calls { get; } = [];

    internal TabHeader? Header { get; private set; }

    internal UnlockForm? Form { get; private set; }

    internal QuestionForm? Question { get; private set; }

    internal string? ReadOnly { get; private set; }

    internal IRows<GroupRow>? Groups { get; private set; }

    internal int SelectedGroup { get; private set; }

    internal IRows<EntryRow>? Entries { get; private set; }

    internal int? SelectedEntry { get; private set; }

    internal EntryOrder Order { get; private set; }

    internal DetailsForm? Details { get; private set; }

    internal bool HasTyped => _typed.Length > 0;

    /// <summary>The names of the groups that show, each with a dash for every level.</summary>
    internal string[] GroupNames =>
        [
            .. Enumerable
                .Range(0, Groups!.Count)
                .Select(i => Groups[i])
                .Select(group => new string('-', group.Level) + group.Name.Text),
        ];

    internal string[] Titles =>
        [.. Enumerable.Range(0, Entries!.Count).Select(i => Entries[i].Title.Text)];

    public void SetHeader(TabHeader header)
    {
        Call(nameof(SetHeader));
        Header = header;
    }

    public void ShowUnlock(UnlockForm form)
    {
        Call(nameof(ShowUnlock));
        Form = form;
    }

    public SecretText TakePassword()
    {
        Call(nameof(TakePassword));
        var taken = new SecretText(_typed);
        _typed = "";
        return taken;
    }

    public void ClearPassword()
    {
        Call(nameof(ClearPassword));
        _typed = "";
    }

    public void Ask(QuestionForm form, Action<bool> answered) =>
        (Question, _answered) = (form, answered);

    public void CloseQuestion()
    {
        Call(nameof(CloseQuestion));
        (Question, _answered) = (null, null);
    }

    public void ShowDatabase(string? notice)
    {
        Call(nameof(ShowDatabase));
        ReadOnly = notice;
    }

    public void ShowGroups(IRows<GroupRow> rows, int selected)
    {
        Call(nameof(ShowGroups));
        (Groups, SelectedGroup) = (rows, selected);
    }

    public void ShowEntries(IRows<EntryRow> rows, int? selected, EntryOrder order)
    {
        Call(nameof(ShowEntries));
        (Entries, SelectedEntry, Order) = (rows, selected, order);
    }

    public void ShowDetails(DetailsForm details)
    {
        Call(nameof(ShowDetails));
        Details = details;
    }

    /// <summary>The field that shows, or null.</summary>
    internal FieldPlace? ShownPlace { get; private set; }

    /// <summary>The value that shows, or null.</summary>
    internal SecretText? Shown { get; private set; }

    internal string? SearchResult { get; private set; }

    internal int SearchFocused { get; private set; }

    public void ShowValue(FieldPlace place, SecretText value)
    {
        Call(nameof(ShowValue));
        (ShownPlace, Shown) = (place, value);
    }

    public void HideValue()
    {
        Call(nameof(HideValue));
        Shown?.Dispose();
        (ShownPlace, Shown) = (null, null);
    }

    public void ShowSearchResult(string? text)
    {
        Call(nameof(ShowSearchResult));
        SearchResult = text;
    }

    public void FocusSearch() => SearchFocused++;

    public void ClearSearch()
    {
        Call(nameof(ClearSearch));
        SearchResult = null;
    }

    public void ClearGroups()
    {
        Call(nameof(ClearGroups));
        Groups = null;
    }

    public void ClearEntries()
    {
        Call(nameof(ClearEntries));
        Entries = null;
    }

    public void ClearDetails()
    {
        Call(nameof(ClearDetails));
        Details = null;
        Shown?.Dispose();
        (ShownPlace, Shown) = (null, null);
    }

    internal void Type(string text) => _typed = text;

    internal void Unlock() => UnlockRequested?.Invoke();

    internal void Cancel() => UnlockCanceled?.Invoke();

    internal void RequestKeyFile() => KeyFileRequested?.Invoke();

    internal void RemoveKeyFile() => KeyFileRemoved?.Invoke();

    internal void SelectGroup(int row) => GroupSelected?.Invoke(row);

    internal void ToggleGroup(int row) => GroupToggled?.Invoke(row);

    internal void LeaveGroup(int row) => GroupLeft?.Invoke(row);

    internal void SelectEntry(int row) => EntrySelected?.Invoke(row);

    internal void Sort(EntryColumn column) => SortRequested?.Invoke(column);

    internal void Search(string text, bool isPattern = false, bool inGroup = false) =>
        SearchChanged?.Invoke(new SearchForm(text, isPattern, inGroup));

    internal void Copy(FieldKind kind, int index = 0) =>
        CopyRequested?.Invoke(new FieldPlace(kind, index));

    internal void CopyCell(int row, EntryColumn column) => CellCopyRequested?.Invoke(row, column);

    internal void Show(FieldKind kind, int index = 0) =>
        ShowRequested?.Invoke(new FieldPlace(kind, index));

    internal void Answer(bool accepted)
    {
        var answered = _answered!;
        (Question, _answered) = (null, null);
        answered(accepted);
    }

    private void Call(string name)
    {
        Calls.Add(name);
        if (Fails.Contains(name))
        {
            throw new InvalidOperationException("mock private text");
        }
    }
}

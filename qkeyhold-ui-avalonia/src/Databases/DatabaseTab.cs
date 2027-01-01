using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using QKeyhold.App.Config;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Security;
using QKeyhold.Ui.Dialogs;
using QKeyhold.Ui.Icons;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// The content of the tab of one database. Only the tab that shows is in the window; the others keep what
/// they have, and a lock clears them too.
/// </summary>
internal sealed class DatabaseTab : Panel, IDatabaseView
{
    private readonly UnlockPane _form = new();
    private readonly BrowsePanes _panes;
    private readonly DockPanel _body;
    private readonly Border _noticeBar;
    private readonly TextBlock _noticeText = new()
    {
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
    };
    private QuestionPanel? _question;

    /// <summary>True from the change to the database until the first rows are there.</summary>
    private bool _entriesTakeFocus;

    /// <summary>Creates a tab that shows an empty form.</summary>
    internal DatabaseTab()
    {
        _panes = new BrowsePanes(_form);
        _noticeBar = CreateNoticeBar();
        _body = new DockPanel { Children = { _noticeBar, _panes } };
        Children.Add(_body);
        _form.Requested += () => UnlockRequested?.Invoke();
        _form.Canceled += () => UnlockCanceled?.Invoke();
        _form.KeyFileRequested += () => KeyFileRequested?.Invoke();
        _form.KeyFileRemoved += () => KeyFileRemoved?.Invoke();
        _panes.Groups.Selected += row => GroupSelected?.Invoke(row);
        _panes.Groups.Toggled += row => GroupToggled?.Invoke(row);
        _panes.Groups.Left += row => GroupLeft?.Invoke(row);
        _panes.Entries.List.Selected += row => EntrySelected?.Invoke(row);
        _panes.Entries.SortRequested += column => SortRequested?.Invoke(column);
        _panes.Entries.List.CellCopyRequested += (row, column) =>
            CellCopyRequested?.Invoke(row, column);
        _panes.Entries.Search.Changed += form => SearchChanged?.Invoke(form);
        _panes.Details.CopyRequested += place => CopyRequested?.Invoke(place);
        _panes.Details.ShowRequested += place => ShowRequested?.Invoke(place);
        _panes.LayoutChanged += layout => LayoutChanged?.Invoke(layout);
    }

    /// <inheritdoc/>
    public event Action? UnlockRequested;

    /// <inheritdoc/>
    public event Action? UnlockCanceled;

    /// <inheritdoc/>
    public event Action? KeyFileRequested;

    /// <inheritdoc/>
    public event Action? KeyFileRemoved;

    /// <inheritdoc/>
    public event Action<int>? GroupSelected;

    /// <inheritdoc/>
    public event Action<int>? GroupToggled;

    /// <inheritdoc/>
    public event Action<int>? GroupLeft;

    /// <inheritdoc/>
    public event Action<int>? EntrySelected;

    /// <inheritdoc/>
    public event Action<EntryColumn>? SortRequested;

    /// <inheritdoc/>
    public event Action<SearchForm>? SearchChanged;

    /// <inheritdoc/>
    public event Action<FieldPlace>? CopyRequested;

    /// <inheritdoc/>
    public event Action<int, EntryColumn>? CellCopyRequested;

    /// <inheritdoc/>
    public event Action<FieldPlace>? ShowRequested;

    /// <summary>Raised once the user has changed a size.</summary>
    internal event Action<LayoutSettings>? LayoutChanged;

    /// <summary>Raised when <see cref="Header"/>, <see cref="Entries"/> or <see cref="ReadOnly"/> changed.</summary>
    internal event Action? StateChanged;

    /// <summary>Name and state.</summary>
    internal TabHeader Header { get; private set; } = new("", "", TabState.Locked, false);

    /// <summary>The number of entries in the table, or null without one.</summary>
    internal int? Entries { get; private set; }

    /// <summary>Why the database cannot be changed, or null.</summary>
    internal string? ReadOnly { get; private set; }

    /// <summary>The form.</summary>
    internal UnlockPane Form => _form;

    /// <summary>Groups, entries and details.</summary>
    internal BrowsePanes Panes => _panes;

    /// <summary>The question over the tab, or null.</summary>
    internal QuestionPanel? Question => _question;

    private bool IsInWindow => TopLevel.GetTopLevel(this) is not null;

    /// <inheritdoc/>
    public void SetHeader(TabHeader header)
    {
        Header = header;
        _panes.HasPanesBesideForm = header.WasOpen;
        StateChanged?.Invoke();
    }

    /// <inheritdoc/>
    public void ShowUnlock(UnlockForm form)
    {
        _entriesTakeFocus = false;
        _form.Show(form);
        ShowNotice(null);
        _panes.ShowForm(true);
        TakeFocus();
    }

    /// <inheritdoc/>
    public SecretText TakePassword() => _form.Take();

    /// <inheritdoc/>
    public void ClearPassword() => _form.Clear();

    /// <inheritdoc/>
    public void Ask(QuestionForm form, Action<bool> answered)
    {
        CloseQuestion();
        QuestionPanel? panel = null;
        panel = new QuestionPanel(form, answers =>
        {
            // A question of a tab has no fields, so there is no secret in the answers.
            if (_question == panel)
            {
                CloseQuestion();
                answered(answers is not null);
            }
        });
        _question = panel;
        _body.IsEnabled = false;
        Children.Add(panel);
        TakeFocus();
    }

    /// <summary>Hides what was typed and shows. It stays in the fields.</summary>
    internal void HideTyped()
    {
        _form.Password.Box.IsShown = false;
        foreach (var field in _question?.Fields ?? [])
        {
            field.Box.IsShown = false;
        }
    }

    /// <inheritdoc/>
    public void CloseQuestion()
    {
        if (_question is not { } question)
        {
            return;
        }
        _question = null;
        Children.Remove(question);
        _body.IsEnabled = true;
        TakeFocus();
        question.Clear();
    }

    /// <inheritdoc/>
    public void ShowDatabase(string? notice)
    {
        _entriesTakeFocus = true;
        ShowNotice(notice);
        _panes.ShowForm(false);
    }

    /// <inheritdoc/>
    public void ShowGroups(IRows<GroupRow> rows, int selected) =>
        _panes.Groups.Show(rows, selected);

    /// <inheritdoc/>
    public void ShowEntries(IRows<EntryRow> rows, int? selected, EntryOrder order)
    {
        _panes.Entries.Show(rows, selected, order);
        Entries = rows.Count;
        StateChanged?.Invoke();
        if (_entriesTakeFocus)
        {
            _entriesTakeFocus = false;
            TakeFocus();
        }
    }

    /// <inheritdoc/>
    public void ShowDetails(DetailsForm details) => _panes.Details.Show(details);

    /// <inheritdoc/>
    public void ShowValue(FieldPlace place, SecretText value)
    {
        HideValue();
        if (_panes.Details.Parts?.Row(place) is { } row)
        {
            row.ShowValue(value);
        }
        else
        {
            value.Dispose();
        }
    }

    /// <inheritdoc/>
    public void HideValue() => _panes.Details.Parts?.HideValue();

    /// <inheritdoc/>
    public void ShowSearchResult(string? text) => _panes.Entries.Search.ShowResult(text);

    /// <inheritdoc/>
    public void FocusSearch()
    {
        _panes.Entries.Search.Box.Focus();
        _panes.Entries.Search.Box.SelectAll();
    }

    /// <inheritdoc/>
    public void ClearSearch() => _panes.Entries.Search.Clear();

    /// <inheritdoc/>
    public void ClearGroups() => _panes.Groups.Clear();

    /// <inheritdoc/>
    public void ClearEntries()
    {
        Entries = null;
        _panes.Entries.Clear();
        StateChanged?.Invoke();
    }

    /// <inheritdoc/>
    public void ClearDetails() => _panes.Details.Clear();

    /// <summary>Gives the focus to where the user goes on: question, form or table.</summary>
    internal void TakeFocus()
    {
        if (!IsInWindow)
        {
            return;
        }
        // Parts that were never on the screen can take the focus only after a layout.
        UpdateLayout();
        if (_question is { } question)
        {
            question.First.Focus();
        }
        else if (_form.IsVisible)
        {
            _form.TakeFocus();
        }
        else
        {
            _panes.Entries.List.TakeFocus();
        }
    }

    private Border CreateNoticeBar()
    {
        var close = new Button { Content = new IconView(14, Signs.Cross) };
        close.Classes.Add("quiet");
        AutomationProperties.SetName(close, Messages.Get(UiText.ButtonClose));
        ToolTip.SetTip(close, Messages.Get(UiText.ButtonClose));
        DockPanel.SetDock(close, Dock.Right);
        close.Click += (_, _) =>
        {
            _noticeBar.IsVisible = false;
            TakeFocus();
        };
        var bar = new Border
        {
            Child = new DockPanel { Children = { close, _noticeText } },
            IsVisible = false,
        };
        bar.Classes.Add("bar");
        DockPanel.SetDock(bar, Dock.Top);
        return bar;
    }

    private void ShowNotice(string? notice)
    {
        (ReadOnly, _noticeText.Text, _noticeBar.IsVisible) = (notice, notice, notice is not null);
        StateChanged?.Invoke();
    }
}

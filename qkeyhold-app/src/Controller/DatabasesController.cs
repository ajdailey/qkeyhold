using Microsoft.Extensions.Logging;
using QKeyhold.App.About;
using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Storage;

namespace QKeyhold.App.Controller;

/// <summary>Handles the tabs, the recent files and the commands for them. Runs on the UI thread.</summary>
internal sealed class DatabasesController
{
    private static readonly CommandId[] _forEntry =
    [
        CommandId.CopyPassword,
        CommandId.CopyUserName,
        CommandId.CopyAddress,
        CommandId.ShowPassword,
    ];

    private readonly IMainView _window;
    private readonly IDatabasesView _view;
    private readonly DatabaseTools _tools;
    private readonly RecentFiles _recent;
    private readonly LayoutController _layout;
    private readonly ClipboardController _clipboard;
    private readonly List<DatabaseController> _tabs = [];
    private DatabaseController? _selected;
    private bool _isClosed;

    /// <summary>True while the status bar can say that a database is locked.</summary>
    private bool _hasLockNotice;

    /// <summary>Connects the controller to the views and shows the recent files.</summary>
    /// <param name="window">Has title, notices and the marks of the menu.</param>
    /// <param name="desk">Views, store and engine.</param>
    /// <param name="services">The shared services.</param>
    /// <param name="work">Runs work the user waits for.</param>
    /// <param name="saver">Saves recent files and layout.</param>
    /// <param name="privacy">Returns when the clipboard is cleared.</param>
    internal DatabasesController(
        IMainView window,
        DatabaseDesk desk,
        AppServices services,
        BusyWork work,
        SettingsSaver saver,
        Func<PrivacySettings> privacy
    )
    {
        (_window, _view) = (window, desk.View);
        var log = services.Logs.CreateLogger<DatabasesController>();
        _clipboard = new ClipboardController(window, desk, services, privacy);
        _tools = new DatabaseTools(
            desk,
            services.Os,
            work,
            new Upkeep(services.Workers, log),
            _clipboard,
            name => new UiTimer(name, services.Workers, services.Ui, desk.Clock),
            log
        );
        var settings = services.Settings.Current;
        _recent = new RecentFiles(desk.Places, saver, settings.Recent);
        _layout = new LayoutController(window, _view, saver, settings.Layout);
        _view.RecentChosen += index => Open(_recent.At(index));
        _view.TabSelected += tab => Select(Find(tab));
        _view.TabCloseRequested += tab => Close(Find(tab));
        // The system can show the last picture of a minimized window for a long time. With a dialog open, it does
        // not always tell that the window is minimized.
        _view.Minimized += () => _selected?.HideValue();
        _view.ShowRecent(_recent.Show());
        ShowState();
    }

    /// <summary>Runs a command.</summary>
    /// <param name="command">One of <see cref="MenuTable.IsForDatabases"/>.</param>
    internal void Execute(CommandId command)
    {
        switch (command)
        {
            case CommandId.Open:
                _view.ChooseFile(FileChoice.Database, path => Open(_tools.Desk.Places.Refer(path)));
                break;
            case CommandId.CloseTab:
                Close(_selected);
                break;
            case CommandId.Lock:
                if (_selected?.Lock() == true)
                {
                    _clipboard.Clear();
                    TellLock(UiText.NoticeLocked);
                }
                break;
            case CommandId.LockAll:
                LockAll(UiText.NoticeAllLocked);
                break;
            case CommandId.Search when _selected is { State: TabState.Open }:
                _selected.View.FocusSearch();
                break;
            case CommandId.CopyPassword:
                _selected?.Copy(FieldKind.Password);
                break;
            case CommandId.CopyUserName:
                _selected?.Copy(FieldKind.UserName);
                break;
            case CommandId.CopyAddress:
                _selected?.Copy(FieldKind.Address);
                break;
            case CommandId.ShowPassword:
                _selected?.TogglePassword();
                break;
            case CommandId.NextTab:
                Step(1);
                break;
            case CommandId.PreviousTab:
                Step(-1);
                break;
            case CommandId.DetailsRight:
                _layout.Move(DetailsPlace.Right);
                break;
            case CommandId.DetailsBelow:
                _layout.Move(DetailsPlace.Below);
                break;
        }
    }

    /// <summary>
    /// Clears every tab and the clipboard before the window closes. Later, a question about unsaved edits
    /// belongs here, whose answer can keep the window open. A second call does nothing.
    /// </summary>
    /// <param name="closed">Called when the window can close.</param>
    internal void RequestClose(Action closed)
    {
        if (!_isClosed)
        {
            CloseTabs();
            _clipboard.Clear(MainController.ClipboardPatience, closed);
        }
    }

    /// <summary>
    /// Locks every tab without the user: ends an unlock, a question and the choice of a file too.
    /// </summary>
    /// <param name="notice">Why, for the status bar.</param>
    internal void LockByItself(UiText notice)
    {
        _view.DropChoice();
        LockAll(notice);
    }

    /// <summary>Waits until the memory of all locked databases is cleared.</summary>
    internal Task EndedAsync() => _tools.Upkeep.AllEndedAsync();

    /// <summary>Clears every tab, also when the window has closed without a request. Callable twice.</summary>
    internal void CloseAll()
    {
        if (!_isClosed)
        {
            CloseTabs();
            _clipboard.Clear();
        }
    }

    private void CloseTabs()
    {
        _isClosed = true;
        foreach (var tab in _tabs)
        {
            tab.Close();
        }
        _tabs.Clear();
        _selected = null;
    }

    private void Open(DatabaseReference? database)
    {
        // A file dialog can answer after the window has closed.
        if (_isClosed)
        {
            return;
        }
        if (database is null)
        {
            _window.ShowNotice(Messages.Get(UiText.NoticeNotAPlace));
            return;
        }
        // Another choice before the first unlock replaces the file, not adds one.
        var replaced = _selected is { WasOpen: false, State: TabState.Locked } ? _selected : null;
        DatabaseController? added = null;
        added = new DatabaseController(_view.AddTab(), database, _tools, () =>
            Follow(added!, database)
        );
        _tabs.Add(added);
        Select(added);
        if (replaced is not null)
        {
            Remove(replaced);
        }
        _view.SelectTab(added.View);
        ShowState();
    }

    /// <summary>Follows a tab whose state has changed.</summary>
    private void Follow(DatabaseController tab, DatabaseReference database)
    {
        if (tab.State == TabState.Open)
        {
            if (_hasLockNotice)
            {
                _hasLockNotice = false;
                _window.ShowNotice("");
            }
            _recent.Add(database);
            _view.ShowRecent(_recent.Show());
        }
        ShowState();
    }

    private void Close(DatabaseController? tab)
    {
        if (tab is null)
        {
            return;
        }
        var index = _tabs.IndexOf(tab);
        Remove(tab);
        _clipboard.Clear();
        if (_selected is null && _tabs.Count > 0)
        {
            Select(_tabs[Math.Min(index, _tabs.Count - 1)]);
            _view.SelectTab(_selected!.View);
        }
        ShowState();
    }

    /// <summary>Its fields are cleared before the view goes.</summary>
    private void Remove(DatabaseController tab)
    {
        tab.Close();
        _tabs.Remove(tab);
        if (_selected == tab)
        {
            _selected = null;
        }
        _view.RemoveTab(tab.View);
    }

    private void LockAll(UiText notice)
    {
        var isLocked = false;
        foreach (var tab in _tabs)
        {
            isLocked |= tab.Lock();
        }
        _clipboard.Clear();
        if (isLocked)
        {
            TellLock(notice);
        }
    }

    private void TellLock(UiText notice)
    {
        _hasLockNotice = true;
        _window.ShowNotice(Messages.Get(notice));
    }

    private void Step(int by)
    {
        if (_selected is not null && _tabs.Count > 1)
        {
            var index = _tabs.IndexOf(_selected) + by + _tabs.Count;
            Select(_tabs[index % _tabs.Count]);
            _view.SelectTab(_selected.View);
        }
    }

    private void Select(DatabaseController? tab)
    {
        if (tab is not null)
        {
            if (tab != _selected)
            {
                _selected?.HideValue();
            }
            _selected = tab;
            ShowState();
        }
    }

    private DatabaseController? Find(IDatabaseView view) => _tabs.Find(tab => tab.View == view);

    /// <summary>Shows what depends on the tabs: the title of the window and what can be chosen.</summary>
    private void ShowState()
    {
        _window.SetTitle(_selected is null ? AppInfo.Name : $"{_selected.Name} - {AppInfo.Name}");
        _view.SetEnabled(CommandId.CloseTab, _selected is not null);
        _view.SetEnabled(CommandId.Lock, _selected is { State: not TabState.Locked });
        _view.SetEnabled(CommandId.LockAll, _tabs.Exists(tab => tab.State != TabState.Locked));
        _view.SetEnabled(CommandId.Search, _selected is { State: TabState.Open });
        foreach (var command in _forEntry)
        {
            _view.SetEnabled(command, _selected is { HasEntry: true });
        }
        _view.SetEnabled(CommandId.NextTab, _tabs.Count > 1);
        _view.SetEnabled(CommandId.PreviousTab, _tabs.Count > 1);
    }
}

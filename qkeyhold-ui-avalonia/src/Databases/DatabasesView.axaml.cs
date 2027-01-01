using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Ui.Platform;

namespace QKeyhold.Ui.Databases;

/// <summary>The databases of the main window: the tabs, or the recent files before the first unlock.</summary>
internal sealed partial class DatabasesView : UserControl, IDatabasesView
{
    /// <summary>The width of the recent files, and the largest part of the window they take.</summary>
    private const double _startWidth = 240;
    private const double _startPart = 0.35;

    /// <summary>How far one step of the mouse wheel moves the tabs.</summary>
    private const double _wheel = 60;

    private readonly StartPane _start = new();
    private readonly MenuBar? _menus;
    private readonly FileChooser? _files;
    private readonly CopyOverlay? _overlay;
    private readonly Action<UiText> _tell = _ => { };
    private LayoutSettings _layout = new();

    /// <summary>True while the program changes the selection itself.</summary>
    private bool _isSelecting;

    /// <summary>
    /// True from a press of Enter until it goes up. A key that is held repeats, and what it does changes with
    /// the focus: it would send a form again after a failure, press Cancel or answer a question.
    /// </summary>
    private bool _enterIsDown;
    private TopLevel? _window;

    /// <summary>Creates a view without a window, for the designer.</summary>
    public DatabasesView()
    {
        InitializeComponent();
        StartHost.Child = _start;
        AutomationProperties.SetName(Strip, Messages.Get(UiText.TabsTitle));
        _start.Chosen += index => RecentChosen?.Invoke(index);
        Strip.SelectionChanged += (_, _) =>
        {
            if (!_isSelecting && Strip.SelectedItem is TabHead head)
            {
                Show(head.Tab);
                TabSelected?.Invoke(head.Tab);
            }
        };
        // The focus goes into the tab after a click. With the arrow keys it stays on the tabs.
        Strip.AddHandler(
            PointerReleasedEvent,
            (_, _) => Selected?.TakeFocus(),
            handledEventsToo: true
        );
        TabScroll.PointerWheelChanged += (_, e) =>
        {
            TabScroll.Offset -= new Vector((e.Delta.X + e.Delta.Y) * _wheel, 0);
            e.Handled = true;
        };
        AddHandler(KeyDownEvent, PreviewKeyDown, RoutingStrategies.Tunnel);
        ShowRecent([]);
        Arrange();
    }

    /// <summary>Creates the view.</summary>
    /// <param name="menus">Has the menu items to enable.</param>
    /// <param name="files">Lets the user choose a file.</param>
    /// <param name="choose">Runs a command.</param>
    /// <param name="overlay">Lies over the window.</param>
    /// <param name="tell">Shows a notice in the status bar.</param>
    internal DatabasesView(
        MenuBar menus,
        FileChooser files,
        CopyOverlay overlay,
        Action<CommandId> choose,
        Action<UiText> tell
    )
        : this()
    {
        (_menus, _files, _overlay, _tell) = (menus, files, overlay, tell);
        _start.OpenRequested += () => choose(CommandId.Open);
    }

    /// <inheritdoc/>
    public event Action<int>? RecentChosen;

    /// <inheritdoc/>
    public event Action<IDatabaseView>? TabSelected;

    /// <inheritdoc/>
    public event Action<IDatabaseView>? TabCloseRequested;

    /// <inheritdoc/>
    public event Action<LayoutSettings>? LayoutChanged;

    /// <inheritdoc/>
    public event Action? Minimized;

    /// <summary>Raised when what the status bar shows of <see cref="Selected"/> can have changed.</summary>
    internal event Action? StatusChanged;

    /// <summary>The tab that shows, or null.</summary>
    internal DatabaseTab? Selected { get; private set; }

    /// <summary>The recent files.</summary>
    internal StartPane Start => _start;

    /// <summary>The heads of the tabs.</summary>
    internal IEnumerable<TabHead> Heads => Strip.Items.OfType<TabHead>();

    /// <summary>Hides what the user lets show, as the window is minimized or will be at once.</summary>
    internal void TellMinimized()
    {
        foreach (var head in Heads)
        {
            head.Tab.HideTyped();
        }
        Minimized?.Invoke();
    }

    /// <inheritdoc/>
    public IDatabaseView AddTab()
    {
        var tab = new DatabaseTab();
        tab.Panes.Settings = _layout;
        tab.LayoutChanged += layout =>
        {
            SetLayout(layout with { Details = _layout.Details });
            LayoutChanged?.Invoke(layout);
        };
        tab.StateChanged += () =>
        {
            if (tab == Selected)
            {
                Arrange();
                StatusChanged?.Invoke();
            }
        };
        var head = new TabHead(tab);
        head.CloseRequested += () => TabCloseRequested?.Invoke(tab);
        Change(() => Strip.Items.Add(head));
        Arrange();
        return tab;
    }

    /// <inheritdoc/>
    public void RemoveTab(IDatabaseView tab)
    {
        if (Heads.FirstOrDefault(head => head.Tab == tab) is { } head)
        {
            Change(() => Strip.Items.Remove(head));
        }
        if (Selected == tab)
        {
            Show(null);
        }
        Arrange();
    }

    /// <inheritdoc/>
    public void SelectTab(IDatabaseView tab)
    {
        if (Heads.FirstOrDefault(head => head.Tab == tab) is { } head)
        {
            Show(head.Tab);
            head.Tab.TakeFocus();
        }
    }

    /// <inheritdoc/>
    public void ShowRecent(IReadOnlyList<RecentFile> files)
    {
        _start.Show(files);
        EmptyText.Text = Messages.Get(files.Count > 0 ? UiText.MainChoose : UiText.MainEmpty);
    }

    /// <inheritdoc/>
    public void SetLayout(LayoutSettings layout)
    {
        _layout = layout;
        foreach (var head in Heads)
        {
            head.Tab.Panes.Settings = layout;
        }
    }

    /// <inheritdoc/>
    public void SetEnabled(CommandId command, bool enabled) => _menus?.SetEnabled(command, enabled);

    /// <inheritdoc/>
    public void ChooseFile(FileChoice choice, Action<string> chosen) =>
        _files?.Choose(choice, chosen, _tell);

    /// <inheritdoc/>
    public void DropChoice() => _files?.Drop();

    /// <inheritdoc/>
    public void ShowOverlay(string text, bool isFailure) => _overlay?.Show(text, isFailure);

    /// <inheritdoc/>
    public void HideOverlay(bool atOnce)
    {
        if (atOnce)
        {
            _overlay?.Hide();
        }
        else
        {
            _overlay?.Fade();
        }
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        _start.Width = Math.Min(_startWidth, availableSize.Width * _startPart);
        return base.MeasureOverride(availableSize);
    }

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this);
        _window?.AddHandler(KeyUpEvent, EndEnter, RoutingStrategies.Tunnel, handledEventsToo: true);
        _window?.PropertyChanged += FollowWindow;
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _window?.RemoveHandler(KeyUpEvent, EndEnter);
        _window?.PropertyChanged -= FollowWindow;
        _window = null;
    }

    private void PreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled |= _enterIsDown;
            _enterIsDown = true;
        }
    }

    private void EndEnter(object? sender, KeyEventArgs e) => _enterIsDown &= e.Key != Key.Enter;

    /// <summary>A key can go up in another window, which this one does not see.</summary>
    private void FollowWindow(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == WindowBase.IsActiveProperty)
        {
            _enterIsDown = false;
        }
    }

    /// <summary>Puts a tab into the window in place of the one before.</summary>
    private void Show(DatabaseTab? tab)
    {
        if (tab is not null)
        {
            Change(() => Strip.SelectedItem = Heads.First(head => head.Tab == tab));
        }
        if (Selected != tab)
        {
            Selected = tab;
            TabHost.Child = tab;
        }
        Arrange();
        StatusChanged?.Invoke();
    }

    /// <summary>Changes the row of tabs without an event of it.</summary>
    private void Change(Action change)
    {
        var wasSelecting = _isSelecting;
        _isSelecting = true;
        try
        {
            change();
        }
        finally
        {
            _isSelecting = wasSelecting;
        }
    }

    /// <summary>Shows the recent files until a database was open, and no single tab before that.</summary>
    private void Arrange()
    {
        var isStart = Selected is not { Header.WasOpen: true };
        _start.IsVisible = isStart;
        EmptyText.IsVisible = Selected is null;
        TabBar.IsVisible = Strip.Items.Count > 1 || (Strip.Items.Count == 1 && !isStart);
    }
}

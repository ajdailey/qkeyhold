using System.ComponentModel;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Rendering.Composition;
using Avalonia.Styling;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.App.About;
using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.I18n;
using QKeyhold.App.Log;
using QKeyhold.App.View;
using QKeyhold.Core.Concurrency;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui.Databases;
using QKeyhold.Ui.Dialogs;
using QKeyhold.Ui.Platform;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui;

/// <summary>The main window.</summary>
public sealed partial class MainWindow : Window, IMainView, IMinimizedWindow
{
    /// <summary>The key of the system to copy the selected text, and here the one for a password.</summary>
    private static readonly KeyStroke _copy = new(StrokeKey.C);

    private readonly WindowBusyCursor _busyCursor;
    private readonly OsTraits _os;
    private readonly UiTasks _tasks;
    private readonly ILoggerFactory _logs;
    private readonly Keymap _keymap;
    private readonly KeyMapper _keys;
    private readonly DatabasesView _databases;
    private bool _closeNow;

    static MainWindow()
    {
        InputWatch.Register();
        HeldKey.Register();
        MenuKeys.Register();
        // Class handlers come before the toolkit's own access key handler, which listens on the
        // window too.
        KeyDownEvent.AddClassHandler<Window>(HideAccessKeys, RoutingStrategies.Tunnel);
        KeyDownEvent.AddClassHandler<MainWindow>(
            (window, e) => window.PreviewKeyDown(e),
            RoutingStrategies.Tunnel
        );
        // For each dialog, whoever opens it. The toolkit sets the owner right before the dialog shows.
        OwnerProperty.Changed.AddClassHandler<Window>(
            (dialog, _) =>
            {
                if (dialog.IsDialog)
                {
                    InputWatch.MainWindowOf(dialog)?.HideShown();
                }
            }
        );
    }

    /// <summary>Creates the window for the running platform, for the designer.</summary>
    public MainWindow()
        : this(OsTraits.Current, new UiActivity(), NullLoggerFactory.Instance) { }

    /// <summary>Creates the window; the caller shows it.</summary>
    /// <param name="os">The platform's values.</param>
    /// <param name="activity">The trail of UI operations.</param>
    /// <param name="logs">Receives the failures of the window's tasks.</param>
    public MainWindow(OsTraits os, UiActivity activity, ILoggerFactory logs)
    {
        InitializeComponent();
        _tasks = new UiTasks(activity, logs.CreateLogger<UiTasks>());
        Desktop = new Desktop(this, _tasks) { Marked = os.MarkedClipboard };
        _busyCursor = new WindowBusyCursor(this, os.BusyCursor);
        (_os, _logs) = (os, logs);
        _keymap = Keymap.Defaults(os.HasCommandKey);
        _keys = new KeyMapper(os.HasCommandKey);
        MenuBar = MenuBar.Create(os);
        MenuBar.Attach(this, MenuHost, _keymap, Choose);
        FileChooser = new FileChooser(this, _tasks, HideShown);
        SecretClipboard = new SecretClipboard(
            () => Desktop.Clipboard(),
            os.ClipboardMarks,
            _tasks,
            () => Desktop.Selection(),
            () => Desktop.Marked
        );
        Overlay = new CopyOverlay(_tasks);
        Root.Children.Add(Overlay);
        _databases = new DatabasesView(MenuBar, FileChooser, Overlay, Choose, text =>
            ShowNotice(Messages.Get(text))
        );
        _databases.StatusChanged += ShowStatus;
        BodyHost.Child = _databases;
        ReadOnlyText.Text = Messages.Get(UiText.StatusReadOnly);
        WarningLink.Content = Messages.Get(UiText.StatusWarnings);
        ToolTip.SetTip(WarningLink, Messages.Get(UiText.StatusWarningsTip));
        WarningLink.Click += (_, _) => Choose(CommandId.ShowLog);
    }

    /// <inheritdoc/>
    public event Action<CommandId>? CommandChosen;

    /// <inheritdoc/>
    public event Action? CloseRequested;

    /// <inheritdoc/>
    public event Action<CancelEventArgs>? InputComes;

    /// <inheritdoc/>
    public string Toolkit { get; } =
        "Avalonia "
        + typeof(Window)
            .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];

    /// <summary>Shows the databases.</summary>
    public IDatabasesView Databases => _databases;

    /// <summary>Takes copied values.</summary>
    public ISecretClipboard SecretClipboard { get; }

    internal CopyOverlay Overlay { get; }

    internal FileChooser FileChooser { get; }

    internal MenuBar MenuBar { get; }

    internal Desktop Desktop { get; }

    /// <summary>Creates what follows the sleep of the computer and the lock of the session.</summary>
    /// <param name="workers">Runs what waits for the system.</param>
    public IDesktopWatch CreateWatch(Workers workers) =>
        DesktopWatch.Create(_os, this, workers, _logs.CreateLogger<IDesktopWatch>());

    /// <summary>Where the pointer was on the screen when it was last over a window of the program.</summary>
    internal PixelPoint? PointerPlace { get; set; }

    /// <summary>Tells the controller that a key or the mouse is used, before anything else.</summary>
    /// <param name="input">Canceled when the input must have no effect.</param>
    internal void NoteInput(CancelEventArgs input) => InputComes?.Invoke(input);

    void IMinimizedWindow.Minimizes() => HideShown();

    /// <summary>
    /// Hides every password and other hidden value that shows. Each dialog, question and window to choose a file
    /// calls it before it shows: with a dialog open, Windows does not always tell that the window is minimized.
    /// </summary>
    internal void HideShown() => _databases.HideShown();

    /// <inheritdoc/>
    public void SetTitle(string title) => Title = title;

    /// <inheritdoc/>
    public void SetTheme(ThemeMode mode)
    {
        Application.Current!.RequestedThemeVariant = mode switch
        {
            ThemeMode.Light => ThemeVariant.Light,
            ThemeMode.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
        SetMark(CommandId.ThemeSystem, mode == ThemeMode.System);
        SetMark(CommandId.ThemeLight, mode == ThemeMode.Light);
        SetMark(CommandId.ThemeDark, mode == ThemeMode.Dark);
    }

    /// <inheritdoc/>
    public void SetMark(CommandId command, bool marked) => MenuBar.SetMark(command, marked);

    /// <inheritdoc/>
    public void SetBusy(bool busy) => _busyCursor.Set(busy);

    /// <inheritdoc/>
    public void ShowNotice(string message)
    {
        NoticeText.Text = message;
        ToolTip.SetTip(NoticeText, message);
    }

    /// <inheritdoc/>
    public void ShowCountdown(string? text) =>
        (CountdownText.Text, CountdownText.IsVisible) = (text, text is not null);

    /// <inheritdoc/>
    public void ShowPreferences(PrivacySettings current, Action<PrivacySettings> accepted)
    {
        if (!OwnedWindows.OfType<PreferencesDialog>().Any())
        {
            ShowOver(new PreferencesDialog(current, accepted));
        }
    }

    /// <inheritdoc/>
    public void ShowWarningMarker(bool shown) => WarningLink.IsVisible = shown;

    /// <inheritdoc/>
    public void ShowAbout(AboutInfo about, string licenses) =>
        ShowOver(new AboutDialog(about, licenses, CopyFromDialog, OpenFromDialog, _tasks));

    /// <inheritdoc/>
    public void ShowText(string title, string text, bool atEnd)
    {
        var window = new TextWindow(title, text, atEnd, CopyFromDialog);
        _busyCursor.Apply(window);
        window.Show(this);
    }

    /// <inheritdoc/>
    public void CopyText(string text, Action failed) => Desktop.CopyText(text, failed);

    /// <inheritdoc/>
    public Task DrawAsync()
    {
        UpdateLayout();
        return ElementComposition
            .GetElementVisual(this)
            ?.Compositor.RequestCompositionBatchCommitAsync()
            .Rendered
            ?? Task.CompletedTask;
    }

    /// <inheritdoc/>
    public void CloseNow()
    {
        _closeNow = true;
        Close();
    }

    /// <inheritdoc/>
    public void OpenFolder(string folder, Action failed) => Desktop.OpenFolder(folder, failed);

    /// <inheritdoc/>
    public void OpenPage(Uri page, Action failed) => Desktop.OpenPage(page, failed);

    /// <summary>
    /// Leaves the user's request to close to the controller. The end of the system's session does
    /// not wait for an answer.
    /// </summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (
            !_closeNow
            && e.CloseReason != WindowCloseReason.OSShutdown
            && CloseRequested is { } request
        )
        {
            e.Cancel = true;
            request();
        }
        base.OnClosing(e);
    }

    /// <summary>Copies for a dialog, which has no place for a notice of its own.</summary>
    private void CopyFromDialog(string text) =>
        CopyText(text, () => ShowNotice(Messages.Get(UiText.NoticeNotCopied)));

    /// <summary>Opens a page for a dialog.</summary>
    private void OpenFromDialog(Uri page) =>
        OpenPage(page, () => ShowNotice(Messages.Format(UiText.NoticeNotOpened, page)));

    private void ShowOver(Window dialog)
    {
        _busyCursor.Apply(dialog);
        _tasks.Start("dialog", () => Modal.Open(dialog, this));
    }

    /// <summary>Keeps Option from showing access keys on macOS, which has none.</summary>
    private static void HideAccessKeys(Window window, KeyEventArgs e)
    {
        WindowBase? owner = window;
        while (owner is not (null or MainWindow))
        {
            owner = owner.Owner;
        }
        e.Handled |=
            e.Key is Key.LeftAlt or Key.RightAlt && owner is MainWindow { _os.HasCommandKey: true };
    }

    private void PreviewKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && _keys.Stroke(e) is { } stroke && _keymap.Find(stroke) is { } command)
        {
            if (
                stroke == _copy
                && FocusManager.GetFocusedElement() is TextBox or SelectableTextBlock
            )
            {
                // The control copies the selected text.
                return;
            }
            e.Handled = true;
            if (stroke == _copy && FocusManager.GetFocusedElement() is SecretField)
            {
                return;
            }
            Choose(command);
        }
    }

    /// <summary>
    /// A shortcut of an item that is not available does nothing, like the item. The menu bar of macOS gives no
    /// event for a click, so the choice counts as input here.
    /// </summary>
    private void Choose(CommandId command)
    {
        var input = new CancelEventArgs();
        NoteInput(input);
        if (!input.Cancel && MenuBar.IsEnabled(command))
        {
            CommandChosen?.Invoke(command);
        }
    }

    /// <summary>Shows how many entries the table has, and whether the database can be changed.</summary>
    private void ShowStatus()
    {
        var tab = _databases.Selected;
        StatusPart.IsVisible = tab?.Entries is not null;
        EntriesText.Text = tab?.Entries is { } number ? GroupLine.Entries(number) : null;
        ReadOnlyText.IsVisible = tab?.ReadOnly is not null;
        ToolTip.SetTip(ReadOnlyText, tab?.ReadOnly);
    }
}

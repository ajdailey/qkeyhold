using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.App.About;
using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.I18n;
using QKeyhold.App.Log;
using QKeyhold.App.View;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui.Databases;
using QKeyhold.Ui.Platform;

namespace QKeyhold.Ui;

/// <summary>The main window.</summary>
public sealed partial class MainWindow : Window, IMainView
{
    private readonly WindowBusyCursor _busyCursor;
    private readonly OsTraits _os;
    private readonly UiTasks _tasks;
    private readonly Keymap _keymap;
    private readonly KeyMapper _keys;
    private readonly DatabasesView _databases;
    private bool _closeNow;

    static MainWindow()
    {
        MenuKeys.Register();
        // Class handlers come before the toolkit's own access key handler, which listens on the
        // window too.
        KeyDownEvent.AddClassHandler<Window>(HideAccessKeys, RoutingStrategies.Tunnel);
        KeyDownEvent.AddClassHandler<MainWindow>(
            (window, e) => window.PreviewKeyDown(e),
            RoutingStrategies.Tunnel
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
        Desktop = new Desktop(this, _tasks);
        _busyCursor = new WindowBusyCursor(this, os.BusyCursor);
        _os = os;
        _keymap = Keymap.Defaults(os.HasCommandKey);
        _keys = new KeyMapper(os.HasCommandKey);
        MenuBar = MenuBar.Create(os);
        MenuBar.Attach(this, MenuHost, _keymap, Choose);
        FileChooser = new FileChooser(this, _tasks);
        _databases = new DatabasesView(MenuBar, FileChooser, Choose, text =>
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
    public string Toolkit { get; } =
        "Avalonia "
        + typeof(Window)
            .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];

    /// <summary>Shows the databases.</summary>
    public IDatabasesView Databases => _databases;

    internal FileChooser FileChooser { get; }

    internal MenuBar MenuBar { get; }

    internal Desktop Desktop { get; }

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
        _tasks.Start("dialog", () => dialog.ShowDialog(this));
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
            e.Handled = true;
            Choose(command);
        }
    }

    /// <summary>A shortcut of an item that is not available does nothing, like the item.</summary>
    private void Choose(CommandId command)
    {
        if (MenuBar.IsEnabled(command))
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

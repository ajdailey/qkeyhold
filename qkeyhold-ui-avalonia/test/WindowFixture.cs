using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Microsoft.Extensions.Logging;
using QKeyhold.App;
using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.Controller;
using QKeyhold.App.Log;
using QKeyhold.App.Tests.Databases;
using QKeyhold.Core.Concurrency;
using QKeyhold.Core.Config;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Logging;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui.Platform;

namespace QKeyhold.Ui.Tests;

/// <summary>The main window with its controller.</summary>
internal sealed class WindowFixture : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("qkeyhold-ui-").FullName;
    private readonly RecentLog _recent = new();
    private readonly Workers _workers;

    /// <summary>Opens the window.</summary>
    /// <param name="os">The platform it behaves as; Linux by default.</param>
    /// <param name="clock">Tells the time; the system by default.</param>
    internal WindowFixture(OsTraits? os = null, TimeProvider? clock = null)
    {
        var file = new LogFile(Path.Combine(_folder, "logs"), OsTraits.Current);
        Logs = new LogHub(TextWriter.Null, LogLevel.Warning, _recent, file);
        _workers = new Workers(Logs.CreateLogger<Workers>());
        Settings = new SettingsStore(_folder, OsTraits.Current, Logs.CreateLogger<SettingsStore>());
        Window = new MainWindow(os ?? new LinuxTraits(), Activity, Logs);
        Window.Desktop.Clipboard = () => Clipboard;
        if (Window.Desktop.Marked is not null)
        {
            // With the name of the mark that the platform has.
            var calls = new FakeWindowsClipboard(Clipboard);
            Window.Desktop.Marked = new WindowsClipboard(calls, os!.ClipboardMarks[0].Format);
        }
        var store = new LocalStore(
            new DatabaseBackups(
                new BackupSettings(Path.Combine(_folder, "backups"), 5, false),
                OsTraits.Current,
                Logs.CreateLogger<DatabaseBackups>()
            ),
            OsTraits.Current,
            Logs.CreateLogger<LocalStore>()
        );
        _ = new MainController(
            Window,
            new AppServices(
                _workers,
                new AvaloniaUiDispatcher(Activity),
                Activity,
                new SettingsLocation(_folder, SettingsMode.Requested),
                Settings,
                _recent,
                file,
                Logs,
                os ?? OsTraits.Current
            ),
            new DatabaseDesk(
                Window.Databases,
                new DatabaseServices(Engine, Kdbx.Tests.Support.Engine.Writer(), store),
                store,
                clock ?? TimeProvider.System,
                Window.SecretClipboard,
                Watch
            )
        );
        Window.Show();
    }

    /// <summary>The clipboard of the window. No test uses that of the system.</summary>
    internal FakeSystemClipboard Clipboard { get; } = new();

    internal FakeWatch Watch { get; } = new();

    internal UiActivity Activity { get; } = new();

    internal LogHub Logs { get; }

    /// <summary>The records Show Log shows.</summary>
    internal IReadOnlyList<string> Log => _recent.Snapshot();

    internal SettingsStore Settings { get; }

    /// <summary>The engine of the program, with hooks.</summary>
    internal HookedEngine Engine { get; } = new();

    internal MainWindow Window { get; }

    public void Dispose()
    {
        Window.CloseNow();
        Task.Run(() => _workers.CloseAsync(TestSettings.Bound)).GetAwaiter().GetResult();
        _workers.Dispose();
        Logs.Dispose();
        Directory.Delete(_folder, recursive: true);
        Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
    }

    internal static void Click(Button button) =>
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    internal CommandMenuItem Item(CommandId command) =>
        Assert.IsType<WindowMenuBar>(Window.MenuBar).Item(command);

    internal void Choose(CommandId command) =>
        Item(command).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
}

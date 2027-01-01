using Microsoft.Extensions.Logging;
using QKeyhold.App.About;
using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Concurrency;

namespace QKeyhold.App.Controller;

/// <summary>Handles the main window's commands. Runs on the UI thread.</summary>
public sealed class MainController
{
    /// <summary>
    /// The longest time a clipboard in use holds up the exit. It is a part of <see cref="Workers.CloseBound"/>, and less
    /// than a request of the system to end the program allows for the window.
    /// </summary>
    public static readonly TimeSpan ClipboardPatience = TimeSpan.FromSeconds(2);

    private readonly IMainView _view;
    private readonly HelpController _help;
    private readonly SettingsSaver _saver;
    private readonly PreferencesController _preferences;
    private readonly DatabasesController? _databases;
    private readonly AutoLock? _autoLock;
    private readonly TimeProvider _clock;
    private long? _closing;
    private bool _closed;

    /// <summary>Connects the controller to its view and applies the saved settings.</summary>
    /// <param name="view">The main window.</param>
    /// <param name="services">The shared services.</param>
    /// <param name="desk">Opens and shows databases, or null for a window that cannot.</param>
    public MainController(IMainView view, AppServices services, DatabaseDesk? desk = null)
    {
        _view = view;
        _clock = desk?.Clock ?? TimeProvider.System;
        var work = new BusyWork(
            services.Workers,
            services.Ui,
            new BusyCounter(busy => IfOpen(() => view.SetBusy(busy)))
        );
        _help = new HelpController(view, services, work, IfOpen);
        _saver = new SettingsSaver(
            services.Workers,
            services.Ui,
            services.Settings,
            services.Logs.CreateLogger<SettingsSaver>(),
            () => IfOpen(() => view.ShowNotice(Messages.Get(UiText.NoticeNotSaved)))
        );
        view.SetTitle(AppInfo.Name);
        view.SetTheme(services.Settings.Current.Theme);
        _preferences = new PreferencesController(view, _saver, services.Settings.Current.Privacy);
        if (desk is not null)
        {
            var databases = new DatabasesController(view, desk, services, work, _saver, () =>
                _preferences.Current
            );
            _databases = databases;
            _autoLock = new AutoLock(
                services,
                desk,
                () => _preferences.Current,
                databases.LockByItself,
                databases.EndedAsync,
                view.DrawAsync
            );
            _preferences.Changed += _autoLock.Renew;
            view.InputComes += e => e.Cancel |= _autoLock.NoteInput();
            _autoLock.Start();
        }
        new DriveCheck(services, text => IfOpen(() => view.ShowNotice(text))).Start();
        view.CommandChosen += command =>
            services.Activity.Run(command.ToString(), () => Execute(command));
        view.CloseRequested += Close;
        view.Closed += (_, _) =>
        {
            _closed = true;
            _autoLock?.Stop();
            _databases?.CloseAll();
            _help.Detach();
        };
    }

    /// <summary>Closes the window as the user does, for a request of the system to end the program.</summary>
    public void Quit() => Close();

    /// <summary>
    /// What is left of <see cref="Workers.CloseBound"/> for the background tasks. It counts from the moment the
    /// window was asked to close: the clearing of the databases starts then, beside the wait for the clipboard.
    /// </summary>
    public TimeSpan CloseTimeLeft
    {
        get
        {
            var left = _closing is { } start
                ? Workers.CloseBound - _clock.GetElapsedTime(start)
                : Workers.CloseBound;
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    private void Execute(CommandId command)
    {
        switch (command)
        {
            case CommandId.Exit:
                Close();
                break;
            case CommandId.Preferences:
                _preferences.Show();
                break;
            case CommandId.ThemeSystem:
                ChangeTheme(ThemeMode.System);
                break;
            case CommandId.ThemeLight:
                ChangeTheme(ThemeMode.Light);
                break;
            case CommandId.ThemeDark:
                ChangeTheme(ThemeMode.Dark);
                break;
            case var _ when MenuTable.IsForDatabases(command):
                _databases?.Execute(command);
                break;
            default:
                _help.Execute(command);
                break;
        }
    }

    private void Close()
    {
        _closing ??= _clock.GetTimestamp();
        if (_databases is null)
        {
            _view.CloseNow();
        }
        else
        {
            _databases.RequestClose(_view.CloseNow);
        }
    }

    private void ChangeTheme(ThemeMode mode)
    {
        _view.SetTheme(mode);
        _saver.Save(settings => settings with { Theme = mode });
    }

    /// <summary>Drops a result that arrives after the window has closed.</summary>
    private void IfOpen(Action action)
    {
        if (!_closed)
        {
            action();
        }
    }
}

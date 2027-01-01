using Avalonia;
using Microsoft.Extensions.Logging;
using QKeyhold.App;
using QKeyhold.App.About;
using QKeyhold.App.Cli;
using QKeyhold.App.Config;
using QKeyhold.App.Controller;
using QKeyhold.App.I18n;
using QKeyhold.App.Log;
using QKeyhold.Core.Concurrency;
using QKeyhold.Core.Config;
using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui;

namespace QKeyhold.Launcher;

/// <summary>Creates the shared services, runs the user interface and closes the services.</summary>
internal static class Gui
{
    /// <summary>Runs until the main window has closed.</summary>
    /// <param name="commandLine">The parsed command line.</param>
    /// <returns>The exit status.</returns>
    internal static int Run(CommandLine commandLine)
    {
        var os = OsTraits.Current;
        os.SurviveSizeLimit();
        // First of all: a start that fails opens a window too.
        var refused = os.RefuseRemoteBuses();
        SettingsLocation location;
        try
        {
            location = SettingsLocation.Resolve(
                commandLine.Settings,
                AppContext.BaseDirectory,
                os,
                Environment.GetEnvironmentVariable,
                // Empty for a home folder that does not exist.
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            );
        }
        catch (DirectoryNotFoundException) when (commandLine.Settings is null)
        {
            return Fail(UiText.StartNoHome);
        }
        catch (IOException)
        {
            return Fail(UiText.StartBadSettings);
        }
        var recent = new RecentLog();
        var file = new LogFile(Path.Combine(location.Folder, "logs"), os);
        using var logs = new LogHub(Console.Error, commandLine.Level, recent, file);
        var log = logs.CreateLogger(nameof(Gui));
        Protect(os, log);
        foreach (var name in refused)
        {
            log.LogWarning("{Name} names another computer and is not used", name);
        }
        AppDomain.CurrentDomain.UnhandledException += (_, crash) =>
            CrashLog.Write(
                file.Folder,
                os,
                $"{AppInfo.Name} {AppInfo.Version}, {OsTraits.Description}, {OsTraits.Runtime}",
                crash.ExceptionObject
            );
        var settings = new SettingsStore(location.Folder, os, logs.CreateLogger<SettingsStore>());
        if (settings.Load().DebugLogFile || commandLine.DebugLogFile)
        {
            OpenLogFile(file, log);
        }
        log.LogInformation(
            "{Name} {Version} on {System}",
            AppInfo.Name,
            AppInfo.Version,
            OsTraits.Description
        );
        using var workers = new Workers(logs.CreateLogger<Workers>());
        var activity = new UiActivity();
        var services = new AppServices(
            workers,
            new AvaloniaUiDispatcher(activity),
            activity,
            location,
            settings,
            recent,
            file,
            logs,
            os
        );
        ShutdownHook? hook = null;
        MainController? controller = null;
        int status;
        using (
            var keyboard = os.SecureKeyboard.Start(reason =>
                log.LogWarning(
                    "Other programs can read typed passwords, as secure entry failed: {Reason}",
                    reason
                )
            )
        )
        {
            try
            {
                status = AppBuilder
                    .Configure(() =>
                        new QKeyholdApplication(
                            () => ComposeMainWindow(services, out controller, out hook),
                            keyboard,
                            logs.CreateLogger<QKeyholdApplication>()
                        )
                    )
                    .UsePlatformDetect()
                    .StartWithClassicDesktopLifetime([]);
            }
            catch (Exception e) when (StartFailure.IsMissingDisplay(e))
            {
                // Below the default level: the user gets the message and no stack trace.
                log.LogInformation(e, "No display");
                return StartFailure.Report(
                    Messages.Get(UiText.StartNoDisplay),
                    Console.Error,
                    window: null
                );
            }
        }
        // The UI loop has ended, so blocking this thread holds nothing up; CloseAsync never
        // resumes on it.
        var bound = controller?.CloseTimeLeft ?? Workers.CloseBound;
        var left = workers.CloseAsync(bound).GetAwaiter().GetResult();
        if (left.Count > 0)
        {
            log.LogWarning("Still running at exit: {Tasks}", string.Join(", ", left));
        }
        hook?.Dispose();
        return status;
    }

    /// <summary>What has to be in place before the toolkit starts and the first password is typed.</summary>
    private static void Protect(OsTraits os, ILogger log)
    {
        if (os.KeepOutOfDumps() is { } reason)
        {
            log.LogWarning("A crash can write passwords to the drive: {Reason}", reason);
        }
        if (os.LoadAhead(QKeyholdApplication.TextLibrary) is { } missing)
        {
            log.LogWarning("The program can crash after a font was installed: {Reason}", missing);
        }
    }

    private static int Fail(UiText reason) =>
        StartFailure.Report(Messages.Get(reason), Console.Error, StartFailure.ShowWindow);

    private static void OpenLogFile(LogFile file, ILogger log)
    {
        try
        {
            file.Open();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("Cannot open the debug log file: {Reason}", e.Message);
        }
    }

    private static MainWindow ComposeMainWindow(
        AppServices services,
        out MainController controller,
        out ShutdownHook hook
    )
    {
        var failures = new UiFailures(
            services.Logs.CreateLogger<UiFailures>(),
            TimeProvider.System
        );
        AvaloniaUiDispatcher.OnFailure(failures.Continue);
        var window = new MainWindow(services.Os, services.Activity, services.Logs);
        var created = new MainController(
            window,
            services,
            Databases.Compose(
                window.Databases,
                window.SecretClipboard,
                window.CreateWatch(services.Workers),
                services
            )
        );
        controller = created;
        // Creating and first showing the window is slow and not a stall to report.
        window.Opened += (_, _) => StartWatchdog(services);
        hook = new ShutdownHook(
            services.Workers,
            () => services.Ui.Post("shutdown", created.Quit),
            Environment.Exit,
            services.Logs.CreateLogger<ShutdownHook>(),
            ShutdownHook.Bound
        );
        hook.Register();
        return window;
    }

    private static void StartWatchdog(AppServices services)
    {
        var watchdogLog = services.Logs.CreateLogger<EventLoopWatchdog>();
        if (watchdogLog.IsEnabled(LogLevel.Debug))
        {
            new EventLoopWatchdog(
                services.Ui,
                services.Activity,
                watchdogLog,
                EventLoopWatchdog.DefaultInterval,
                EventLoopWatchdog.DefaultBound
            ).Start(services.Workers);
        }
    }
}

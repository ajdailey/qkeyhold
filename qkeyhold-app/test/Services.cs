using Microsoft.Extensions.Logging;
using QKeyhold.App.Config;
using QKeyhold.Core.Concurrency;
using QKeyhold.Core.Config;
using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.App.Tests;

/// <summary>Real services over a temporary settings folder, with a UI thread the test runs.</summary>
internal sealed class Services : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly LogHub _logs;

    /// <summary>Creates the services.</summary>
    /// <param name="os">What the controllers see; the running system by default.</param>
    internal Services(OsTraits? os = null)
    {
        var recent = new RecentLog();
        var file = new LogFile(_folder.File("settings", "logs"), OsTraits.Current);
        _logs = new LogHub(TextWriter.Null, LogLevel.Warning, recent, file);
        Settings = _folder.File("settings");
        App = new AppServices(
#pragma warning disable CA2000 // Dispose of this class disposes the workers.
            new Workers(_logs.CreateLogger<Workers>()),
#pragma warning restore CA2000
            Ui,
            Ui.Activity,
            new SettingsLocation(Settings, SettingsMode.Requested),
            new SettingsStore(Settings, OsTraits.Current, _logs.CreateLogger<SettingsStore>()),
            recent,
            file,
            _logs,
            os ?? OsTraits.Current
        );
    }

    internal ManualUiDispatcher Ui { get; } = new();

    internal string Settings { get; }

    internal AppServices App { get; }

    public void Dispose()
    {
        Assert.Empty(
            Task.Run(() => App.Workers.CloseAsync(TestSettings.Bound)).GetAwaiter().GetResult()
        );
        App.Workers.Dispose();
        _logs.Dispose();
        _folder.Dispose();
    }
}

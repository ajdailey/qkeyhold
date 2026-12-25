using Microsoft.Extensions.Logging;
using QKeyhold.App.Config;
using QKeyhold.App.Log;
using QKeyhold.App.View;
using QKeyhold.Core.Concurrency;
using QKeyhold.Core.Config;
using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.App;

/// <summary>What the launcher creates once and every controller shares.</summary>
/// <param name="Workers">Runs background tasks.</param>
/// <param name="Ui">Posts to the UI thread.</param>
/// <param name="Activity">Names the UI operation in progress.</param>
/// <param name="Location">The settings folder.</param>
/// <param name="Settings">The saved settings, loaded.</param>
/// <param name="Recent">The recent log lines.</param>
/// <param name="LogFile">The debug log file.</param>
/// <param name="Logs">Creates loggers.</param>
/// <param name="Os">The operating system's values.</param>
public sealed record AppServices(
    Workers Workers,
    IUiDispatcher Ui,
    UiActivity Activity,
    SettingsLocation Location,
    SettingsStore Settings,
    RecentLog Recent,
    LogFile LogFile,
    ILoggerFactory Logs,
    OsTraits Os
);

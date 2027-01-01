using Avalonia.Controls;
using Microsoft.Extensions.Logging;
using QKeyhold.Core.Concurrency;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Ui.Platform;

/// <summary>Chooses the class that follows the session on the running system.</summary>
internal static class DesktopWatch
{
    /// <summary>Creates the class for a platform.</summary>
    /// <param name="os">The platform's values.</param>
    /// <param name="window">Gets the messages of Windows.</param>
    /// <param name="workers">Runs what waits for the system.</param>
    /// <param name="log">Receives failures.</param>
    internal static IDesktopWatch Create(
        OsTraits os,
        TopLevel window,
        Workers workers,
        ILogger log
    ) =>
        os.DesktopSource switch
        {
            DesktopSource.WindowMessages => new WindowsDesktopWatch(window),
            DesktopSource.Workspace => new MacDesktopWatch(log),
            _ => new LinuxDesktopWatch(workers, BusAddresses.OfSystem()),
        };
}

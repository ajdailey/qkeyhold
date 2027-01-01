namespace QKeyhold.Launcher.Tests;

/// <summary>
/// Every place that starts a background task, with what the user sees while it runs. A new place
/// fails the test until it is listed, so whether it shows a busy cursor is decided each time.
/// </summary>
public sealed class BusyCoverageTests
{
    private const string _workers = "QKeyhold.Core.Concurrency.Workers::TryStart";

    private const string _busyWork = "QKeyhold.App.Controller.BusyWork::Start";

    private const string _busyTask = "QKeyhold.App.Controller.BusyWork::StartTask";

    /// <summary>What the user sees while a task runs.</summary>
    private enum Shows
    {
        /// <summary>The busy cursor; <see cref="Site.Call"/> raises it.</summary>
        Busy,

        /// <summary>Nothing: upkeep the user did not start or does not wait for.</summary>
        Upkeep,
    }

    /// <param name="Shows">What the user sees.</param>
    /// <param name="From">The method that makes the call; null for none.</param>
    /// <param name="Call">The call that shows the activity.</param>
    private sealed record Site(Shows Shows, string? From = null, string? Call = null);

    private static readonly Site _upkeep = new(Shows.Upkeep);

    private static readonly Dictionary<string, Site> _sites = new()
    {
        ["App.Controller.BusyWork#Start"] = new(
            Shows.Busy,
            "App.Controller.BusyWork#Start",
            _busyTask
        ),
        ["App.Controller.BusyWork#StartTask"] = new(
            Shows.Busy,
            "App.Controller.BusyWork#StartTask",
            "QKeyhold.App.View.BusyCounter::Raise"
        ),
        // Opening a database, sorting and searching its table, and reading an entry or a field.
        ["App.Controller.Lane#Start"] = new(Shows.Busy, "App.Controller.Lane#Start", _busyTask),
        // The log switch, the folders and the licenses of the Help menu.
        ["App.Controller.HelpController#Show"] = new(
            Shows.Busy,
            "App.Controller.HelpController#Show",
            _busyWork
        ),
        // The time until the lock, and the answer to a system that waits with its sleep.
        ["App.Controller.AutoLock#Finish"] = _upkeep,
        ["App.Controller.AutoLock#Start"] = _upkeep,
        ["App.Controller.DriveCheck#Start"] = _upkeep,
        ["App.Controller.SettingsSaver#Save"] = _upkeep,
        // Memory that is cleared after the view was emptied.
        // The seconds of the clipboard, and the end of a message or of a value that shows.
        ["App.Controller.UiTimer#Start"] = _upkeep,
        ["App.Controller.Upkeep#Clear"] = _upkeep,
        ["App.Controller.Upkeep#End"] = _upkeep,
        ["App.Log.EventLoopWatchdog#Start"] = _upkeep,
        ["Launcher.ShutdownHook#Request"] = _upkeep,
        ["Ui.Platform.LinuxDesktopWatch#Start"] = _upkeep,
    };

    private static readonly CompiledCall[] _calls = [.. Shipped.All.SelectMany(CompiledCode.Calls)];

    [Fact]
    public void Every_place_that_starts_a_task_is_listed() =>
        Assert.Equal(
            _sites.Keys.Order(StringComparer.Ordinal),
            _calls
                .Where(call => call.Target is _workers or _busyWork or _busyTask)
                .Select(call => call.Site)
                .Distinct()
                .Order(StringComparer.Ordinal)
        );

    [Fact]
    public void Each_listed_task_shows_what_the_list_says() =>
        Assert.Empty(
            _sites
                .Where(site =>
                    site.Value is { Call: { } call, From: { } from } && !Makes(from, call)
                )
                .Select(site => site.Key)
        );

    /// <summary>The check above fails for a method that does not make the call.</summary>
    [Fact]
    public void A_missing_call_is_noticed()
    {
        Assert.True(
            Makes("App.Controller.BusyWork#StartTask", "QKeyhold.App.View.BusyCounter::Raise")
        );
        Assert.False(
            Makes("App.Controller.SettingsSaver#Save", "QKeyhold.App.View.BusyCounter::Raise")
        );
    }

    private static bool Makes(string site, string target) =>
        _calls.Any(call => call.Site == site && call.Target == target);
}

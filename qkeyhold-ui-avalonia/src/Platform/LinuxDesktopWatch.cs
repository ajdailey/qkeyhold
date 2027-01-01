using Microsoft.Win32.SafeHandles;
using QKeyhold.Core.Concurrency;
using QKeyhold.Core.Util.Os;
using Tmds.DBus.Protocol;

namespace QKeyhold.Ui.Platform;

/// <summary>Where the two buses of D-Bus are, or null where there is none.</summary>
/// <param name="System">The bus with logind.</param>
/// <param name="Session">The bus with the screen saver.</param>
/// <param name="SessionId">The name logind has for the session, or null.</param>
internal sealed record BusAddresses(string? System, string? Session, string? SessionId)
{
    /// <summary>Returns those of the running system.</summary>
    internal static BusAddresses OfSystem() =>
        new(
            LocalBus.Of(DBusAddress.System),
            LocalBus.Of(DBusAddress.Session),
            Environment.GetEnvironmentVariable("XDG_SESSION_ID")
        );
}

/// <summary>
/// Linux: logind tells of the sleep, and that the session is locked or another one takes the screen; the
/// screen saver of the desktop tells of the lock too. The sleep waits for the answer, up to the time logind
/// allows, 5 seconds by default.
/// </summary>
/// <param name="workers">Runs the connections.</param>
/// <param name="addresses">Where the buses are.</param>
/// <param name="clock">Measures the pauses; the system by default.</param>
internal sealed class LinuxDesktopWatch(
    Workers workers,
    BusAddresses addresses,
    TimeProvider? clock = null
) : IDesktopWatch
{
    private const string _logind = "org.freedesktop.login1";
    private const string _manager = "/org/freedesktop/login1";
    private const string _managerType = "org.freedesktop.login1.Manager";
    private const int _tries = 3;

    /// <summary>The interfaces of the screen savers, which all have the signal ActiveChanged.</summary>
    private static readonly string[] _savers =
    [
        "org.freedesktop.ScreenSaver",
        "org.gnome.ScreenSaver",
        "org.cinnamon.ScreenSaver",
        "org.mate.ScreenSaver",
        "org.xfce.ScreenSaver",
    ];

    private readonly LinuxBus _system = new(addresses.System, clock);
    private readonly LinuxBus _desktop = new(addresses.Session, clock);

    /// <summary>Which parts are followed, or null before the start.</summary>
    internal LinuxSources? Sources { get; private set; }

    /// <inheritdoc/>
    public IDisposable Start(
        Action<DesktopChange, Action> told,
        Action<DesktopChange, string?> missing
    )
    {
#pragma warning disable CA2000 // The workers can still hold its token at the end.
        var end = new CancellationTokenSource();
#pragma warning restore CA2000
        var sources = new LinuxSources(missing);
        Sources = sources;
        Follow("follow-sleep", stop => FollowSleepAsync(told, sources, stop));
        Follow("follow-session", stop => FollowSessionAsync(told, sources, stop));
        Follow("follow-screen-saver", stop => FollowDesktopAsync(told, sources, stop));
        return new End(() => _ = end.CancelAsync());

        void Follow(string name, Func<CancellationToken, Task> follow) =>
            workers.TryStart(name, async stop =>
            {
                using var ends = CancellationTokenSource.CreateLinkedTokenSource(stop, end.Token);
                try
                {
                    await follow(ends.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // The window has closed, or the program ends.
                }
            });
    }

    /// <summary>
    /// Follows logind for the sleep. The session has a connection of its own: a try for one that is missing
    /// leaves the other alone.
    /// </summary>
    private async Task FollowSleepAsync(
        Action<DesktopChange, Action> told,
        LinuxSources sources,
        CancellationToken stop
    )
    {
        using var sleep = new SleepDelay();
        await _system
            .KeepAsync(
                async (bus, again) =>
                {
                    var hasSleep = await LinuxBus
                        .TryAsync(
                            bus,
                            each => FollowSleepAsync(each, sleep, told, again, stop),
                            stop
                        )
                        .ConfigureAwait(false);
                    sources.Sleep = hasSleep;
                    return hasSleep;
                },
                () => { },
                stop
            )
            .ConfigureAwait(false);
    }

    /// <summary>Follows logind for the session.</summary>
    private async Task FollowSessionAsync(
        Action<DesktopChange, Action> told,
        LinuxSources sources,
        CancellationToken stop
    )
    {
        var session = new LinuxSession(addresses.SessionId);
        var wasLost = false;
        await _system
            .KeepAsync(
                async (bus, _) =>
                {
                    var hasSession = await LinuxBus
                        .TryAsync(bus, each => session.FollowAsync(each, told, wasLost), stop)
                        .ConfigureAwait(false);
                    sources.Session = hasSession;
                    wasLost = !hasSession && (wasLost || bus is null);
                    return hasSession;
                },
                () => wasLost = true,
                stop
            )
            .ConfigureAwait(false);
    }

    /// <summary>Follows the screen saver.</summary>
    private Task FollowDesktopAsync(
        Action<DesktopChange, Action> told,
        LinuxSources sources,
        CancellationToken stop
    ) =>
        _desktop.KeepAsync(
            async (bus, _) =>
            {
                var hasSaver = await LinuxBus
                    .TryAsync(bus, each => FollowSaverAsync(each, told), stop)
                    .ConfigureAwait(false);
                sources.Saver = hasSaver;
                return hasSaver;
            },
            () => { },
            stop
        );

    private async Task<bool> FollowSleepAsync(
        DBusConnection bus,
        SleepDelay sleep,
        Action<DesktopChange, Action> told,
        Action again,
        CancellationToken stop
    )
    {
        await bus.WatchSignalAsync(
                _logind,
                _manager,
                _managerType,
                "PrepareForSleep",
                static (Message message, object? _) => ReadSwitch(message),
                (Notification<bool?> note) =>
                {
                    if (note is { HasValue: true, Value: true })
                    {
                        told(DesktopChange.Sleeps, sleep.Release);
                    }
                    else if (note is { HasValue: true, Value: false })
                    {
                        told(DesktopChange.Wakes, () => { });
                        _ = PrepareNextAsync();
                    }
                },
                ObserverFlags.None,
                emitOnCapturedContext: false
            )
            .ConfigureAwait(false);
        return await DelaySleepAsync(sleep, stop).ConfigureAwait(false);

        async Task PrepareNextAsync()
        {
            try
            {
                if (!await DelaySleepAsync(sleep, stop).ConfigureAwait(false))
                {
                    again();
                }
            }
            catch (OperationCanceledException)
            {
                // The program ends.
            }
        }
    }

    /// <summary>Reads a signal with one value, or null when it has another form: any program can send one.</summary>
    private static bool? ReadSwitch(Message message) =>
        message.SignatureAsString == "b" ? message.GetBodyReader().ReadBool() : null;

    /// <summary>
    /// Asks logind to wait with the next sleep until the answer. Each question has a connection of its own: the
    /// library can take an answer with a file handle for damaged when a signal comes with it, and then ends the
    /// connection. logind holds to the handle, not to the connection.
    /// </summary>
    private async Task<bool> DelaySleepAsync(SleepDelay sleep, CancellationToken stop)
    {
        for (var i = 0; i < _tries; i++)
        {
            using var bus = await _system.ConnectAsync(stop).ConfigureAwait(false);
            if (
                await LinuxBus
                    .TryAsync(bus, each => DelaySleepAsync(each, sleep), stop)
                    .ConfigureAwait(false)
            )
            {
                return true;
            }
        }
        return false;
    }

    private static async Task<bool> DelaySleepAsync(DBusConnection bus, SleepDelay sleep)
    {
        var delay = await bus.CallMethodAsync(
                CreateCall(),
                static (Message message, object? _) =>
                    message.SignatureAsString == "h"
                        ? message.GetBodyReader().ReadHandle<SafeFileHandle>()
                        : null,
                null
            )
            .ConfigureAwait(false);
        if (delay is null)
        {
            return false;
        }
        sleep.Take(delay);
        return true;

        MessageBuffer CreateCall()
        {
            using var writer = bus.GetMessageWriter();
            writer.WriteMethodCallHeader(_logind, _manager, _managerType, "Inhibit", "ssss");
            writer.WriteString("sleep");
            writer.WriteString("QKeyhold");
            writer.WriteString("Locks the open databases");
            writer.WriteString("delay");
            return writer.CreateMessage();
        }
    }

    private static async Task<bool> FollowSaverAsync(
        DBusConnection bus,
        Action<DesktopChange, Action> told
    )
    {
        foreach (var saver in _savers)
        {
            await bus.AddMatchAsync(
                    new MatchRule
                    {
                        Type = MessageType.Signal,
                        Interface = saver,
                        Member = "ActiveChanged",
                    },
                    static (Message message, object? _) => ReadSwitch(message),
                    (Notification<bool?> note) =>
                    {
                        if (note is { HasValue: true, Value: true })
                        {
                            told(DesktopChange.Locks, () => { });
                        }
                    },
                    emitOnCapturedContext: false
                )
                .ConfigureAwait(false);
        }
        var services = await bus.ListServicesAsync().ConfigureAwait(false);
        return services.Any(_savers.Contains);
    }

    /// <summary>Holds up the sleep while it has what logind gave. Any thread may call it.</summary>
    private sealed class SleepDelay : IDisposable
    {
        private readonly Lock _gate = new();
        private SafeFileHandle? _delay;
        private bool _isOver;

        public void Dispose()
        {
            lock (_gate)
            {
                _isOver = true;
                _delay?.Dispose();
                _delay = null;
            }
        }

        /// <summary>Keeps a delay for the next sleep.</summary>
        internal void Take(SafeFileHandle? delay)
        {
            lock (_gate)
            {
                _delay?.Dispose();
                _delay = _isOver ? null : delay;
                if (_isOver)
                {
                    delay?.Dispose();
                }
            }
        }

        /// <summary>Lets the computer sleep.</summary>
        internal void Release() => Take(null);
    }
}

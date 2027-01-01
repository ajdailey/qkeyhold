using Microsoft.Extensions.Logging;
using QKeyhold.App.Config;
using QKeyhold.App.I18n;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.App.Controller;

/// <summary>
/// Locks when nobody used the windows for a time, when the computer goes to sleep and when the session of
/// the user is locked. Runs on the UI thread, with a worker that looks at the time.
/// </summary>
internal sealed class AutoLock
{
    /// <summary>The longest wait for the picture of the window. A window that is covered can have none.</summary>
    internal static readonly TimeSpan DrawBound = TimeSpan.FromSeconds(1);

    /// <summary>How often the worker looks. After a sleep no other event has to come.</summary>
    internal static readonly TimeSpan Look = TimeSpan.FromSeconds(1);

    private readonly AppServices _services;
    private readonly DatabaseDesk _desk;
    private readonly Func<PrivacySettings> _settings;
    private readonly Action<UiText> _lock;
    private readonly Func<Task> _ended;
    private readonly Func<Task> _draw;
    private readonly ILogger _log;

    /// <summary>The time of the lock, or null for never. The worker reads it too.</summary>
    private volatile Deadline? _deadline;

    /// <summary>1 while a call to the UI thread is on its way.</summary>
    private int _isPosted;

    /// <summary>1 while a lock of the session is on its way to the UI thread. Any program can send many.</summary>
    private int _isLockPosted;
    private IDisposable? _watch;
    private bool _isStopped;

    /// <summary>Creates it; <see cref="Start"/> starts it.</summary>
    /// <param name="services">The shared services.</param>
    /// <param name="desk">Has the clock and follows the session.</param>
    /// <param name="settings">Returns the settings that count now.</param>
    /// <param name="locks">Locks everything, with the notice for the status bar.</param>
    /// <param name="ended">Waits until the memory of all locked databases is cleared.</param>
    /// <param name="draw">Draws the window and waits until it is on the screen.</param>
    internal AutoLock(
        AppServices services,
        DatabaseDesk desk,
        Func<PrivacySettings> settings,
        Action<UiText> locks,
        Func<Task> ended,
        Func<Task> draw
    )
    {
        (_services, _desk, _settings, _lock) = (services, desk, settings, locks);
        (_ended, _draw) = (ended, draw);
        _log = services.Logs.CreateLogger<AutoLock>();
        Renew();
    }

    /// <summary>Starts to look at the time and at the session.</summary>
    internal void Start()
    {
        _services.Workers.TryStart("auto-lock", LookAsync);
        _watch = _desk.Watch.Start(Tell, Miss);
    }

    /// <summary>Stops following the session; the worker ends with the program.</summary>
    internal void Stop()
    {
        _isStopped = true;
        _deadline = null;
        _watch?.Dispose();
        _watch = null;
    }

    /// <summary>Starts the time again, also after the settings have changed.</summary>
    internal void Renew() =>
        _deadline =
            !_isStopped && _settings().IdleMinutes is > 0 and var minutes
                ? new Deadline(_desk.Clock, TimeSpan.FromMinutes(minutes))
                : null;

    /// <summary>Notes that the user does something.</summary>
    /// <returns>
    /// True when the time was over, as after a sleep. Everything is locked then, and the input must have no
    /// effect: it was meant for what showed before.
    /// </returns>
    internal bool NoteInput()
    {
        var wasOver = LockIfOver();
        Renew();
        return wasOver;
    }

    private async Task LookAsync(CancellationToken stop)
    {
        while (true)
        {
            await Task.Delay(Look, _desk.Clock, stop).ConfigureAwait(false);
            if (_deadline is { HasPassed: true } && Interlocked.Exchange(ref _isPosted, 1) == 0)
            {
                _services.Ui.Post("auto-lock", () =>
                {
                    Volatile.Write(ref _isPosted, 0);
                    LockIfOver();
                });
            }
        }
    }

    private bool LockIfOver()
    {
        if (_deadline is not { HasPassed: true })
        {
            return false;
        }
        Renew();
        _lock(UiText.NoticeLockedIdle);
        return true;
    }

    /// <summary>Takes a change of the session, on any thread.</summary>
    private void Tell(DesktopChange change, Action done)
    {
        if (_services.Ui.IsUiThread)
        {
            // The system can wait with its sleep for this call.
            Follow(change, done);
        }
        else if (change != DesktopChange.Locks)
        {
            _services.Ui.Post("desktop-change", () => Follow(change, done));
        }
        else if (Interlocked.Exchange(ref _isLockPosted, 1) == 1)
        {
            done();
        }
        else
        {
            _services.Ui.Post("desktop-change", () =>
            {
                Volatile.Write(ref _isLockPosted, 0);
                Follow(change, done);
            });
        }
    }

    private void Follow(DesktopChange change, Action done)
    {
        var drawn = Task.CompletedTask;
        try
        {
            switch (change)
            {
                case var _ when _isStopped:
                    break;
                case DesktopChange.Sleeps when _settings().LocksOnSleep:
                    _lock(UiText.NoticeLockedSleep);
                    drawn = _draw();
                    break;
                case DesktopChange.Locks when _settings().LocksWithSession:
                    _lock(UiText.NoticeLockedSession);
                    break;
                case DesktopChange.Wakes:
                    LockIfOver();
                    break;
            }
        }
        finally
        {
            Finish(drawn, done);
        }
    }

    /// <summary>
    /// Answers the system once no key and no database is in memory and the picture on the screen is that of the
    /// locked window.
    /// </summary>
    private void Finish(Task drawn, Action done)
    {
        var ended = _ended();
        var isStarted = _services.Workers.TryStart("answer-system", async stop =>
        {
            try
            {
                await ended.WaitAsync(stop).ConfigureAwait(false);
                await Task.WhenAny(drawn, Task.Delay(DrawBound, stop)).ConfigureAwait(false);
            }
            finally
            {
                done();
            }
        });
        if (!isStarted)
        {
            done();
        }
    }

    private void Miss(DesktopChange change, string? why)
    {
        if (why is null)
        {
            _log.LogInformation("The system tells again when it {Change}", Word(change));
        }
        else
        {
            _log.LogWarning(
                "The system does not tell when it {Change}: {Reason}",
                Word(change),
                why
            );
        }
    }

    private static string Word(DesktopChange change) =>
        change == DesktopChange.Locks ? "locks the session" : "sleeps or wakes";
}

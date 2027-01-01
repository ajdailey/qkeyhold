using QKeyhold.App.Config;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Security;

namespace QKeyhold.App.Controller;

/// <summary>
/// Puts values on the clipboard, tells the user, and takes them back after a time. Runs on the UI thread.
/// </summary>
internal sealed class ClipboardController
{
    /// <summary>How long the message over the window stays.</summary>
    internal static readonly TimeSpan OverlayTime = TimeSpan.FromSeconds(1);

    /// <summary>The same for a failure, which takes longer to read.</summary>
    internal static readonly TimeSpan FailureTime = TimeSpan.FromSeconds(4);

    /// <summary>The time until a clearing that failed is tried again. Each further one waits twice as long.</summary>
    internal static readonly TimeSpan RetryTime = TimeSpan.FromSeconds(2);

    /// <summary>The longest time between two tries.</summary>
    internal static readonly TimeSpan LongestRetryTime = TimeSpan.FromMinutes(1);

    /// <summary>The time between two tries while the program ends, which waits for a short time only.</summary>
    internal static readonly TimeSpan ExitRetryTime = TimeSpan.FromMilliseconds(200);

    private static readonly TimeSpan _second = TimeSpan.FromSeconds(1);

    private readonly IMainView _window;
    private readonly IDatabasesView _view;
    private readonly ISecretClipboard _clipboard;
    private readonly TimeProvider _clock;
    private readonly Func<PrivacySettings> _settings;
    private readonly UiTimer _countdown;
    private readonly UiTimer _overlay;
    private readonly UiTimer _patience;
    private readonly UiTimer _retry;
    private Deadline? _end;

    /// <summary>The time until the next try, or null while no clearing has failed.</summary>
    private TimeSpan? _retryTime;

    /// <summary>Ends the wait of the exit, or null while the program runs.</summary>
    private Action? _exit;

    /// <summary>Grows with each copy and each clearing: an answer to an earlier one counts no more.</summary>
    private int _number;

    /// <summary>Creates the controller.</summary>
    /// <param name="window">Shows the seconds left.</param>
    /// <param name="desk">Has the clipboard, the clock and the place for the message.</param>
    /// <param name="services">The shared services.</param>
    /// <param name="settings">Returns the settings that count now.</param>
    internal ClipboardController(
        IMainView window,
        DatabaseDesk desk,
        AppServices services,
        Func<PrivacySettings> settings
    )
    {
        (_window, _view, _clipboard, _clock, _settings) = (
            window,
            desk.View,
            desk.Clipboard,
            desk.Clock,
            settings
        );
        _countdown = Timer("clear-clipboard");
        _overlay = Timer("hide-overlay");
        _patience = Timer("leave-clipboard");
        _retry = Timer("clear-clipboard-again");

        UiTimer Timer(string name) => new(name, services.Workers, services.Ui, desk.Clock);
    }

    /// <summary>Copies a value.</summary>
    /// <param name="value">The value; the clipboard disposes it.</param>
    /// <param name="copied">What to tell: the kind of field, never its name or value.</param>
    internal void Copy(SecretText value, UiText copied)
    {
        EndCountdown();
        _retry.Stop();
        var number = ++_number;
        _clipboard.Put(value, isThere =>
        {
            if (number != _number)
            {
                return;
            }
            if (!isThere)
            {
                TellFailure(Messages.Get(UiText.OverlayNotCopied));
                // The value copied before can still be there, and its countdown has ended.
                TakeBack();
                return;
            }
            _retryTime = null;
            _window.ShowNotice("");
            ShowOverlay(Messages.Get(copied), isFailure: false);
            var seconds = _settings().ClearSeconds;
            if (seconds == 0)
            {
                _window.ShowCountdown(
                    Messages.Format(UiText.StatusCopiedUntilLock, Messages.Get(copied))
                );
                return;
            }
            _end = new Deadline(_clock, TimeSpan.FromSeconds(seconds));
            Count(copied);
        });
    }

    /// <summary>Says in the place of the message that nothing was copied.</summary>
    /// <param name="text">Why.</param>
    internal void TellFailure(string text) => ShowOverlay(text, isFailure: true);

    /// <summary>Takes the value back, and every message about it away.</summary>
    internal void Clear()
    {
        EndCountdown();
        _overlay.Stop();
        _view.HideOverlay(atOnce: true);
        TakeBack();
    }

    /// <summary>Clears the clipboard, and tries again later when the system does not let it.</summary>
    private void TakeBack()
    {
        _retry.Stop();
        var number = ++_number;
        _clipboard.Clear(isCleared =>
        {
            // A later copy or clearing has its own answer.
            if (number == _number)
            {
                Follow(isCleared);
            }
        });
    }

    private void Follow(bool isCleared)
    {
        if (!isCleared)
        {
            var time = _retryTime ?? RetryTime;
            _retryTime = time * 2 < LongestRetryTime ? time * 2 : LongestRetryTime;
            _window.ShowNotice(Messages.Get(UiText.NoticeNotCleared));
            _retry.Start(_exit is null ? time : ExitRetryTime, TakeBack);
            return;
        }
        if (_retryTime is not null)
        {
            _retryTime = null;
            _window.ShowNotice(Messages.Get(UiText.NoticeClearedLater));
        }
        _exit?.Invoke();
    }

    /// <summary>
    /// Takes the value back before the program ends, and tries again while the clipboard is in use, which must
    /// not hold the exit up for long. For one call.
    /// </summary>
    /// <param name="bound">The longest wait.</param>
    /// <param name="done">Called once, when the value is gone or the time is over.</param>
    internal void Clear(TimeSpan bound, Action done)
    {
        var isDone = false;
        _exit = Finish;
        Clear();
        if (!isDone)
        {
            _patience.Start(bound, Finish);
        }

        void Finish()
        {
            if (!isDone)
            {
                isDone = true;
                _patience.Stop();
                _retry.Stop();
                done();
            }
        }
    }

    private void Count(UiText copied)
    {
        var left = _end!.Left;
        if (left == TimeSpan.Zero)
        {
            Clear();
            return;
        }
        var seconds = (int)Math.Ceiling(left.TotalSeconds);
        _window.ShowCountdown(Messages.Format(UiText.StatusCopied, Messages.Get(copied), seconds));
        // To the next full second, and never longer: the time can pass in a sleep.
        var next = left - TimeSpan.FromSeconds(seconds - 1);
        _countdown.Start(next < _second ? next : _second, () => Count(copied));
    }

    private void EndCountdown()
    {
        _countdown.Stop();
        _end = null;
        _window.ShowCountdown(null);
    }

    private void ShowOverlay(string text, bool isFailure)
    {
        _view.ShowOverlay(text, isFailure);
        _overlay.Start(isFailure ? FailureTime : OverlayTime, () =>
            _view.HideOverlay(atOnce: false)
        );
    }
}

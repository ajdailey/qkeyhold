using Avalonia.Input.Platform;
using QKeyhold.App.View;
using QKeyhold.Core.Security;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Ui.Platform;

/// <summary>
/// The clipboard for a value of a database. The calls of the system run one after the other, as some of them
/// wait for other programs. For the UI thread.
/// </summary>
/// <param name="clipboard">Returns the clipboard, or null where the system lacks one.</param>
/// <param name="marks">What keeps a value out of a history.</param>
/// <param name="tasks">Runs the calls and logs their failures.</param>
/// <param name="selection">
/// Returns the clipboard of X11 that takes each text selected with the mouse, or null where there is none.
/// </param>
/// <param name="marked">
/// Returns what takes a value back on a system where the toolkit can lose track of it, or null.
/// </param>
/// <param name="clock">Times the tries of <paramref name="marked"/>; the system by default.</param>
internal sealed class SecretClipboard(
    Func<IClipboard?> clipboard,
    IReadOnlyList<ClipboardMark> marks,
    UiTasks tasks,
    Func<IClipboard?>? selection = null,
    Func<IMarkedClipboard?>? marked = null,
    TimeProvider? clock = null
) : ISecretClipboard
{
    /// <summary>
    /// How often the system is asked to take a value back. Together with the pauses it takes less than the time the exit
    /// waits for the clipboard.
    /// </summary>
    internal const int MarkedTries = 8;

    /// <summary>How often a clearing through the toolkit is tried.</summary>
    private const int _tries = 3;

    /// <summary>The time between two tries. Most programs have the clipboard open for less.</summary>
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(100);

    /// <summary>The value that is there or on its way, or null.</summary>
    private SecretTransfer? _current;

    /// <summary>
    /// True from the first time the system was given a value until it has confirmed that none is left. It can have
    /// a copy of its own, also of a value before the last one.
    /// </summary>
    private bool _mayHold;

    /// <summary>The last call, which never fails.</summary>
    private Task _last = Task.CompletedTask;

    /// <inheritdoc/>
    public void Put(SecretText value, Action<bool> done)
    {
        // From here on a program that still asks for the value before gets an empty text.
        _current?.Dispose();
        var transfer = new SecretTransfer(value, marks);
        _current = transfer;
        Run(
            "copy-field",
            async () =>
            {
                if (_current != transfer)
                {
                    return false;
                }
                try
                {
                    var system = Find();
                    _mayHold = true;
                    await system.SetDataAsync(transfer);
                }
                catch
                {
                    transfer.Dispose();
                    throw;
                }
                return _current == transfer;
            },
            done
        );
    }

    /// <inheritdoc/>
    public void Clear(Action<bool> done)
    {
        if (selection?.Invoke() is { } selected)
        {
            tasks.Start("clear-selection", () => ClearSelectionAsync(selected));
        }
        if (_current is null && !_mayHold)
        {
            done(true);
            return;
        }
        _current?.Dispose();
        _current = null;
        Run(
            "clear-clipboard",
            marked?.Invoke() is { } system ? () => TakeBackAsync(system) : ClearAsync,
            done
        );
    }

    /// <summary>
    /// The toolkit gives the selected part of a search to every program that asks. What another program has
    /// selected stays.
    /// </summary>
    private static async Task ClearSelectionAsync(IClipboard selected)
    {
        if (await selected.TryGetInProcessDataAsync() is not null)
        {
            await selected.ClearAsync();
        }
    }

    private IClipboard Find() =>
        clipboard() ?? throw new InvalidOperationException("The system has no clipboard.");

    /// <summary>
    /// Clears the clipboard while it has a value of this class: every one is taken back by now. Between the
    /// question and the clearing another program can put something there; macOS and X11 have no call for both.
    /// </summary>
    private async Task<bool> ClearAsync()
    {
        for (var i = 1; ; i++)
        {
            try
            {
                if (clipboard() is { } found)
                {
                    if (await found.TryGetInProcessDataAsync() is SecretTransfer)
                    {
                        await found.ClearAsync();
                    }
                    _mayHold = false;
                    return true;
                }
                // The window is gone, and with it the way to the clipboard.
                return !_mayHold;
            }
            catch (Exception) when (i < _tries)
            {
                // Another program holds the clipboard. The last failure is logged.
            }
        }
    }

    /// <summary>
    /// The same through the system itself, which asks and clears in one step. The window is not needed.
    /// </summary>
    private async Task<bool> TakeBackAsync(IMarkedClipboard system)
    {
        for (var i = 1; system.TakeBack() is { } reason; i++)
        {
            if (i == MarkedTries)
            {
                throw new InvalidOperationException($"The clipboard was not cleared: {reason}.");
            }
            await Task.Delay(_pause, clock ?? TimeProvider.System);
        }
        _mayHold = false;
        return true;
    }

    private void Run(string name, Func<Task<bool>> work, Action<bool> done)
    {
        var before = _last;
        var ended = new TaskCompletionSource();
        _last = ended.Task;
        tasks.Start(
            name,
            async () =>
            {
                await before;
                bool result;
                try
                {
                    result = await work();
                }
                finally
                {
                    ended.SetResult();
                }
                done(result);
            },
            () => done(false)
        );
    }
}

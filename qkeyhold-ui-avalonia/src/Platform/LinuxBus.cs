using QKeyhold.Core.Util.Os;
using Tmds.DBus.Protocol;

namespace QKeyhold.Ui.Platform;

/// <summary>
/// Connections to one message bus on this computer. Each wait has a limit: a bus or a service can take a question
/// and never answer. What answers wrongly counts as missing, like what does not answer.
/// </summary>
/// <param name="address">Where the bus is, or null.</param>
/// <param name="clock">Measures the pauses; the system by default.</param>
internal sealed class LinuxBus(string? address, TimeProvider? clock)
{
    /// <summary>The time until the next try, which grows from the first to the second.</summary>
    private static readonly TimeSpan _pause = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _longestPause = TimeSpan.FromMinutes(1);

    /// <summary>The longest wait for a connection, and for what one part asks.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>
    /// Holds a connection for one part of the system for as long as the program runs. After a loss, and while
    /// the part is missing, it tries again. The connection before stays until the part is there on another one, as
    /// it can still tell of something.
    /// </summary>
    /// <param name="follow">
    /// Follows a connection, or learns that there is none, and returns whether the part is there. What it gets
    /// beside it starts the next try.
    /// </param>
    /// <param name="lost">Called when a connection has ended.</param>
    /// <param name="stop">Ends it.</param>
    internal async Task KeepAsync(
        Func<DBusConnection?, Action, Task<bool>> follow,
        Action lost,
        CancellationToken stop
    )
    {
        DBusConnection? bus = null;
        Task ended = Task.CompletedTask;
        try
        {
            for (var pause = _pause; ; )
            {
                var again = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                var next = await ConnectAsync(stop).ConfigureAwait(false);
                bool isThere;
                try
                {
                    isThere = await follow(next, () => again.TrySetResult()).ConfigureAwait(false);
                }
                catch
                {
                    next?.Dispose();
                    throw;
                }
                if (isThere || bus is null || ended.IsCompleted)
                {
                    bus?.Dispose();
                    bus = next;
                    ended = bus?.DisconnectedAsync() ?? Task.Delay(Timeout.Infinite, stop);
                }
                else
                {
                    next?.Dispose();
                }
                if (address is null)
                {
                    return;
                }
                // A connection that ends is replaced soon, also while its part is still missing.
                if (isThere)
                {
                    await Task.WhenAny(ended, again.Task).WaitAsync(stop).ConfigureAwait(false);
                }
                else
                {
                    using var rest = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    await Task.WhenAny(ended, Task.Delay(pause, _clock, rest.Token))
                        .ConfigureAwait(false);
                    await rest.CancelAsync().ConfigureAwait(false);
                    stop.ThrowIfCancellationRequested();
                }
                if (isThere || ended.IsCompleted)
                {
                    pause = _pause;
                    await Task.Delay(pause, _clock, stop).ConfigureAwait(false);
                }
                else
                {
                    pause = pause * 2 < _longestPause ? pause * 2 : _longestPause;
                }
                if (ended.IsCompleted)
                {
                    lost();
                }
            }
        }
        finally
        {
            bus?.Dispose();
        }
    }

    /// <summary>Opens a connection, which the caller disposes, or returns null.</summary>
    internal async Task<DBusConnection?> ConnectAsync(CancellationToken stop)
    {
        if (LocalBus.Of(address) is not { } local)
        {
            return null;
        }
        var bus = new DBusConnection(new DBusConnectionOptions(local) { AutoConnect = false });
        try
        {
            await WaitAsync(bus.ConnectAsync().AsTask(), stop).ConfigureAwait(false);
            return bus;
        }
        catch (Exception e) when (!IsCanceled(e, stop))
        {
            // The caller tells what is missing.
            bus.Dispose();
            return null;
        }
        catch
        {
            bus.Dispose();
            throw;
        }
    }

    /// <summary>Returns false when a part of the system is not there, refuses or does not answer.</summary>
    internal static async Task<bool> TryAsync(
        DBusConnection? bus,
        Func<DBusConnection, Task<bool>> follow,
        CancellationToken stop
    )
    {
        if (bus is null)
        {
            return false;
        }
        try
        {
            var answer = follow(bus);
            await WaitAsync(answer, stop).ConfigureAwait(false);
            return await answer.ConfigureAwait(false);
        }
        catch (Exception e) when (!IsCanceled(e, stop))
        {
            // The caller tells what is missing. An answer of a wrong type gives any exception.
            return false;
        }
    }

    private static bool IsCanceled(Exception failure, CancellationToken stop) =>
        failure is OperationCanceledException && stop.IsCancellationRequested;

    /// <summary>
    /// Waits for an answer, but not for long. A call that is given up ends with its connection, and nobody looks
    /// at its failure.
    /// </summary>
    private static async Task WaitAsync(Task answer, CancellationToken stop)
    {
        try
        {
            await answer.WaitAsync(Patience, stop).ConfigureAwait(false);
        }
        finally
        {
            _ = answer.ContinueWith(
                static late => _ = late.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted
                    | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
        }
    }
}

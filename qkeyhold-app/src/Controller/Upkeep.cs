using Microsoft.Extensions.Logging;
using QKeyhold.Core.Concurrency;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Logging;

namespace QKeyhold.App.Controller;

/// <summary>
/// Ends sessions and clears late results on a worker, as clearing a large database takes too long for the
/// UI thread. Callable from any thread.
/// </summary>
/// <param name="workers">Runs the work; once they are closed it runs on the caller's thread.</param>
/// <param name="log">Receives a failure, without its message, which can name a file.</param>
internal sealed class Upkeep(Workers workers, ILogger log)
{
    private readonly Lock _gate = new();

    /// <summary>What still has to end, a session with the address of its database.</summary>
    private readonly List<(string? Address, Task Ended)> _ending = [];

    /// <summary>Locks a session and disposes it.</summary>
    /// <param name="session">The session.</param>
    /// <param name="address">The address of its database, for <see cref="EndedAsync"/>.</param>
    internal void End(DatabaseSession session, string address)
    {
        var ended = Begin(address);
        var isStarted = workers.TryStart("end-session", async _ =>
        {
            try
            {
                await session.LockAsync().ConfigureAwait(false);
            }
            catch (Exception e)
            {
                Log(log, "Locking a database", e);
            }
            finally
            {
                Finish(session, ended);
            }
        });
        if (!isStarted)
        {
            Finish(session, ended);
        }
    }

    /// <summary>
    /// Waits until no session with a database ends any more. The next unlock would find its files in use.
    /// </summary>
    /// <param name="address">The address of the database.</param>
    /// <param name="cancel">Ends the wait.</param>
    internal Task EndedAsync(string address, CancellationToken cancel)
    {
        lock (_gate)
        {
            return Task.WhenAll(
                    _ending.Where(each => each.Address == address).Select(each => each.Ended)
                )
                .WaitAsync(cancel);
        }
    }

    /// <summary>
    /// Waits until nothing ends any more: no session, no work that was ended and can still hold a password or
    /// a database, and no result that is cleared.
    /// </summary>
    internal Task AllEndedAsync()
    {
        lock (_gate)
        {
            return Task.WhenAll(_ending.Select(each => each.Ended));
        }
    }

    /// <summary>Notes work that was ended and is not over yet.</summary>
    /// <param name="ended">Ends with it and never fails.</param>
    internal void Follow(Task ended)
    {
        if (ended.IsCompleted)
        {
            return;
        }
        lock (_gate)
        {
            _ending.Add((null, ended));
        }
        _ = ended.ContinueWith(
            Remove,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
    }

    /// <summary>Disposes a result nobody waits for.</summary>
    internal void Clear(IDisposable result)
    {
        var ended = Begin(null);
        var isStarted = workers.TryStart("clear-result", _ =>
        {
            Finish(result, ended);
            return Task.CompletedTask;
        });
        if (!isStarted)
        {
            Finish(result, ended);
        }
    }

    /// <summary>Logs a failure without its message, which can hold a path or a private text.</summary>
    internal static void Log(ILogger log, string what, Exception failure) =>
        log.LogError(
            FailureText.Quiet(failure),
            "{What} failed: {Kind}",
            what,
            failure.GetType().Name
        );

    private TaskCompletionSource Begin(string? address)
    {
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _ending.Add((address, ended.Task));
        }
        return ended;
    }

    private void Finish(IDisposable content, TaskCompletionSource ended)
    {
        try
        {
            content.Dispose();
        }
        finally
        {
            Remove(ended.Task);
            ended.SetResult();
        }
    }

    private void Remove(Task ended)
    {
        lock (_gate)
        {
            _ending.RemoveAll(each => each.Ended == ended);
        }
    }
}

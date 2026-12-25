using Microsoft.Extensions.Logging;

namespace QKeyhold.Core.Concurrency;

/// <summary>
/// Owns every background task. A task that fails is logged; closing cancels all of them. Callable
/// from any thread.
/// </summary>
/// <param name="log">Receives the failure of a task.</param>
public sealed class Workers(ILogger log) : IDisposable
{
    /// <summary>The longest <see cref="CloseAsync"/> waits for the tasks to end.</summary>
    public static readonly TimeSpan CloseBound = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();
    private readonly Dictionary<long, (string Name, Task Task)> _running = [];
    private readonly CancellationTokenSource _closing = new();
    private long _nextId;
    private bool _closed;

    /// <summary>Starts a task on the thread pool.</summary>
    /// <param name="name">Names the task in the log.</param>
    /// <param name="work">The task; its token is canceled when the workers close.</param>
    /// <returns>False, with nothing started, once the workers are closed.</returns>
    public bool TryStart(string name, Func<CancellationToken, Task> work)
    {
        lock (_lock)
        {
            if (_closed)
            {
                return false;
            }
            var id = _nextId++;
            var token = _closing.Token;
            _running[id] = (name, Task.Run(() => RunAsync(id, name, work, token)));
            return true;
        }
    }

    /// <summary>Refuses new tasks, cancels the running ones and waits for them.</summary>
    /// <param name="bound">The longest wait.</param>
    /// <returns>The names of the tasks still running after the bound.</returns>
    public async Task<IReadOnlyList<string>> CloseAsync(TimeSpan bound)
    {
        Task[] tasks;
        lock (_lock)
        {
            _closed = true;
            tasks = [.. _running.Values.Select(entry => entry.Task)];
        }
        await _closing.CancelAsync().ConfigureAwait(false);
        await Task.WhenAny(Task.WhenAll(tasks), Task.Delay(bound)).ConfigureAwait(false);
        lock (_lock)
        {
            return [.. _running.Values.Select(entry => entry.Name)];
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _closing.Dispose();

    private async Task RunAsync(
        long id,
        string name,
        Func<CancellationToken, Task> work,
        CancellationToken token
    )
    {
        try
        {
            await work(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Closing.
        }
        catch (Exception e)
        {
            log.LogError(e, "Background task {Name} failed", name);
        }
        finally
        {
            lock (_lock)
            {
                _running.Remove(id);
            }
        }
    }
}

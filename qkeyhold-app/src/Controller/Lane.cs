using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;

namespace QKeyhold.App.Controller;

/// <summary>
/// Runs one kind of work at a time for a view. A new start and <see cref="End"/> end the work before: its
/// result reaches no view, and one that is disposable is cleared. Confined to the UI thread.
/// </summary>
/// <param name="work">Runs the work with the busy cursor.</param>
/// <param name="upkeep">Clears late results.</param>
/// <param name="log">Receives a failure, without its message.</param>
internal sealed class Lane(BusyWork work, Upkeep upkeep, ILogger log)
{
    private Request? _current;

    /// <summary>Starts work.</summary>
    /// <param name="name">Names the work in the log.</param>
    /// <param name="run">Runs on a worker. Its token is canceled at the end of the work.</param>
    /// <param name="done">Takes the result on the UI thread and owns it.</param>
    /// <param name="failed">Called on the UI thread in place of it, after a failure or for no result.</param>
    /// <returns>False, with nothing started, once the workers are closed.</returns>
    internal bool Start<T>(
        string name,
        Func<CancellationToken, Task<T?>> run,
        Action<T> done,
        Action failed
    )
        where T : class
    {
        End();
        var request = new Request();
        _current = request;
        var isStarted = work.StartTask(
            name,
            stop => RunAsync(name, run, request, stop),
            result =>
            {
                if (!request.TryTake())
                {
                    return;
                }
                _current = null;
                if (result is null)
                {
                    failed();
                }
                else
                {
                    done(result);
                }
            }
        );
        if (!isStarted)
        {
            request.Leave();
        }
        return isStarted;
    }

    /// <summary>Ends the work that runs. It waits for nothing.</summary>
    internal void End()
    {
        if (_current is not { } request)
        {
            return;
        }
        _current = null;
        var ended = request.End();
        upkeep.Follow(request.Left);
        if (ended is not null)
        {
            upkeep.Clear(ended);
        }
    }

    private async Task<T?> RunAsync<T>(
        string name,
        Func<CancellationToken, Task<T?>> run,
        Request request,
        CancellationToken stop
    )
        where T : class
    {
        try
        {
            using var ends = CancellationTokenSource.CreateLinkedTokenSource(stop, request.Token);
            var result = await run(ends.Token).ConfigureAwait(false);
            request.Keep(result as IDisposable);
            return result;
        }
        catch (OperationCanceledException)
        {
            // Nobody waits for a result.
            return null;
        }
        catch (ObjectDisposedException) when (request.Token.IsCancellationRequested)
        {
            // The database was cleared under the work.
            return null;
        }
        catch (Exception e)
        {
            Upkeep.Log(log, name, e);
            return null;
        }
        finally
        {
            request.Leave();
        }
    }

    /// <summary>
    /// One start. It holds a disposable result from the worker until the UI thread takes it, because that
    /// can come too late or, at the end of the program, never.
    /// </summary>
    [SuppressMessage(
        "Design",
        "CA1001:Types that own disposable fields should be disposable",
        Justification = "The pool can still run what waits for the token."
    )]
    private sealed class Request
    {
        private readonly Lock _gate = new();

        private readonly CancellationTokenSource _cancel = new();
        private readonly TaskCompletionSource _left = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        private IDisposable? _result;
        private bool _isOver;

        internal CancellationToken Token => _cancel.Token;

        /// <summary>Ends once the work is over and holds nothing any more.</summary>
        internal Task Left => _left.Task;

        /// <summary>Called on the worker at its end.</summary>
        internal void Leave() => _left.TrySetResult();

        /// <summary>Called on the worker with the result.</summary>
        internal void Keep(IDisposable? result)
        {
            lock (_gate)
            {
                if (!_isOver)
                {
                    _result = result;
                    return;
                }
            }
            result?.Dispose();
        }

        /// <summary>Gives the result to the caller, unless the request has ended.</summary>
        internal bool TryTake()
        {
            lock (_gate)
            {
                if (_isOver)
                {
                    return false;
                }
                (_isOver, _result) = (true, null);
                return true;
            }
        }

        /// <summary>Ends the request.</summary>
        /// <returns>A result nobody took, which the caller clears, or null.</returns>
        internal IDisposable? End()
        {
            IDisposable? result;
            lock (_gate)
            {
                if (_isOver)
                {
                    return null;
                }
                _isOver = true;
                (result, _result) = (_result, null);
            }
            // The token says so at once. What waits for it must not run on the UI thread.
            _ = _cancel.CancelAsync();
            return result;
        }
    }
}

namespace QKeyhold.Core.Databases;

/// <summary>
/// Lets one operation at a time work with a session. Two saves at once would both start from the same
/// version. Callable from any thread.
/// </summary>
internal sealed class SessionUse
{
    private readonly Lock _gate = new();

    /// <summary>Completed at the end of the operation that runs; null while none does.</summary>
    private TaskCompletionSource? _use;
    private bool _isClosed;

    /// <summary>Takes the session for one operation.</summary>
    /// <returns>Ends it when it is disposed.</returns>
    /// <exception cref="ObjectDisposedException">The session ended.</exception>
    /// <exception cref="InvalidOperationException">Another operation runs.</exception>
    internal IDisposable Take()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_isClosed, typeof(DatabaseSession));
            return _use is null
                ? new Usage(this, _use = new(TaskCreationOptions.RunContinuationsAsynchronously))
                : throw new InvalidOperationException("Another operation uses the session.");
        }
    }

    /// <summary>Lets no other operation start.</summary>
    internal void Close()
    {
        lock (_gate)
        {
            _isClosed = true;
        }
    }

    /// <summary>Waits for the end of the operation that runs.</summary>
    /// <param name="cancel">Ends the wait.</param>
    internal Task WaitAsync(CancellationToken cancel)
    {
        lock (_gate)
        {
            return _use?.Task.WaitAsync(cancel) ?? Task.CompletedTask;
        }
    }

    private sealed class Usage(SessionUse use, TaskCompletionSource end) : IDisposable
    {
        public void Dispose()
        {
            lock (use._gate)
            {
                use._use = null;
            }
            end.TrySetResult();
        }
    }
}

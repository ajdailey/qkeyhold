using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Databases;

/// <summary>
/// The one end of a session. The first call decides how it ends: a lock, a discard or a dispose. A later
/// lock gets the result of the first, and a dispose leaves a running end alone.
/// </summary>
/// <remarks>
/// The time limit, which clears the key, runs before anything that waits for a drive.
/// </remarks>
/// <param name="recovery">The folder for recovery files with its settings, or null.</param>
/// <param name="state">The database and its key.</param>
/// <param name="use">The operation that can run.</param>
/// <param name="files">The recovery files.</param>
/// <param name="watch">The watch of the database.</param>
/// <param name="offers">The recovery files of other sessions that this one offers.</param>
internal sealed class SessionEnd(
    RecoveryFolder? recovery,
    SessionState state,
    SessionUse use,
    SessionRecovery files,
    SessionWatch watch,
    SessionOffers offers
) : IDisposable
{
    private readonly Lock _gate = new();
    private bool _isEnded;
    private TaskCompletionSource<LockResult>? _lock;

    /// <summary>As <see cref="DatabaseSession.LockAsync"/>.</summary>
    internal async Task<LockResult> LockAsync()
    {
        TaskCompletionSource<LockResult>? earlier;
        TaskCompletionSource<LockResult> own = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        lock (_gate)
        {
            earlier = _lock;
            if (earlier is null)
            {
                Start();
                _lock = own;
            }
        }
        if (earlier is not null)
        {
            return await earlier.Task.ConfigureAwait(false);
        }
        try
        {
            own.SetResult(await RunAsync().ConfigureAwait(false));
        }
        catch (Exception e)
        {
            own.SetException(e);
        }
        return await own.Task.ConfigureAwait(false);
    }

    /// <summary>As <see cref="DatabaseSession.DiscardAsync"/>.</summary>
    internal async Task<bool> DiscardAsync()
    {
        lock (_gate)
        {
            Start();
        }
        using var limit = Limit();
        try
        {
            use.Close();
            state.Dispose();
            return await files.DiscardAsync(limit.Token).ConfigureAwait(false);
        }
        finally
        {
            Release();
        }
    }

    /// <summary>As <see cref="DatabaseSession.Dispose"/>.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_isEnded)
            {
                return;
            }
            _isEnded = true;
        }
        use.Close();
        state.Dispose();
        Release();
    }

    private void Start()
    {
        ObjectDisposedException.ThrowIf(_isEnded, typeof(DatabaseSession));
        _isEnded = true;
    }

    private async Task<LockResult> RunAsync()
    {
        using var limit = Limit();
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        // The last registration runs first. What waits for the other token can ask a drive that hangs, which
        // must not keep the key.
        using var clears = limit.Token.Register(state.Dispose);
        try
        {
            use.Close();
            state.End();
            // First what is surest. A save that ends well removes the file.
            var first = await files.WriteSurelyAsync(ends.Token).ConfigureAwait(false);
            try
            {
                await use.WaitAsync(ends.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The save goes on to its end once its content was checked, and ends here otherwise.
            }
            // The save can have changed key and version.
            var last = await files.WriteSurelyAsync(ends.Token).ConfigureAwait(false);
            state.Dispose();
            return files.Outcome(last == RecoveryResult.Ended ? first : last);
        }
        finally
        {
            state.Dispose();
            Release();
        }
    }

    private void Release()
    {
        try
        {
            watch.Dispose();
        }
        finally
        {
            files.Dispose();
            offers.Dispose();
        }
    }

    private CancellationTokenSource Limit() =>
        new(
            recovery?.Settings.LockLimit ?? RecoverySettings.DefaultLockLimit,
            recovery?.Clock ?? TimeProvider.System
        );
}

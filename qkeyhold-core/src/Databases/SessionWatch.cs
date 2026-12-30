using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Databases;

/// <summary>Finds changes of the database by other programs. Those of the session are none.</summary>
/// <param name="store">Watches and compares.</param>
/// <param name="reference">The database.</param>
/// <param name="state">Has the version the session is based on.</param>
/// <param name="operation">Waits for the end of a running operation, which can change that version.</param>
internal sealed class SessionWatch(
    IDatabaseStore store,
    DatabaseReference reference,
    SessionState state,
    Func<CancellationToken, Task> operation
) : IDisposable
{
    private readonly Lock _gate = new();
    private IDatabaseWatch? _watch;
    private bool _isDisposed;

    /// <summary>Whether the file has to be compared before the next wait.</summary>
    private bool _isDue;

    /// <summary>Whether the caller was told that the file cannot be read.</summary>
    private bool _isUnreadable;

    /// <summary>
    /// Compares the database with the versions of the session, and has the next wait start a new watch. The
    /// drive can have gone and come back since, with a folder that has the number of the old one.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The session ended.</exception>
    internal Task<VersionResult> LookAsync(CancellationToken cancel) =>
        state.UntilEndAsync(
            async ends =>
            {
                var result = await CompareAsync(ends).ConfigureAwait(false);
                if (Current() is { } watch)
                {
                    End(watch);
                }
                return result;
            },
            _ => { },
            cancel
        );

    /// <summary>Waits for news; null when there is no watch or the session ended.</summary>
    internal async Task<VersionResult?> WaitAsync(CancellationToken cancel)
    {
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(cancel, state.Ending);
        try
        {
            var result = await NextAsync(ends.Token).ConfigureAwait(false);
            // The token of both learns of the end later when the pool is busy.
            return state.Ending.IsCancellationRequested ? null : result;
        }
        catch (OperationCanceledException)
            when (state.Ending.IsCancellationRequested && !cancel.IsCancellationRequested)
        {
            // The end of the session is the usual end.
            return null;
        }
    }

    private async Task<VersionResult?> NextAsync(CancellationToken cancel)
    {
        // Whether the present watch has told something. One that is out of place before that would be made again
        // without a pause.
        var hasTold = false;
        while (Start() is { } watch)
        {
            if (!_isDue)
            {
                if (!await watch.NextAsync(cancel).ConfigureAwait(false))
                {
                    if (End(watch))
                    {
                        // It failed.
                        return null;
                    }
                    continue;
                }
                // Stays when the comparison is canceled.
                (_isDue, hasTold) = (true, true);
            }
            var result = await CompareAsync(cancel).ConfigureAwait(false);
            _isDue = false;
            if (hasTold)
            {
                Renew();
                hasTold = false;
            }
            if (IsNews(result))
            {
                return result;
            }
        }
        return null;
    }

    private async Task<VersionResult> CompareAsync(CancellationToken cancel)
    {
        while (true)
        {
            // Not during a save, which the opened file could hold up.
            await operation(cancel).ConfigureAwait(false);
            var versions = Versions();
            var result = await store.LookAsync(reference, versions, cancel).ConfigureAwait(false);
            if (result is VersionResult.Found)
            {
                return result;
            }
            // Another version can be that of a save which started meanwhile, and a file that cannot be read
            // can be one it holds.
            var end = operation(cancel);
            if (end.IsCompletedSuccessfully && versions.SequenceEqual(Versions()))
            {
                return result;
            }
            await end.ConfigureAwait(false);
        }
    }

    /// <summary>A file that cannot be read is told once, and so is that it can be read again.</summary>
    private bool IsNews(VersionResult result)
    {
        var wasUnreadable = _isUnreadable;
        _isUnreadable = result is VersionResult.Unreadable;
        return result is VersionResult.Other || _isUnreadable != wasUnreadable;
    }

    /// <summary>Ends the watch, so that the system can remove the drive.</summary>
    public void Dispose()
    {
        IDatabaseWatch? watch;
        lock (_gate)
        {
            _isDisposed = true;
            (watch, _watch) = (_watch, null);
        }
        watch?.Dispose();
    }

    /// <summary>Ends a watch that sees another folder than the path of the database leads to.</summary>
    private void Renew()
    {
        if (Current() is { } watch && !watch.IsInPlace())
        {
            End(watch);
        }
    }

    private IDatabaseWatch? Current()
    {
        lock (_gate)
        {
            return _watch;
        }
    }

    /// <returns>False when somebody else has ended it.</returns>
    private bool End(IDatabaseWatch watch)
    {
        lock (_gate)
        {
            if (_watch != watch)
            {
                return false;
            }
            _watch = null;
        }
        watch.Dispose();
        return true;
    }

    private IDatabaseWatch? Start()
    {
        lock (_gate)
        {
            if (_isDisposed || _watch is not null)
            {
                return _watch;
            }
        }
        // Without the gate: a drive that does not answer must not hold up the end of the session.
        var watch = store.Watch(reference);
        lock (_gate)
        {
            if (!_isDisposed && _watch is null)
            {
                // What changed since the unlock, before the watch.
                _isDue = true;
                return _watch = watch;
            }
        }
        watch?.Dispose();
        return null;
    }

    private DatabaseStamp[] Versions() =>
        state.Unsettled is { } open ? [open.Stamp, state.Stamp!] : [state.Stamp!];
}

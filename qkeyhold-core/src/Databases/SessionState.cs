using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Databases;

/// <summary>A version of the file as a session wrote it.</summary>
/// <param name="Stamp">Identifies it.</param>
/// <param name="Key">Its key.</param>
/// <param name="Header">Its header.</param>
/// <param name="Revision">The revision of the database it holds.</param>
/// <param name="KeyChanged">The time of the last change of the key before it.</param>
internal sealed record SessionVersion(
    DatabaseStamp Stamp,
    DerivedKey Key,
    DatabaseHeader Header,
    long Revision,
    DateTime? KeyChanged
)
{
    /// <summary>The file with this version when it is not in place, or null.</summary>
    internal DatabaseReference? Kept { get; init; }
}

/// <summary>A key that can be the valid one, with the version a file with that key is based on.</summary>
/// <param name="Key">The key.</param>
/// <param name="Stamp">The version.</param>
internal sealed record SessionTarget(DerivedKey Key, DatabaseStamp Stamp);

/// <summary>
/// The key of a version that another program wrote with a new salt, cost, password or key file, and that a
/// merge took over. The file has it until the next save.
/// </summary>
/// <param name="Key">The key.</param>
/// <param name="Changed">When its password or key file changed last.</param>
/// <param name="IsOther">Whether password and key file are others than those of the session.</param>
internal sealed record SessionFileKey(DerivedKey Key, DateTime? Changed, bool IsOther);

/// <summary>
/// The database of a session, its key and the version it is based on. <see cref="Dispose"/>,
/// <see cref="End"/>, <see cref="HasUnsavedChanges"/>, <see cref="Targets"/>, <see cref="Copy"/> and the two
/// states are callable from any thread, the rest from the one operation that runs.
/// </summary>
internal sealed class SessionState : IDisposable
{
    /// <summary>
    /// Held while version, key and time of the key change, and while the database is copied with them. A
    /// dispose does not wait for it.
    /// </summary>
    private readonly Lock _moment = new();

    /// <summary>Guards the keys, the unsettled version, what is held and the end.</summary>
    private readonly Lock _gate = new();

    // Neither is disposed: the pool can still run what waits for them.
    private readonly CancellationTokenSource _closing = new();
    private readonly CancellationTokenSource _ending = new();

    /// <summary>What operations hold that a dispose has to clear.</summary>
    private readonly List<IDisposable> _held = [];

    /// <summary>The key of the change that runs, until its save has ended.</summary>
    private DerivedKey? _next;

    /// <summary>The key of the file in place, when it is not that of the session.</summary>
    private SessionFileKey? _fileKey;

    /// <summary>The time of the last change of the key before the one that runs, or null without one.</summary>
    private KeyTime? _before;

    /// <summary>The revision of the saved version; none for a new database.</summary>
    private long _savedRevision = -1;
    private SessionVersion? _unsettled;
    private bool _isClosed;

    /// <summary>Takes over the database and the key.</summary>
    /// <param name="database">The database.</param>
    /// <param name="key">Its key.</param>
    /// <param name="stamp">The version it is based on, or null for a new one.</param>
    /// <param name="isSaved">Whether that version has the content of the database.</param>
    internal SessionState(
        IOpenDatabase database,
        DerivedKey key,
        DatabaseStamp? stamp,
        bool isSaved
    )
    {
        (Database, Key, Stamp) = (database, key, stamp);
        (Closed, Ending) = (_closing.Token, _ending.Token);
        if (isSaved)
        {
            _savedRevision = database.Revision;
        }
    }

    /// <summary>
    /// Tells the session from others. It leads to no key, as the list of held recovery files keeps it.
    /// </summary>
    internal RecoveryOwner Identity { get; } = new();

    internal IOpenDatabase Database { get; }

    /// <summary>The key of the version the session is based on.</summary>
    internal DerivedKey Key { get; private set; }

    /// <summary>That version, or null before the first save.</summary>
    internal DatabaseStamp? Stamp { get; private set; }

    /// <summary>Canceled when everything is cleared.</summary>
    internal CancellationToken Closed { get; }

    /// <summary>
    /// Canceled earlier, when the end starts. It ends everything but a write and an operation that runs.
    /// </summary>
    internal CancellationToken Ending { get; }

    internal bool IsClosed
    {
        get
        {
            lock (_gate)
            {
                return _isClosed;
            }
        }
    }

    /// <summary>The version a save left open, or null.</summary>
    internal SessionVersion? Unsettled
    {
        get
        {
            lock (_gate)
            {
                return _unsettled;
            }
        }
    }

    internal bool IsUnsettled => Unsettled is not null;

    internal bool HasUnsavedChanges =>
        IsUnsettled || Interlocked.Read(ref _savedRevision) != Database.Revision;

    /// <summary>How much operations hold, for tests.</summary>
    internal int Held
    {
        get
        {
            lock (_gate)
            {
                return _held.Count;
            }
        }
    }

    /// <summary>The key of the file in place, when it is not that of the session, else null.</summary>
    internal SessionFileKey? FileKey
    {
        get
        {
            lock (_gate)
            {
                return _fileKey;
            }
        }
    }

    /// <summary>
    /// The keys that a file with the edits needs: that of the session, that of the file in place, and that of
    /// a change which runs or whose version is not known to be in place.
    /// </summary>
    internal IReadOnlyList<SessionTarget> Targets
    {
        get
        {
            lock (_moment)
            {
                var own = new SessionTarget(Key, Stamp!);
                lock (_gate)
                {
                    List<SessionTarget> targets = [own];
                    if (_fileKey is { } file)
                    {
                        targets.Add(own with { Key = file.Key });
                    }
                    if (_next is { } next)
                    {
                        targets.Add(own with { Key = next });
                    }
                    else if (_unsettled is { } open && open.Key != Key)
                    {
                        targets.Add(new SessionTarget(open.Key, open.Stamp));
                    }
                    return targets;
                }
            }
        }
    }

    /// <summary>Copies the database as a file with one of the keys has to hold it.</summary>
    /// <param name="target">One of <see cref="Targets"/>.</param>
    /// <param name="note">As for <see cref="IOpenDatabase.Snapshot"/>.</param>
    /// <returns>The receiver disposes it. Null while an edit runs, or when the key was changed since.</returns>
    /// <exception cref="ObjectDisposedException">The session was disposed.</exception>
    internal IOpenDatabase? Copy(SessionTarget target, ReadOnlySpan<byte> note)
    {
        lock (_moment)
        {
            if (!Targets.Contains(target))
            {
                return null;
            }
            var copy = Database.Snapshot(note);
            if (copy is not null && target.Key == Key)
            {
                if (Unsettled is { } open && open.Key != Key)
                {
                    copy.KeyChanged = open.KeyChanged;
                }
                else if (_before is { } before)
                {
                    copy.KeyChanged = before.Time;
                }
            }
            else if (copy is not null && FileKey is { } file && target.Key == file.Key)
            {
                copy.KeyChanged = file.Changed;
            }
            return copy;
        }
    }

    /// <summary>
    /// Takes over the key that the next save is to have. A lock can come at any moment of that save, so
    /// <see cref="Targets"/> has the key from here on.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="time">The time of the change, or null when only the cost is another one.</param>
    /// <exception cref="ObjectDisposedException">The session was disposed; the key is cleared.</exception>
    internal void StartKeyChange(DerivedKey key, DateTime? time)
    {
        lock (_moment)
        {
            lock (_gate)
            {
                if (_isClosed)
                {
                    key.Dispose();
                    throw new ObjectDisposedException(nameof(DatabaseSession));
                }
                _next = key;
            }
            if (time is not null)
            {
                _before = new KeyTime(Database.KeyChanged);
                Database.KeyChanged = time;
            }
        }
    }

    /// <summary>
    /// Clears the new key after a save that failed, and gives the present one its time back. Without a change
    /// that runs it does nothing.
    /// </summary>
    internal void UndoKeyChange()
    {
        lock (_moment)
        {
            lock (_gate)
            {
                _next?.Dispose();
                _next = null;
            }
            if (_before is { } before)
            {
                Database.KeyChanged = before.Time;
                _before = null;
            }
        }
    }

    /// <summary>
    /// Has a dispose clear what an operation holds, which can hang in a drive for longer than the session may
    /// last.
    /// </summary>
    /// <param name="secrets">What to clear, on any thread.</param>
    /// <returns>Ends that when it is disposed, and clears nothing.</returns>
    /// <exception cref="ObjectDisposedException">The session was disposed; everything is cleared.</exception>
    internal IDisposable Hold(params IReadOnlyList<IDisposable> secrets)
    {
        lock (_gate)
        {
            if (!_isClosed)
            {
                _held.AddRange(secrets);
                return new Holding(this, secrets);
            }
        }
        foreach (var each in secrets)
        {
            each.Dispose();
        }
        throw new ObjectDisposedException(nameof(DatabaseSession));
    }

    /// <summary>Goes on from a version that is in place.</summary>
    internal void Accept(SessionVersion version)
    {
        lock (_moment)
        {
            _before = null;
            Stamp = version.Stamp;
            Database.MarkSaved(version.Header);
            Interlocked.Exchange(ref _savedRevision, version.Revision);
            lock (_gate)
            {
                (_unsettled, _next) = (null, null);
                // The file has the key of this version now.
                _fileKey?.Key.Dispose();
                _fileKey = null;
                if (version.Key != Key)
                {
                    // After a dispose both are cleared.
                    Key.Dispose();
                    Key = version.Key;
                }
            }
        }
    }

    /// <summary>Keeps a version nobody knows to be in place, with its key.</summary>
    internal void Leave(SessionVersion version)
    {
        lock (_moment)
        {
            _before = null;
            lock (_gate)
            {
                (_unsettled, _next) = (version, null);
            }
        }
    }

    /// <summary>Goes on from the version before one that is not in place.</summary>
    internal void Drop(SessionVersion version)
    {
        lock (_moment)
        {
            lock (_gate)
            {
                _unsettled = null;
            }
            if (version.Key != Key)
            {
                Database.KeyChanged = version.KeyChanged;
                version.Key.Dispose();
            }
        }
    }

    /// <summary>
    /// Goes on from a version of another program that the database holds now. A version in doubt is none any
    /// more, and its key goes.
    /// </summary>
    /// <param name="stamp">The version.</param>
    /// <param name="file">Its key, which this object owns now, or null when it is that of the session.</param>
    /// <param name="key">The version whose key the session has from here on.</param>
    internal void Rebase(DatabaseStamp stamp, SessionFileKey? file, MergeSide key)
    {
        lock (_moment)
        {
            SessionVersion? open;
            lock (_gate)
            {
                (open, _unsettled) = (_unsettled, null);
            }
            Stamp = stamp;
            if (open is not null && open.Key != Key)
            {
                if (key == MergeSide.Open)
                {
                    Database.KeyChanged = open.KeyChanged;
                }
                open.Key.Dispose();
            }
            lock (_gate)
            {
                _fileKey?.Key.Dispose();
                _fileKey = key == MergeSide.Open ? file : null;
                if (file is not null && key == MergeSide.Other)
                {
                    Key.Dispose();
                    Key = file.Key;
                }
                if (_isClosed)
                {
                    // It came after everything else was cleared.
                    file?.Key.Dispose();
                }
            }
        }
    }

    /// <summary>
    /// Runs work that gives nothing to a session which ended: neither a search nor a second session may
    /// outlive a lock.
    /// </summary>
    /// <param name="work">The work, with the token that the end cancels too.</param>
    /// <param name="undo">Clears a result that came too late.</param>
    /// <param name="cancel">Ends the work for the caller.</param>
    /// <exception cref="ObjectDisposedException">The session ended.</exception>
    internal async Task<T> UntilEndAsync<T>(
        Func<CancellationToken, Task<T>> work,
        Action<T> undo,
        CancellationToken cancel
    )
    {
        ObjectDisposedException.ThrowIf(Ending.IsCancellationRequested, typeof(DatabaseSession));
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(cancel, Ending);
        T result;
        try
        {
            result = await work(ends.Token).ConfigureAwait(false);
        }
        catch (Exception e)
            when (Ending.IsCancellationRequested
                && !cancel.IsCancellationRequested
                && e is (OperationCanceledException or ObjectDisposedException)
            )
        {
            throw new ObjectDisposedException(nameof(DatabaseSession));
        }
        if (Ending.IsCancellationRequested)
        {
            undo(result);
            throw new ObjectDisposedException(nameof(DatabaseSession));
        }
        return result;
    }

    /// <summary>Starts the end: nobody edits the database from here on.</summary>
    internal void End()
    {
        Database.Freeze();
        Identity.End();
        // The token says so at once. What waits for it can be code of the caller, which must not hold up a lock.
        _ = _ending.CancelAsync();
    }

    /// <summary>Clears the keys, what operations hold and the database.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_isClosed)
            {
                return;
            }
            _isClosed = true;
            // Before anything is cleared, or a comparison with it would find an error. The rest is as in End.
            _ = _closing.CancelAsync();
            Key.Dispose();
            _unsettled?.Key.Dispose();
            _next?.Dispose();
            _fileKey?.Key.Dispose();
            _held.ForEach(each => each.Dispose());
            _held.Clear();
        }
        Database.Dispose();
        Identity.End();
        // As in End.
        _ = _ending.CancelAsync();
    }

    /// <summary>What one operation holds.</summary>
    private sealed class Holding(SessionState state, IReadOnlyList<IDisposable> secrets)
        : IDisposable
    {
        public void Dispose()
        {
            lock (state._gate)
            {
                // Once each: another one can hold the same.
                foreach (var each in secrets)
                {
                    state._held.Remove(each);
                }
            }
        }
    }

    private sealed record KeyTime(DateTime? Time);
}

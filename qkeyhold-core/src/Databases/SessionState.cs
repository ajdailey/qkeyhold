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

/// <summary>
/// The database of a session, its key and the version it is based on. <see cref="Dispose"/>,
/// <see cref="HasUnsavedChanges"/> and the two states are callable from any thread, the rest from the one
/// operation that runs.
/// </summary>
internal sealed class SessionState : IDisposable
{
    /// <summary>Guards the key, the unsettled version and the end.</summary>
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _closing = new();

    /// <summary>The revision of the saved version; none for a new database.</summary>
    private long _savedRevision = -1;
    private SessionVersion? _unsettled;
    private bool _isClosed;

    /// <summary>Takes over the database and the key.</summary>
    /// <param name="database">The database.</param>
    /// <param name="key">Its key.</param>
    /// <param name="stamp">The version it came from, or null for a new one.</param>
    internal SessionState(IOpenDatabase database, DerivedKey key, DatabaseStamp? stamp)
    {
        (Database, Key, Stamp, Closed) = (database, key, stamp, _closing.Token);
        if (stamp is not null)
        {
            _savedRevision = database.Revision;
        }
    }

    internal IOpenDatabase Database { get; }

    /// <summary>The key of the version the session is based on.</summary>
    internal DerivedKey Key { get; private set; }

    /// <summary>That version, or null before the first save.</summary>
    internal DatabaseStamp? Stamp { get; private set; }

    /// <summary>Canceled at the end. Kept, because the source gives none after its dispose.</summary>
    internal CancellationToken Closed { get; }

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

    /// <summary>Goes on from a version that is in place.</summary>
    internal void Accept(SessionVersion version)
    {
        Stamp = version.Stamp;
        Database.MarkSaved(version.Header);
        Interlocked.Exchange(ref _savedRevision, version.Revision);
        lock (_gate)
        {
            _unsettled = null;
            if (version.Key != Key)
            {
                Key.Dispose();
                Key = version.Key;
            }
            if (_isClosed)
            {
                Key.Dispose();
            }
        }
    }

    /// <summary>Keeps a version nobody knows to be in place, with its key.</summary>
    internal void Leave(SessionVersion version)
    {
        lock (_gate)
        {
            _unsettled = version;
            if (_isClosed)
            {
                version.Key.Dispose();
            }
        }
    }

    /// <summary>Goes on from the version before one that is not in place.</summary>
    internal void Drop(SessionVersion version)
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

    /// <summary>Clears the keys and the database.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_isClosed)
            {
                return;
            }
            _isClosed = true;
            Key.Dispose();
            _unsettled?.Key.Dispose();
        }
        Database.Dispose();
        _closing.Cancel();
        _closing.Dispose();
    }
}

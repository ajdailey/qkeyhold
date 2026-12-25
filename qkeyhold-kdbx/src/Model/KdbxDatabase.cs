using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Memory;

namespace QKeyhold.Kdbx.Model;

/// <summary>An open KDBX database, with everything its file held.</summary>
public sealed class KdbxDatabase : KdbxNode, IOpenDatabase
{
    private readonly SecretPool _pool;

    /// <summary>Guards the two below.</summary>
    private readonly Lock _gate = new();

    /// <summary>Whether an operation uses the database.</summary>
    private bool _isUsed;

    /// <summary>Whether a save keeps edits out.</summary>
    private bool _isHeld;

    private long _revision;

    /// <summary>The header of the last save.</summary>
    private DatabaseHeader? _saved;

    internal KdbxDatabase(SecretPool pool) => _pool = pool;

    /// <summary>The header of the file that was opened.</summary>
    public required KdbxHeader FileHeader { get; init; }

    /// <summary>The cipher of the protected values in the file; a save takes ChaCha20.</summary>
    public required InnerCipherKind InnerCipher { get; init; }

    /// <summary>Fields of the inner header this program does not know.</summary>
    public IReadOnlyList<UnknownInnerField> UnknownInnerFields { get; init; } = [];

    /// <summary>
    /// The contents of the attachments as they were in the file, by the number
    /// <see cref="KdbxAttachment.Reference"/> names, unused ones included. A change of an entry does not
    /// change them, and a save writes those that entries refer to.
    /// </summary>
    public required IReadOnlyDictionary<int, SecretValue> Attachments { get; init; }

    /// <summary>The settings and shared data.</summary>
    public required KdbxMeta Meta { get; init; }

    /// <summary>The element that holds the root group and the deleted objects.</summary>
    public required KdbxRoot Root { get; init; }

    /// <inheritdoc/>
    public DatabaseHeader Header => _saved ?? FileHeader.Summary;

    /// <inheritdoc/>
    public required IReadOnlyList<ReadOnlyReason> ReadOnlyReasons { get; init; }

    /// <inheritdoc/>
    public long Revision => Interlocked.Read(ref _revision);

    /// <inheritdoc/>
    public DateTime? KeyChanged
    {
        get => Meta.MasterKeyChanged;
        set
        {
            Meta.MasterKeyChanged = value is { } time
                ? Clock.Seconds(new DateTimeOffset(time.ToUniversalTime()))
                : null;
            // It can be an element more than before.
            Counter.Forget();
        }
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The other is no KDBX database.</exception>
    /// <exception cref="InvalidOperationException">Another operation uses one of the two.</exception>
    public bool HasSameContent(IOpenDatabase other, CancellationToken cancel)
    {
        if (other is not KdbxDatabase database)
        {
            throw new ArgumentException("No KDBX database.", nameof(other));
        }
        using var use = Use();
        using var otherUse = database.Use();
        using var comparison = new ContentComparison(cancel);
        return comparison.AreSame(this, database);
    }

    /// <inheritdoc/>
    public DatabaseContents Contents
    {
        get
        {
            var (groups, entries) = (0, 0);
            foreach (var group in Root.Group.WithGroups())
            {
                groups++;
                entries += group.EntryList.Count;
            }
            var (versions, attachments) = (0, 0);
            foreach (var version in Root.Group.AllVersions())
            {
                versions++;
                attachments += version.AttachmentList.Count;
            }
            return new DatabaseContents(groups, entries, versions - entries, attachments);
        }
    }

    /// <summary>Whether it was disposed.</summary>
    internal bool IsClosed => _pool.IsDisposed;

    /// <summary>Keeps the values an edit adds.</summary>
    internal SecretPool Pool => _pool;

    /// <summary>Checks the edits against the limits of a save.</summary>
    internal ModelCounter Counter => field ??= new ModelCounter(this);

    /// <inheritdoc/>
    public void MarkSaved(DatabaseHeader header) => _saved = header;

    /// <summary>
    /// Clears every <see cref="SecretValue"/> of the database, on any thread and without waiting. A
    /// <see cref="SecretValue.Read"/> that is running sees its whole value; the clearing follows it.
    /// </summary>
    public void Dispose() => _pool.Dispose();

    /// <summary>
    /// Takes the database for one operation. A change during a write would give a file with parts of two
    /// states.
    /// </summary>
    /// <returns>Ends the use when it is disposed.</returns>
    /// <exception cref="InvalidOperationException">Another operation uses the database.</exception>
    internal Usage Use() => Use(isEdit: false);

    /// <summary>Takes the database for one edit, which a <see cref="Hold"/> refuses too.</summary>
    /// <returns>Ends the use when it is disposed.</returns>
    /// <exception cref="InvalidOperationException">Another operation uses the database.</exception>
    internal Usage UseForEdit() => Use(isEdit: true);

    /// <summary>Counts an edit that changed something, during its use.</summary>
    internal void NoteEdit() => Interlocked.Increment(ref _revision);

    /// <inheritdoc/>
    public IDisposable Hold()
    {
        lock (_gate)
        {
            if (_isUsed || _isHeld)
            {
                throw InUse();
            }
            _isHeld = true;
        }
        return new Holding(this);
    }

    private Usage Use(bool isEdit)
    {
        lock (_gate)
        {
            if (_isUsed || (isEdit && _isHeld))
            {
                throw InUse();
            }
            _isUsed = true;
        }
        return new Usage(this);
    }

    private static InvalidOperationException InUse() => new("Another operation uses the database.");

    /// <summary>One use of the database.</summary>
    internal readonly struct Usage(KdbxDatabase database) : IDisposable
    {
        public void Dispose()
        {
            lock (database._gate)
            {
                database._isUsed = false;
            }
        }
    }

    /// <summary>One hold. A second dispose must not end the hold of the next save.</summary>
    private sealed class Holding(KdbxDatabase database) : IDisposable
    {
        private KdbxDatabase? _database = database;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _database, null) is { } held)
            {
                lock (held._gate)
                {
                    held._isHeld = false;
                }
            }
        }
    }
}

/// <summary>The groups and the deleted objects.</summary>
public sealed class KdbxRoot : KdbxNode
{
    /// <summary>The root group.</summary>
    public required KdbxGroup Group { get; init; }

    /// <summary>What was deleted, or null when the file has no list.</summary>
    public KdbxList<KdbxDeletedObject>? DeletedObjects { get; internal set; }
}

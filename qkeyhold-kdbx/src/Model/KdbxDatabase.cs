using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Listing;
using QKeyhold.Kdbx.Memory;

namespace QKeyhold.Kdbx.Model;

/// <summary>An open KDBX database, with everything its file held.</summary>
public sealed class KdbxDatabase : KdbxNode, IOpenDatabase
{
    private readonly SecretPool _pool;

    /// <summary>The pool of a snapshot for its note, or null.</summary>
    private readonly SecretPool? _own;

    /// <summary>
    /// Guards the four below. A <see cref="Snapshot"/> holds it, so an edit waits for that and does not
    /// fail.
    /// </summary>
    private readonly Lock _gate = new();

    /// <summary>Whether an operation uses the database.</summary>
    private bool _isUsed;

    /// <summary>Whether that operation changes it.</summary>
    private bool _isEdited;

    /// <summary>Whether a save keeps edits out.</summary>
    private bool _isHeld;

    /// <summary>Whether edits are over.</summary>
    private bool _isFrozen;

    private long _revision;

    /// <summary>The header of the last save.</summary>
    private DatabaseHeader? _saved;

    private KdbxHeader _fileHeader = null!;
    private IReadOnlyList<UnknownInnerField> _unknownInnerFields = [];
    private KdbxMeta _meta = null!;
    private KdbxRoot _root = null!;

    internal KdbxDatabase(SecretPool pool) => _pool = pool;

    /// <summary>Creates a snapshot, whose dispose leaves the shared values.</summary>
    /// <param name="pool">Holds the values of the original.</param>
    /// <param name="own">Holds what the snapshot adds; this object disposes it.</param>
    /// <param name="revision">The revision of the original.</param>
    internal KdbxDatabase(SecretPool pool, SecretPool own, long revision)
        : this(pool) => (_own, _revision) = (own, revision);

    /// <summary>The header of the file that was opened.</summary>
    public required KdbxHeader FileHeader
    {
        get => _fileHeader;
        init => _fileHeader = value;
    }

    /// <summary>The cipher of the protected values in the file; a save takes ChaCha20.</summary>
    public required InnerCipherKind InnerCipher { get; init; }

    /// <summary>Fields of the inner header this program does not know.</summary>
    public IReadOnlyList<UnknownInnerField> UnknownInnerFields
    {
        get => _unknownInnerFields;
        init => _unknownInnerFields = value;
    }

    /// <summary>
    /// The contents of the attachments as they were in the file, by the number
    /// <see cref="KdbxAttachment.Reference"/> names, unused ones included. A change of an entry does not
    /// change them, and a save writes those that entries refer to.
    /// </summary>
    public required IReadOnlyDictionary<int, SecretValue> Attachments { get; init; }

    /// <summary>The settings and shared data.</summary>
    public required KdbxMeta Meta
    {
        get => _meta;
        init => _meta = value;
    }

    /// <summary>The element that holds the root group and the deleted objects.</summary>
    public required KdbxRoot Root
    {
        get => _root;
        init => _root = value;
    }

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
            lock (_gate)
            {
                Meta.MasterKeyChanged = value is { } time
                    ? Clock.Seconds(new DateTimeOffset(time.ToUniversalTime()))
                    : null;
            }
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
    public IOpenDatabase? Snapshot(ReadOnlySpan<byte> note)
    {
        lock (_gate)
        {
            // What only reads, such as the writer of a save, does not disturb it.
            return _isEdited ? null : DatabaseSnapshot.Of(this, _pool, note, DateTimeOffset.UtcNow);
        }
    }

    /// <summary>
    /// Copies the database as for <see cref="Snapshot"/>, without a note.
    /// </summary>
    /// <param name="own">Holds nothing yet; the dispose of the copy clears it and leaves the original.</param>
    /// <returns>Null while an edit runs.</returns>
    internal KdbxDatabase? Copy(SecretPool own)
    {
        lock (_gate)
        {
            return _isEdited ? null : DatabaseSnapshot.Of(this, _pool, own);
        }
    }

    /// <summary>
    /// Takes over the whole content of a merge during an edit. Nothing in here can fail, so nobody gets a
    /// part of it.
    /// </summary>
    /// <param name="merged">Has the content, with values of this database only.</param>
    internal void Take(KdbxDatabase merged)
    {
        ShareUnknown(merged);
        (_fileHeader, _unknownInnerFields) = (merged._fileHeader, merged._unknownInnerFields);
        (_meta, _root) = (merged._meta, merged._root);
    }

    /// <summary>Gives the value of each unknown inner field to a function and stores what it returns.</summary>
    internal void MapInnerFields(Func<SecretValue, SecretValue> map)
    {
        List<UnknownInnerField> mapped =
        [
            .. _unknownInnerFields.Select(field =>
                map(field.Value) is var value && ReferenceEquals(value, field.Value)
                    ? field
                    : field with
                    {
                        Value = value,
                    }
            ),
        ];
        _unknownInnerFields = mapped;
    }

    /// <inheritdoc/>
    public DatabaseList? List(CancellationToken cancel) =>
        Browse(() => ListBuilder.Build(this, cancel));

    /// <summary>
    /// Looks at the model while no edit runs; one that starts meanwhile waits. A dispose does not wait.
    /// </summary>
    /// <param name="read">What to do, for a moment only.</param>
    /// <param name="revision">The revision the caller knows, or null for any.</param>
    /// <returns>Null while an edit runs, or when the database has another revision.</returns>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    internal T? Browse<T>(Func<T> read, long? revision = null)
        where T : class
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(IsClosed, this);
            return _isEdited || (revision ?? Revision) != Revision ? null : read();
        }
    }

    /// <inheritdoc/>
    public SecretBytes? TakeNote()
    {
        using var use = UseForEdit();
        return DatabaseSnapshot.Take(this);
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
    public void Dispose() => (_own ?? _pool).Dispose();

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

    /// <inheritdoc/>
    public void Freeze()
    {
        lock (_gate)
        {
            _isFrozen = true;
        }
    }

    private Usage Use(bool isEdit)
    {
        lock (_gate)
        {
            if (_isUsed || (isEdit && (_isHeld || _isFrozen)))
            {
                throw InUse();
            }
            (_isUsed, _isEdited) = (true, isEdit);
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
                (database._isUsed, database._isEdited) = (false, false);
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

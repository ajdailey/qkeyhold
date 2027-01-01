using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.App.Tests.Databases;

/// <summary>The real reader, with something of the test at each step of a worker.</summary>
internal sealed class HookedEngine : IDatabaseReader
{
    private readonly KdbxReader _reader = Engine.Reader();

    /// <summary>Runs before a key is derived.</summary>
    internal Action<CancellationToken>? BeforeOpen { get; set; }

    /// <summary>Runs before groups and entries are listed.</summary>
    internal Action? BeforeList { get; set; }

    /// <summary>
    /// Runs before the entries are asked for: by a sort on a worker, and by each row on the thread of the test.
    /// </summary>
    internal Action? BeforeEntries { get; set; }

    /// <summary>Runs before an entry is read.</summary>
    internal Action? BeforeDescribe { get; set; }

    /// <summary>Runs once a value was read, before its receiver has it.</summary>
    internal Action? AfterField { get; set; }

    /// <summary>Runs when a lock starts to end the session.</summary>
    internal Action? BeforeEnd { get; set; }

    /// <summary>Runs before a database is cleared.</summary>
    internal Action? BeforeDispose { get; set; }

    /// <summary>Every database it has opened.</summary>
    internal List<KdbxDatabase> Opened { get; } = [];

    /// <summary>Every key.</summary>
    internal List<DerivedKey> Keys { get; } = [];

    public InspectResult Inspect(Stream file, CancellationToken cancel) =>
        _reader.Inspect(file, cancel);

    public bool IsDatabase(ReadOnlySpan<byte> file) => _reader.IsDatabase(file);

    public OpenResult Open(
        Stream file,
        DatabaseCredentials credentials,
        KeyDerivationLimits limits,
        CancellationToken cancel
    )
    {
        BeforeOpen?.Invoke(cancel);
        var result = _reader.Open(file, credentials, limits, cancel);
        if (result is not OpenResult.Opened(var database, var key))
        {
            return result;
        }
        lock (Opened)
        {
            Opened.Add((KdbxDatabase)database);
            Keys.Add(key);
        }
#pragma warning disable CA2000 // The receiver disposes it.
        return new OpenResult.Opened(new HookedDatabase(this, database), key);
#pragma warning restore CA2000
    }

    public OpenResult Open(Stream file, DerivedKey key, CancellationToken cancel) =>
        _reader.Open(file, key, cancel);

    public KeyFit Fits(Stream file, DerivedKey key, CancellationToken cancel) =>
        _reader.Fits(file, key, cancel);

    public DatabaseError? Check(
        DatabaseCredentials credentials,
        DerivedKey key,
        CancellationToken cancel
    ) => _reader.Check(credentials, key, cancel);

    /// <summary>Whether every value and key of every database is cleared.</summary>
    internal bool IsCleared
    {
        get
        {
            lock (Opened)
            {
                return Opened.TrueForAll(each => each.IsClosed && each.Pool.IsCleared)
                    && Keys.TrueForAll(IsDisposed);
            }
        }
    }

    private static bool IsDisposed(DerivedKey key)
    {
        try
        {
            _ = key.Key.Span;
            return false;
        }
        catch (ObjectDisposedException)
        {
            // As it should be.
            return true;
        }
    }

    private sealed class HookedDatabase(HookedEngine engine, IOpenDatabase database) : IOpenDatabase
    {
        public DatabaseHeader Header => database.Header;

        public long Revision => database.Revision;

        public DateTime? KeyChanged
        {
            get => database.KeyChanged;
            set => database.KeyChanged = value;
        }

        public IReadOnlyList<ReadOnlyReason> ReadOnlyReasons => database.ReadOnlyReasons;

        public DatabaseContents Contents => database.Contents;

        public void MarkSaved(DatabaseHeader header) => database.MarkSaved(header);

        public IDisposable Hold() => database.Hold();

        public void Freeze()
        {
            engine.BeforeEnd?.Invoke();
            database.Freeze();
        }

        public IOpenDatabase? Snapshot(ReadOnlySpan<byte> note) => database.Snapshot(note);

        public SecretBytes? TakeNote() => database.TakeNote();

        public DatabaseList? List(CancellationToken cancel)
        {
            engine.BeforeList?.Invoke();
            return database.List(cancel) is { } list ? new HookedList(engine, list) : null;
        }

        public bool HasSameContent(IOpenDatabase other, CancellationToken cancel) =>
            database.HasSameContent(other, cancel);

        public void Dispose()
        {
            engine.BeforeDispose?.Invoke();
            database.Dispose();
        }
    }

    private sealed class HookedList(HookedEngine engine, DatabaseList list) : DatabaseList
    {
        public override long Revision => list.Revision;

        public override IReadOnlyList<GroupItem> Groups => list.Groups;

        public override IReadOnlyList<EntryItem> Entries
        {
            get
            {
                engine.BeforeEntries?.Invoke();
                return list.Entries;
            }
        }

        public override GroupItem? Bin => list.Bin;

        public override EntryDetails? Describe(EntryItem entry, CancellationToken cancel)
        {
            engine.BeforeDescribe?.Invoke();
            return list.Describe(entry, cancel);
        }

        public override SecretText? ReadField(FieldItem field)
        {
            var value = list.ReadField(field);
            engine.AfterField?.Invoke();
            return value;
        }
    }
}

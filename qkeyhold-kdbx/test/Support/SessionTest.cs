using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Databases;
using QKeyhold.Core.IO;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;
using QKeyhold.Kdbx.Merging;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>Sessions with the engine and local files in a temporary folder.</summary>
public abstract class SessionTest : IDisposable
{
    private protected const string Other = "other-mock-password";

    private protected static KeyDerivationCost Cheap { get; } =
        new(KeyDerivationFunction.AesKdf, 1, 0, 1);

    private protected TemporaryFolder Folder { get; } = new();
    private protected HookedWriter Writer { get; } = new();

    private protected HookedReader Reader { get; } = new();

    private protected HookedMerger Merger { get; } = new();
    private protected LocalStore Store { get; }

    private protected TimerClock Clock { get; } = new();
    private protected RecoveryFolder Recovery { get; }
    private protected DatabaseServices Services { get; }

    protected SessionTest()
    {
        var os = OsTraits.Current;
        Store = new LocalStore(
            new DatabaseBackups(
                new BackupSettings(Folder.File("data"), 5, false),
                os,
                NullLogger.Instance
            ),
            os,
            NullLogger.Instance
        );
        Recovery = new RecoveryFolder(
            new RecoverySettings(RecoveryPath, TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(4)),
            os,
            NullLogger.Instance
        )
        {
            Clock = Clock,
        };
        Services = new DatabaseServices(Reader, Writer, Store)
        {
            Recovery = Recovery,
            Merger = Merger,
        };
    }

    private protected static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private protected string FilePath => Folder.File("mock.kdbx");

    private protected string RecoveryPath => Folder.File("recovery");

    private protected string KeyPath => Folder.File("mock.keyx");

    public void Dispose()
    {
        Folder.Dispose();
        GC.SuppressFinalize(this);
    }

    private protected static NewDatabase New =>
        Mock.Settings with
        {
            Header = Mock.Settings.Header with { KeyDerivation = Cheap },
        };

    private protected async Task CreateAsync(string? path = null)
    {
        using var password = new SecretText(Fixture.Password);
        Assert
            .IsType<CreateResult.Created>(await TryCreateAsync(password, null, path))
            .Session.Dispose();
    }

    private protected Task<CreateResult> TryCreateAsync(
        SecretText? password,
        SteadyFile? keyFile,
        string? path = null
    ) =>
        DatabaseSession.CreateAsync(
            Services,
            Store.Refer(path ?? FilePath, Folder.Path),
            New,
            password,
            keyFile,
            Cancel
        );

    private protected SteadyFile KeyFile() =>
        new(KeyPath, DatabaseSession.LongestKeyFile, OsTraits.Current);

    private protected async Task<DatabaseSession> OpenAsync(
        string password = Fixture.Password,
        SteadyFile? keyFile = null,
        DatabaseReference? at = null,
        DatabaseServices? services = null
    ) =>
        Assert
            .IsType<SessionResult.Opened>(await TryOpenAsync(password, keyFile, at, services))
            .Session;

    private protected async Task<SessionResult> TryOpenAsync(
        string password = Fixture.Password,
        SteadyFile? keyFile = null,
        DatabaseReference? at = null,
        DatabaseServices? services = null
    )
    {
        using var text = new SecretText(password);
        return await DatabaseSession.OpenAsync(
            services ?? Services,
            at ?? Store.Refer(FilePath, Folder.Path),
            text,
            keyFile,
            KeyDerivationLimits.Default,
            Cancel
        );
    }

    private protected async Task<DatabaseError> RefusalAsync(
        string password,
        SteadyFile? keyFile
    ) =>
        Assert
            .IsType<OpenResult.Refused>(
                Assert.IsType<SessionResult.NotOpened>(await TryOpenAsync(password, keyFile)).Result
            )
            .Error;

    private protected static void AddEntry(DatabaseSession session, string title)
    {
        var database = (KdbxDatabase)session.Database;
        Mock.Entry(Mock.Editor(database), database.Root.Group, ("Title", title, false));
    }

    private protected static string[] Titles(DatabaseSession session) =>
        [
            .. ((KdbxDatabase)session.Database).Root.Group.EntryList.Select(entry =>
                entry.FieldList.Single(field => field.Key == "Title").Value.Text()
            ),
        ];
}

/// <summary>The writer, with something of the test before and after each write.</summary>
internal sealed class HookedWriter : IDatabaseWriter
{
    private readonly KdbxWriter _writer = Engine.Writer();

    internal Action? Before { get; set; }

    internal Action? After { get; set; }

    internal Action? BeforeKey { get; set; }

    internal Action<DerivedKey>? AfterKey { get; set; }

    /// <summary>Takes the place of the file, or null.</summary>
    internal Func<Stream, Stream>? Wrap { get; set; }

    /// <summary>What a write is refused with after it wrote something, or null.</summary>
    internal WriteError? Refusal { get; set; }

    public IOpenDatabase Create(NewDatabase settings) => _writer.Create(settings);

    public DeriveResult DeriveKey(
        DatabaseCredentials credentials,
        KeyDerivationCost cost,
        CancellationToken cancel
    )
    {
        BeforeKey?.Invoke();
        var result = _writer.DeriveKey(credentials, cost, cancel);
        if (result is DeriveResult.Derived(var key))
        {
            AfterKey?.Invoke(key);
        }
        return result;
    }

    public WriteResult Write(
        IOpenDatabase database,
        Stream target,
        DerivedKey key,
        bool convertsOldVersion,
        CancellationToken cancel
    )
    {
        Before?.Invoke();
        var result = _writer.Write(
            database,
            Wrap?.Invoke(target) ?? target,
            key,
            convertsOldVersion,
            cancel
        );
        After?.Invoke();
        return Refusal is { } error ? new WriteResult.Refused(error) : result;
    }
}

/// <summary>The merger, with something of the test around each plan and in the middle of a change.</summary>
internal sealed class HookedMerger : IDatabaseMerger
{
    private readonly KdbxMerger _merger = new();

    /// <summary>Gets the other version.</summary>
    internal Action<IOpenDatabase>? Before { get; set; }

    internal Action? After { get; set; }

    internal Action? BeforeApply { get; set; }

    internal Action? BeforeAdopt { get; set; }

    public MergePlanResult Plan(
        IOpenDatabase database,
        IOpenDatabase other,
        CancellationToken cancel
    )
    {
        Before?.Invoke(other);
        var result = _merger.Plan(database, other, cancel);
        After?.Invoke();
#pragma warning disable CA2000 // The receiver disposes it.
        return result is MergePlanResult.Planned(var plan)
            ? new MergePlanResult.Planned(new HookedPlan(this, plan))
            : result;
#pragma warning restore CA2000
    }

    private sealed class HookedPlan(HookedMerger merger, IMergePlan plan) : IMergePlan
    {
        public IReadOnlyList<MergeItem> Items => plan.Items;

        public IReadOnlyList<MergeSetting> Settings => plan.Settings;

        public bool IsEmpty => plan.IsEmpty;

        public bool ChangesDatabase => plan.ChangesDatabase;

        public bool HasOtherRoot => plan.HasOtherRoot;

        public DateTime? OtherKeyChanged => plan.OtherKeyChanged;

        public MergeOutcome Apply(
            MergeSide key,
            bool isEdit,
            Action adopt,
            CancellationToken cancel
        )
        {
            merger.BeforeApply?.Invoke();
            return plan.Apply(
                key,
                isEdit,
                () =>
                {
                    merger.BeforeAdopt?.Invoke();
                    adopt();
                },
                cancel
            );
        }

        public void Dispose() => plan.Dispose();
    }
}

/// <summary>The reader, with something of the test in the place of what it opens.</summary>
internal sealed class HookedReader : IDatabaseReader
{
    private readonly KdbxReader _reader = Engine.Reader();

    /// <summary>Gives a result, or null for the real one.</summary>
    internal Func<OpenResult?>? Before { get; set; }

    /// <summary>Runs after each file it opened.</summary>
    internal Action<OpenResult.Opened>? After { get; set; }

    /// <summary>The databases it opened.</summary>
    internal int Opened { get; private set; }

    public InspectResult Inspect(Stream file, CancellationToken cancel) =>
        _reader.Inspect(file, cancel);

    public bool IsDatabase(ReadOnlySpan<byte> file) => _reader.IsDatabase(file);

    public OpenResult Open(
        Stream file,
        DatabaseCredentials credentials,
        KeyDerivationLimits limits,
        CancellationToken cancel
    ) => Count(Before?.Invoke() ?? _reader.Open(file, credentials, limits, cancel));

    public OpenResult Open(Stream file, DerivedKey key, CancellationToken cancel) =>
        Count(Before?.Invoke() ?? _reader.Open(file, key, cancel));

    /// <summary>Runs before a password is checked against a key.</summary>
    internal Action? BeforeCheck { get; set; }

    /// <summary>What a check of a password against a key fails with, or null for the real one.</summary>
    internal Func<DerivedKey, DatabaseError?>? CheckFailure { get; set; }

    public DatabaseError? Check(
        DatabaseCredentials credentials,
        DerivedKey key,
        CancellationToken cancel
    )
    {
        BeforeCheck?.Invoke();
        return CheckFailure?.Invoke(key) ?? _reader.Check(credentials, key, cancel);
    }

    /// <summary>Runs before the start of a file is looked at.</summary>
    internal Action? BeforeFits { get; set; }

    public KeyFit Fits(Stream file, DerivedKey key, CancellationToken cancel)
    {
        BeforeFits?.Invoke();
        return _reader.Fits(file, key, cancel);
    }

    private OpenResult Count(OpenResult result)
    {
        if (result is OpenResult.Opened opened)
        {
            Opened++;
            After?.Invoke(opened);
        }
        return result;
    }
}

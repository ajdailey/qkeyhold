using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Databases;
using QKeyhold.Core.IO;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;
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
    private protected LocalStore Store { get; }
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
        Services = new DatabaseServices(Reader, Writer, Store);
    }

    private protected static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private protected string FilePath => Folder.File("mock.kdbx");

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

    public IOpenDatabase Create(NewDatabase settings) => _writer.Create(settings);

    public DeriveResult DeriveKey(
        DatabaseCredentials credentials,
        KeyDerivationCost cost,
        CancellationToken cancel
    )
    {
        BeforeKey?.Invoke();
        return _writer.DeriveKey(credentials, cost, cancel);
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
        var result = _writer.Write(database, target, key, convertsOldVersion, cancel);
        After?.Invoke();
        return result;
    }
}

/// <summary>The reader, with something of the test in the place of what it opens.</summary>
internal sealed class HookedReader : IDatabaseReader
{
    private readonly KdbxReader _reader = Engine.Reader();

    /// <summary>Gives a result, or null for the real one.</summary>
    internal Func<OpenResult?>? Before { get; set; }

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

    public DatabaseError? Check(
        DatabaseCredentials credentials,
        DerivedKey key,
        CancellationToken cancel
    ) => _reader.Check(credentials, key, cancel);

    private OpenResult Count(OpenResult result)
    {
        Opened += result is OpenResult.Opened ? 1 : 0;
        return result;
    }
}

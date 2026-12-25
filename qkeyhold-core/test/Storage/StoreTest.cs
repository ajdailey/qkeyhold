using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Config;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>A store of local files with mock content in a folder of the test.</summary>
public abstract class StoreTest : IDisposable
{
    private protected const string Old = "old version";
    private protected const string New = "new version";

    /// <summary>As long as <see cref="Old"/>.</summary>
    private protected const string Theirs = "their words";

    private protected TemporaryFolder Folder { get; } = new();

    /// <summary>The folder of the database, with nothing else in it.</summary>
    private protected string Home => Folder.File("home");

    private protected string FilePath => Path.Combine(Home, "mock.kdbx");

    private protected string BackupRoot => Folder.File("data", "backups");

    /// <summary>
    /// The clock of <see cref="Store"/>, so that the test decides when a save stops trying. It moves a
    /// little with each question, or a test with a defect would never end.
    /// </summary>
    private protected ManualClock Clock { get; } = new() { Step = TimeSpan.FromMilliseconds(10) };

    /// <summary>Like <c>IsType</c>, but a failure shows the whole result.</summary>
    private protected static T Is<T>(SaveResult result)
        where T : SaveResult
    {
        Assert.True(result is T, $"{typeof(T).Name} expected, but it is {result}");
        return (T)result;
    }

    private protected static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private protected StoreTest()
    {
        Directory.CreateDirectory(Home);
        File.WriteAllText(FilePath, Old);
        // Writes that follow at once can get the same time.
        File.SetLastWriteTimeUtc(FilePath, DateTime.UtcNow.AddDays(-1));
    }

    public virtual void Dispose()
    {
        Folder.Dispose();
        GC.SuppressFinalize(this);
    }

    private protected LocalStore Store(
        OsTraits? os = null,
        int backups = 5,
        bool isPortable = false,
        int longest = LocalStore.Longest
    )
    {
        var store = StoreAt(BackupRoot, os, backups, isPortable, longest);
        store.Clock = Clock;
        return store;
    }

    private protected static LocalStore StoreAt(
        string root,
        OsTraits? os = null,
        int backups = 5,
        bool isPortable = false,
        int longest = LocalStore.Longest
    )
    {
        os ??= OsTraits.Current;
        return new LocalStore(
            new DatabaseBackups(
                // As the program does it, unless the test needs a part changed.
                backups == BackupSettings.DefaultCount
                && Path.GetFileName(root) == "backups"
                    ? BackupSettings.Default(
                        new SettingsLocation(
                            Path.GetDirectoryName(root)!,
                            isPortable ? SettingsMode.Portable : SettingsMode.User
                        )
                    )
                    : new BackupSettings(root, backups, isPortable),
                os,
                NullLogger.Instance
            ),
            os,
            NullLogger.Instance,
            longest
        );
    }

    private protected DatabaseReference Reference(LocalStore store, string? path = null) =>
        store.Refer(path ?? FilePath, Home);

    private protected async Task<DatabaseStamp> StampAsync(LocalStore store, string? path = null)
    {
        var result = await store.OpenAsync(Reference(store, path), Cancel).Bounded();
        var loaded = Assert.IsType<LoadResult.Loaded>(result);
        loaded.Content.Dispose();
        return loaded.Stamp;
    }

    /// <summary>Opens the file and saves <see cref="New"/> in its place.</summary>
    private protected async Task<SaveResult> SaveAsync(
        LocalStore store,
        string text = New,
        string? path = null
    ) =>
        await store
            .SaveAsync(
                Reference(store, path),
                new MockContent(text),
                await StampAsync(store, path),
                Cancel
            )
            .Bounded();

    /// <summary>The contents of the backups, the newest first.</summary>
    private protected string[] Backups(LocalStore store, string? path = null) =>
        [.. store.ListBackups(Reference(store, path)).Select(each => File.ReadAllText(each.Path))];

    /// <summary>The names of the files of the database's folder and all temporary ones.</summary>
    private protected string[] Left() =>
        [
            .. Directory
                .EnumerateFiles(Folder.Path, "*", SearchOption.AllDirectories)
                .Where(path =>
                    Path.GetDirectoryName(path) == Home
                    || path.EndsWith(".tmp", StringComparison.Ordinal)
                )
                .Select(path => Path.GetFileName(path))
                .Order(StringComparer.Ordinal),
        ];
}

/// <summary>A text in place of an encrypted database.</summary>
internal sealed class MockContent(string text) : IStoredContent
{
    public bool ReplacesOldFormat { get; init; }

    internal Action<Stream>? Writing { get; init; }

    internal SaveError? Error { get; init; }

    internal int Checks { get; private set; }

    public WriteError? Write(Stream target, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        target.Write(Encoding.UTF8.GetBytes(text));
        Writing?.Invoke(target);
        return null;
    }

    public async Task<SaveError?> CheckAsync(Stream written, CancellationToken cancel)
    {
        Checks++;
        using var reader = new StreamReader(written, leaveOpen: true);
        return await reader.ReadToEndAsync(cancel) == text ? Error : SaveError.Incorrect;
    }
}

using Microsoft.Extensions.Logging;
using QKeyhold.App;
using QKeyhold.App.Config;
using QKeyhold.App.Log;
using QKeyhold.App.View;
using QKeyhold.Core.Concurrency;
using QKeyhold.Core.Config;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Logging;
using QKeyhold.Core.Security;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Launcher.Tests;

/// <summary>The engine and store that the program composes.</summary>
public sealed class DatabasesTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task The_composed_parts_create_and_open_a_database()
    {
        var cancel = TestContext.Current.CancellationToken;
        var settings = _folder.File("settings");
        var recent = new RecentLog();
        var file = new LogFile(_folder.File("logs"), OsTraits.Current);
        using var logs = new LogHub(TextWriter.Null, LogLevel.Warning, recent, file);
        using var workers = new Workers(logs.CreateLogger<Workers>());

        var desk = Databases.Compose(
            // Nothing asks it before a controller gets the desk.
            null!,
            null!,
            null!,
            new AppServices(
                workers,
                new NoUi(),
                new UiActivity(),
                new SettingsLocation(settings, SettingsMode.Requested),
                new SettingsStore(settings, OsTraits.Current, logs.CreateLogger<SettingsStore>()),
                recent,
                file,
                logs,
                OsTraits.Current
            )
        );

        Assert.False(Directory.Exists(settings));
        var database = desk.Places.Refer(_folder.File("mock.kdbx"))!;
        using var password = new SecretText("mock-password");
        var content = new NewDatabase
        {
            Header = NewDatabase.DefaultHeader with
            {
                KeyDerivation = new(KeyDerivationFunction.Argon2id, 1, 64 << 10, 1),
            },
            Name = "Mock",
            RootGroupName = "Root",
            HistoryMaxItems = 10,
            HistoryMaxSize = 1000,
            HasRecycleBin = true,
        };
        Assert
            .IsType<CreateResult.Created>(
                await DatabaseSession.CreateAsync(
                    desk.Services,
                    database,
                    content,
                    password,
                    null,
                    cancel
                )
            )
            .Session.Dispose();
        using var session = Assert
            .IsType<SessionResult.Opened>(
                await DatabaseSession.OpenAsync(
                    desk.Services,
                    database,
                    password,
                    null,
                    KeyDerivationLimits.Default,
                    cancel
                )
            )
            .Session;
        Assert.Equal("Root", session.Database.List(cancel)!.Groups[0].Name);
        Assert.NotNull(desk.Services.Recovery);
        Assert.NotNull(desk.Services.Merger);
    }

    private sealed class NoUi : IUiDispatcher
    {
        public bool IsUiThread => false;

        public void Post(string name, Action task) => Assert.Fail("Nothing is posted.");
    }
}

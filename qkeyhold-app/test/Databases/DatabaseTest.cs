using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.App.Command;
using QKeyhold.App.Controller;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.App.Tests.Databases;

/// <summary>
/// The main window with fake views, the real engine and mock databases. The test is the UI thread. At the
/// end it checks that every buffer with a secret was cleared.
/// </summary>
public abstract class DatabaseTest : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly ConcurrentBag<char[]> _texts = [];

    /// <param name="timers">Rings the timers; those of the system by default.</param>
    private protected DatabaseTest(TimerClock? timers = null)
    {
        Clock = new NoonClock(timers);
        SecretText.Made.Value = _texts.Add;
        SecretCharacters.Made.Value = _texts.Add;
        var os = OsTraits.Current;
        Store = new LocalStore(
            new DatabaseBackups(
                new BackupSettings(_folder.File("backups"), 5, false),
                os,
                NullLogger.Instance
            ),
            os,
            NullLogger.Instance
        );
        Desk = new DatabaseDesk(
            View,
            new DatabaseServices(Reader, Engine.Writer(), Store),
            Store,
            Clock,
            Clipboard,
            Watch
        );
        Services = new Services();
        Start();
    }

    private protected static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private protected LocalStore Store { get; }

    private protected HookedEngine Reader { get; } = new();

    private protected NoonClock Clock { get; }

    private protected FakeClipboard Clipboard { get; } = new();

    private protected FakeWatch Watch { get; } = new();

    private protected Services Services { get; }

    private protected DatabaseDesk Desk { get; private set; }

    private protected MainController Controller { get; private set; } = null!;

    private protected FakeMainView Window { get; private set; } = new();

    private protected FakeDatabasesView View { get; private set; } = new();

    private protected FakeDatabaseView Tab => View.Selected!;

    public void Dispose()
    {
        if (!Window.IsClosed)
        {
            Window.CloseNow();
        }
        try
        {
            // It waits for every worker.
            Services.Dispose();
            Assert.True(Reader.IsCleared, "A database or a key is not cleared");
            // The hooks of the buffers were in place.
            Assert.True(!_texts.IsEmpty || Reader.Opened.Count == 0, "No buffer was seen");
            Assert.All(_texts, text => Assert.DoesNotContain(text, each => each != 0));
        }
        finally
        {
            _folder.Dispose();
        }
        GC.SuppressFinalize(this);
    }

    /// <summary>Opens a window, as a new start of the program does.</summary>
    private protected void Start()
    {
        (Window, View) = (new FakeMainView(), new FakeDatabasesView());
        Desk = Desk with { View = View };
        Controller = new MainController(Window, Services.App, Desk);
    }

    private protected string PathOf(string name) => _folder.File(name);

    /// <summary>Writes a mock database and returns its path.</summary>
    private protected string Write(string name, string inGroup = "", string inMeta = "") =>
        Write(name, MockFile.Version4(MockFile.Wrap(inGroup, inMeta)));

    private protected string Write(string name, MockFile file) => Write(name, file.Build());

    private protected string Write(string name, byte[] content)
    {
        var path = _folder.File(name);
        File.WriteAllBytes(path, content);
        return path;
    }

    /// <summary>Chooses a file, which shows the form in a tab.</summary>
    private protected void Choose(string path)
    {
        View.Choice = path;
        Window.Choose(CommandId.Open);
    }

    private protected void StartUnlock(string password = Fixture.Password)
    {
        Tab.Type(password);
        Tab.Unlock();
    }

    /// <summary>Opens a database whose password is right.</summary>
    private protected FakeDatabaseView Open(string path)
    {
        Choose(path);
        Unlock();
        return Tab;
    }

    private protected void Unlock()
    {
        StartUnlock();
        RunUntil(TabState.Open);
    }

    private protected void RunUntil(TabState state) =>
        Services.Ui.RunUntil(() => Tab.Header!.State == state);

    /// <summary>Waits until the session behind a lock has cleared everything.</summary>
    private protected Task ClearedAsync() => Wait.Until(() => Reader.IsCleared);

    /// <summary>A random identity: a database without one is for reading only.</summary>
    private protected static string Id() =>
        $"<UUID>{Convert.ToBase64String(Guid.NewGuid().ToByteArray())}</UUID>";

    private protected static string Entry(
        string title,
        string userName = "",
        string address = "",
        string more = ""
    ) =>
        $"<Entry>{Id()}{more}{Field("Title", title)}{Field("UserName", userName)}"
        + $"{Field("URL", address)}</Entry>";

    private protected static string Field(string name, string value, bool isProtected = false) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"<String><Key>{name}</Key><Value Protected=\"{isProtected}\">{value}</Value></String>"
        );

    private protected static string Group(string name, string content, string more = "") =>
        $"<Group>{Id()}{more}<Name>{name}</Name>{content}</Group>";
}

/// <summary>Noon of a day, in a time zone east of UTC.</summary>
/// <param name="timers">Measures the time and rings the timers; null for the system.</param>
internal sealed class NoonClock(TimerClock? timers) : TimeProvider
{
    private readonly TimeProvider _measured = timers ?? System;

    internal DateTimeOffset Now { get; set; } = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    /// <summary>What passed while the computer slept: the clock that measures stood still.</summary>
    internal TimeSpan Slept { get; set; }

    public override TimeZoneInfo LocalTimeZone { get; } =
        TimeZoneInfo.CreateCustomTimeZone("mock", TimeSpan.FromHours(9), "mock", "mock");

    public override long TimestampFrequency => _measured.TimestampFrequency;

    public override DateTimeOffset GetUtcNow() =>
        Now + Slept + (timers is null ? TimeSpan.Zero : TimeSpan.FromTicks(timers.GetTimestamp()));

    public override long GetTimestamp() => _measured.GetTimestamp();

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    ) => _measured.CreateTimer(callback, state, dueTime, period);
}

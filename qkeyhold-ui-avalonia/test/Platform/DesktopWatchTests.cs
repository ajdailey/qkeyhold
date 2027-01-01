using System.Collections.Concurrent;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Concurrency;
using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui.Platform;

namespace QKeyhold.Ui.Tests.Platform;

/// <summary>
/// What the systems tell. No test locks the session, sends the computer to sleep or listens on a bus of the
/// account.
/// </summary>
public sealed class DesktopWatchTests
{
    private readonly BlockingCollection<(DesktopChange Change, Action Done)> _told = [];
    private readonly ConcurrentQueue<DesktopChange> _missing = [];
    private readonly ConcurrentQueue<DesktopChange> _back = [];
    private LinuxDesktopWatch? _watch;

    [Theory]
    [InlineData(0x0218, 4, DesktopChange.Sleeps)]
    [InlineData(0x0218, 7, DesktopChange.Wakes)]
    [InlineData(0x0218, 18, DesktopChange.Wakes)]
    [InlineData(0x0218, 10, null)]
    [InlineData(0x02B1, 7, DesktopChange.Locks)]
    [InlineData(0x02B1, 2, DesktopChange.Locks)]
    [InlineData(0x02B1, 4, DesktopChange.Locks)]
    [InlineData(0x02B1, 6, DesktopChange.Locks)]
    [InlineData(0x02B1, 8, null)]
    [InlineData(0x0100, 4, null)]
    public void Messages_of_Windows(uint message, int what, DesktopChange? expected) =>
        Assert.Equal(expected, WindowsDesktopWatch.Translate(message, what));

    /// <summary>The notifications go to the observers of this process only.</summary>
    [Fact]
    public void Notifications_of_macOS()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only macOS has a workspace");
        using (new MacDesktopWatch(NullLogger.Instance).Start(Told, Missing))
        {
            foreach (var change in Enum.GetValues<DesktopChange>())
            {
                MacDesktopWatch.Post(change);
                Assert.Equal(change, Next().Change);
            }
        }
        MacDesktopWatch.Post(DesktopChange.Locks);
        // A second start proves that the post before it reached nobody.
        using (new MacDesktopWatch(NullLogger.Instance).Start(Told, Missing))
        {
            MacDesktopWatch.Post(DesktopChange.Wakes);
            Assert.Equal(DesktopChange.Wakes, Next().Change);
        }
        Assert.Empty(_missing);
    }

    [Theory]
    [InlineData("unix:path=/run/mock", "unix:path=/run/mock")]
    [InlineData("tcp:host=example.invalid,port=1", null)]
    [InlineData("tcp:host=example.invalid;unix:path=/run/mock", "unix:path=/run/mock")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_bus_on_another_computer_is_not_used(string? address, string? expected) =>
        Assert.Equal(expected, LocalBus.Of(address));

    [Fact]
    public async Task The_sleep_waits_for_the_answer_each_time()
    {
        RequireDaemon();
        await using var bus = new MockBus();
        await bus.StartAsync(hasLogind: true);
        using var workers = new Workers(NullLogger.Instance);
        using (Follow(workers, bus.Address, null))
        {
            await Wait.Until(() => bus.Delays == 1);

            for (var round = 0; round < 2; round++)
            {
                bus.Sleep(starts: true);
                var (change, done) = Next();
                Assert.Equal(DesktopChange.Sleeps, change);
                Assert.True(bus.IsHeld(round));
                done();
                await bus.ReleasedAsync(round);
                bus.Sleep(starts: false);
                Assert.Equal(DesktopChange.Wakes, Next().Change);
                await Wait.Until(() => bus.Delays == round + 2);
            }
        }
        // The end of the program gives the last one back too.
        await bus.ReleasedAsync(2);
        Assert.Empty(await workers.CloseAsync(TestSettings.Bound));
    }

    /// <summary>A program that the desktop starts as a service is in no session itself.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Logind_tells_of_the_lock_of_this_session_alone(bool hasName, bool hasProcess)
    {
        RequireDaemon();
        await using var bus = new MockBus { HasName = hasName, HasProcess = hasProcess };
        await bus.StartAsync(hasLogind: true);
        using var workers = new Workers(NullLogger.Instance);
        using var watch = Follow(workers, bus.Address, null);
        await FollowedAsync();

        // Of another session, and two that say the opposite. They come before the three behind them.
        bus.Lock("/org/freedesktop/login1/session/_32");
        bus.Change("LockedHint", false);
        bus.Change("Active", true);
        bus.Lock(MockBus.Session);
        bus.Change("LockedHint", true);
        bus.Change("Active", false);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(DesktopChange.Locks, Next().Change);
        }
        Assert.Empty(_missing);
        Assert.Empty(await workers.CloseAsync(TestSettings.Bound));
        Assert.Empty(_told);
    }

    [Fact]
    public async Task A_bus_that_ends_is_followed_again()
    {
        RequireDaemon();
        await using var bus = new MockBus();
        await bus.StartAsync(hasLogind: true);
        using var workers = new Workers(NullLogger.Instance);
        using var watch = Follow(workers, bus.Address, null);
        await FollowedAsync();

        // The session is locked while nobody listens, and no signal comes of that.
        bus.IsLocked = true;
        await bus.RestartAsync();
        await Wait.Until(() => _told.Count > 0);
        Assert.Equal(DesktopChange.Locks, Next().Change);

        // It asked once it followed the session.
        bus.Change("LockedHint", true);
        Assert.Equal(DesktopChange.Locks, Next().Change);
        Assert.Empty(_missing);
        Assert.Empty(await workers.CloseAsync(TestSettings.Bound));
    }

    /// <summary>An update of the system can take the bus away for longer than one try.</summary>
    [Fact]
    public async Task A_bus_that_is_away_for_long_is_followed_once_it_is_back()
    {
        RequireDaemon();
        await using var bus = new MockBus();
        await bus.StartAsync(hasLogind: true);
        using var workers = new Workers(NullLogger.Instance);
        var clock = new TimerClock();
        using var watch = Follow(workers, bus.Address, null, clock);
        await FollowedAsync();

        await bus.StopAsync();
        // The sleep and the session try again apart from each other.
        foreach (var seconds in new[] { 1, 1, 2, 4, 8, 16, 32, 60, 60 })
        {
            await TimersAsync(clock, seconds, seconds);
            clock.Advance(clock.UntilNext);
        }
        await TimersAsync(clock, 60, 60);
        Assert.Equal([DesktopChange.Sleeps, DesktopChange.Locks], _missing.Order());
        Assert.Empty(_back);
        Assert.Empty(_told);

        // The session was locked meanwhile, and no signal comes of that.
        bus.IsLocked = true;
        await bus.StartAsync(hasLogind: true);
        clock.Advance(clock.UntilNext);
        // Without blocking the thread, which the mock needs for its answers.
        await Wait.Until(() => _told.Count > 0);
        Assert.Equal(DesktopChange.Locks, Next().Change);
        await Wait.Until(() => _back.Count == 2);
        Assert.Equal(2, bus.Delays);
        bus.Sleep(starts: true);
        var (change, done) = Next();
        Assert.Equal(DesktopChange.Sleeps, change);
        Assert.True(bus.IsHeld(1));
        done();
        await bus.ReleasedAsync(1);
        Assert.Equal(2, _missing.Count);
        Assert.Empty(await workers.CloseAsync(TestSettings.Bound));
    }

    /// <summary>One wrong answer costs one try. The other part of logind goes on.</summary>
    [Theory]
    [InlineData("Inhibit", DesktopChange.Sleeps)]
    [InlineData("Get", DesktopChange.Locks)]
    public async Task An_answer_of_a_wrong_type_ends_one_try(string call, DesktopChange missing)
    {
        RequireDaemon();
        var isSleep = missing == DesktopChange.Sleeps;
        // Without the two questions before it, "Get" decides.
        await using var bus = new MockBus
        {
            HasName = isSleep,
            HasProcess = isSleep,
            Mistaken = call,
        };
        await bus.StartAsync(hasLogind: true);
        using var workers = new Workers(NullLogger.Instance);
        var clock = new TimerClock();
        using var watch = Follow(workers, bus.Address, null, clock);
        foreach (var seconds in new[] { 1, 2 })
        {
            await TimersAsync(clock, seconds);
            // The screen saver has to be missing too before the lock is.
            await Wait.Until(() => !_missing.IsEmpty);
            Assert.Equal([missing], _missing);
            clock.Advance(clock.UntilNext);
        }
        await TimersAsync(clock, 4);
        await AnswersAsync(!isSleep);

        bus.Mistaken = null;
        clock.Advance(clock.UntilNext);
        await Wait.Until(() => _back.Contains(missing));

        await AnswersAsync(isSleep);
        Assert.Equal([missing], _missing);
        Assert.Empty(await workers.CloseAsync(TestSettings.Bound));
        Assert.Empty(_told);

        async Task AnswersAsync(bool ofSleep)
        {
            await Wait.Until(() =>
                (ofSleep ? _watch!.Sources!.Sleep : _watch!.Sources!.Session) == true
            );
            if (ofSleep)
            {
                bus.Sleep(starts: true);
            }
            else
            {
                bus.Lock(MockBus.Session);
            }
            Assert.Equal(ofSleep ? DesktopChange.Sleeps : DesktopChange.Locks, Next().Change);
        }
    }

    /// <summary>A question with a wrong answer is like one without: the next one finds the session.</summary>
    [Theory]
    [InlineData("GetSession")]
    [InlineData("GetSessionByPID")]
    public async Task A_wrong_answer_to_one_question_leaves_the_next(string call)
    {
        RequireDaemon();
        await using var bus = new MockBus { HasName = call == "GetSession", Mistaken = call };
        await bus.StartAsync(hasLogind: true);
        using var workers = new Workers(NullLogger.Instance);
        using var watch = Follow(workers, bus.Address, null);

        await FollowedAsync();

        bus.Lock(MockBus.Session);
        Assert.Equal(DesktopChange.Locks, Next().Change);
        Assert.Empty(_missing);
        Assert.Empty(await workers.CloseAsync(TestSettings.Bound));
    }

    /// <summary>A desktop without a session and a screen saver tries on, also when it cannot connect again.</summary>
    [Fact]
    public async Task A_try_for_what_is_missing_leaves_the_other_connections()
    {
        RequireDaemon();
        await using var bus = new MockBus
        {
            HasName = false,
            HasProcess = false,
            Mistaken = "Get",
        };
        await bus.StartAsync(hasLogind: true);
        using var saver = await bus.ConnectAsync("org.example.Mock");
        using var workers = new Workers(NullLogger.Instance);
        var clock = new TimerClock();
        using var watch = Follow(workers, bus.Address, bus.Address, clock);
        await TimersAsync(clock, 1, 1);
        await Wait.Until(() => _watch!.Sources!.Sleep == true);

        bus.Close();
        foreach (var seconds in new[] { 2, 4, 8 })
        {
            clock.Advance(clock.UntilNext);
            await TimersAsync(clock, seconds, seconds);
        }

        // The connection before the tries still tells of it.
        const string name = "org.freedesktop.ScreenSaver";
        MockBus.Send(saver, "/mock", name, "ActiveChanged", true);
        Assert.Equal(DesktopChange.Locks, Next().Change);
        Assert.True(bus.IsHeld(0));
        bus.Sleep(starts: true);
        var (change, done) = Next();
        Assert.Equal(DesktopChange.Sleeps, change);
        done();
        await bus.ReleasedAsync(0);
        Assert.Equal([DesktopChange.Locks], _missing);
        Assert.Empty(await workers.CloseAsync(TestSettings.Bound));
    }

    /// <summary>A bus that takes the connection and says nothing, and a logind that answers nothing.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_never_answers_holds_up_neither_the_screen_saver_nor_the_end(bool hasBus)
    {
        RequireDaemon();
        using var folder = new TemporaryFolder();
        using var silent = new Socket(
            AddressFamily.Unix,
            SocketType.Stream,
            ProtocolType.Unspecified
        );
        silent.Bind(new UnixDomainSocketEndPoint(folder.File("silent")));
        silent.Listen();
        await using var system = new MockBus { IsSilent = true };
        await system.StartAsync(hasLogind: true);
        await using var session = new MockBus();
        await session.StartAsync(hasLogind: false);
        const string name = "org.freedesktop.ScreenSaver";
        using var saver = await session.ConnectAsync(name);
        using var workers = new Workers(NullLogger.Instance);
        using var watch = Follow(
            workers,
            hasBus ? system.Address : $"unix:path={folder.File("silent")}",
            session.Address
        );

        await Wait.Until(
            () => Task.FromResult(_told.Count > 0),
            () => "the lock of the screen saver",
            () => MockBus.Send(saver, "/mock", name, "ActiveChanged", true)
        );
        // It was told before the limit of logind, which comes now.
        Assert.Empty(_missing);
        await Wait.Until(() => !_missing.IsEmpty);

        Assert.Equal([DesktopChange.Sleeps], _missing);
        // The next try waits for an answer too.
        Assert.Empty(await workers.CloseAsync(LinuxBus.Patience / 2));
    }

    /// <summary>Any program on the bus can send a signal without what it should hold.</summary>
    [Fact]
    public async Task A_damaged_signal_ends_no_connection()
    {
        RequireDaemon();
        await using var bus = new MockBus();
        await bus.StartAsync(hasLogind: true);
        const string name = "org.freedesktop.ScreenSaver";
        using var saver = await bus.ConnectAsync(name);
        using var workers = new Workers(NullLogger.Instance);
        // A lost connection would wait for a clock that stands still.
        using var watch = Follow(workers, bus.Address, bus.Address, new TimerClock());
        await FollowedAsync();

        MockBus.Send(saver, "/mock", name, "ActiveChanged", null);
        MockBus.Send(saver, "/mock", name, "ActiveChanged", false);
        bus.SendDamaged();
        // One for each connection. What was sent before comes before.
        MockBus.Send(saver, "/mock", name, "ActiveChanged", true);
        bus.Lock(MockBus.Session);
        bus.Sleep(starts: false);

        await Wait.Until(() => _told.Count == 3);
        Assert.Empty(_missing);
        Assert.Empty(await workers.CloseAsync(TestSettings.Bound));
        Assert.Equal(
            new[] { DesktopChange.Locks, DesktopChange.Locks, DesktopChange.Wakes }.Order(),
            _told.Select(told => told.Change).Order()
        );
    }

    /// <summary>The end of the watch, which comes before that of the workers, is no failure.</summary>
    [Fact]
    public async Task The_end_of_the_watch_is_not_logged()
    {
        var recent = new RecentLog();
        using var folder = new TemporaryFolder();
        using var logs = new LogHub(
            TextWriter.Null,
            LogLevel.Warning,
            recent,
            new LogFile(folder.File("logs"), OsTraits.Current)
        );
        using var workers = new Workers(logs.CreateLogger<Workers>());

        using (Follow(workers, null, null))
        {
            await Wait.Until(() => _missing.Count == 2);
        }

        Assert.Empty(await workers.CloseAsync(TestSettings.Bound));
        Assert.Empty(recent.Snapshot());
    }

    [Theory]
    [InlineData("org.freedesktop.ScreenSaver")]
    [InlineData("org.gnome.ScreenSaver")]
    public async Task The_screen_saver_tells_of_the_lock(string name)
    {
        RequireDaemon();
        await using var bus = new MockBus();
        await bus.StartAsync(hasLogind: false);
        using var workers = new Workers(NullLogger.Instance);
        var clock = new TimerClock();
        using var watch = Follow(workers, null, bus.Address, clock);
        await Wait.Until(() => _missing.Count == 2);
        // The desktop starts it after the program.
        using var saver = await bus.ConnectAsync(name);
        await TimersAsync(clock, 1);
        clock.Advance(clock.UntilNext);
        await Wait.Until(() => !_back.IsEmpty);
        // The sleep is missing without logind, and the lock is not.
        Assert.Equal([DesktopChange.Locks], _back);

        Send(false);
        Send(true);

        Assert.Equal(DesktopChange.Locks, Next().Change);
        Assert.Empty(await workers.CloseAsync(TestSettings.Bound));
        // All connections have ended, so the value before the last one would be here.
        Assert.Empty(_told);

        void Send(bool value) => MockBus.Send(saver, "/mock", name, "ActiveChanged", value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_system_that_tells_nothing_is_reported(bool hasBus)
    {
        Assert.SkipUnless(!hasBus || MockBus.Daemon is not null, "This computer has no D-Bus");
        Assert.SkipUnless(!OperatingSystem.IsWindows(), "D-Bus is used on Linux");
        await using var bus = new MockBus();
        if (hasBus)
        {
            await bus.StartAsync(hasLogind: false);
        }
        using var workers = new Workers(NullLogger.Instance);
        // Without a daemon nothing is at the address.
        using var watch = Follow(workers, bus.Address, bus.Address);

        await Wait.Until(() => _missing.Count == 2);

        Assert.Equal([DesktopChange.Sleeps, DesktopChange.Locks], _missing.Order());
        Assert.Empty(_told);
        Assert.Empty(await workers.CloseAsync(TestSettings.Bound));
    }

    private static void RequireDaemon() =>
        Assert.SkipUnless(MockBus.Daemon is not null, "This computer has no D-Bus");

    private IDisposable Follow(
        Workers workers,
        string? system,
        string? session,
        TimeProvider? clock = null
    )
    {
        _watch = new LinuxDesktopWatch(workers, new BusAddresses(system, session, "1"), clock);
        return _watch.Start(Told, Missing);
    }

    /// <summary>Waits until exactly these timers wait. Their number alone can be right too early.</summary>
    private static Task TimersAsync(TimerClock clock, params int[] seconds) =>
        Wait.Until(() => clock.Seconds.SequenceEqual(seconds));

    private void Told(DesktopChange change, Action done) => _told.Add((change, done));

    private void Missing(DesktopChange change, string? why) =>
        (why is null ? _back : _missing).Enqueue(change);

    /// <summary>Waits until the watch follows all there is: signals before that reach nobody.</summary>
    private Task FollowedAsync() =>
        Wait.Until(() => _watch!.Sources is { Sleep: true, Session: true, Saver: not null });

    private (DesktopChange Change, Action Done) Next()
    {
        Assert.True(_told.TryTake(out var told, TestSettings.Bound), "Nothing was told");
        return told;
    }
}

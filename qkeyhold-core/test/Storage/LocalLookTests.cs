using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>
/// What only the look at an interval does. <see cref="LocalWatchTests"/> has what both kinds of watch do.
/// </summary>
public sealed class LocalLookTests : StoreTest
{
    private static readonly FileLook _first = new(true, 1, DateTime.UnixEpoch);
    private static readonly FileLook _away = new(false, null, default);

    private readonly TimerClock _clock = new();
    private volatile FileLook _now = _first;
    private int _looks;

    /// <summary>One look right away, the next one after the whole interval.</summary>
    [Fact]
    public async Task A_look_follows_every_five_seconds()
    {
        using var watch = await StartAsync();
        var next = watch.NextAsync(Cancel);
        for (var i = 2; i < 5; i++)
        {
            await Wait.Until(() => _clock.Waiting == 1);
            Assert.Equal(TimeSpan.FromSeconds(5), _clock.UntilNext);
            _clock.Advance(TimeSpan.FromSeconds(5));
            await Wait.Until(() => Volatile.Read(ref _looks) == i);
        }
        Assert.False(next.IsCompleted);
    }

    /// <summary>Gone and back are one report each, however many looks find the same.</summary>
    [Fact]
    public async Task A_drive_that_goes_and_returns_is_reported_once_each()
    {
        using var watch = await StartAsync();
        var next = watch.NextAsync(Cancel);
        foreach (var state in (FileLook[])[_away, _first])
        {
            _now = state;
            await PassAsync(next);
            Assert.True(await next.Bounded());

            next = watch.NextAsync(Cancel);
            await LookAsync(5);
            Assert.False(next.IsCompleted);
        }
    }

    /// <summary>A network drive that misses one answer is no news.</summary>
    [Fact]
    public async Task One_look_that_fails_is_not_reported()
    {
        using var watch = await StartAsync();
        var next = watch.NextAsync(Cancel);
        _now = _away;
        await LookAsync(1);
        _now = _first;
        await LookAsync(3);
        Assert.False(next.IsCompleted);

        // The marker.
        _now = _away;
        await PassAsync(next);
        Assert.True(await next.Bounded());
    }

    /// <summary>Half a second of rest ends a burst, and it is one report.</summary>
    [Fact]
    public async Task A_burst_is_reported_once_and_not_before_its_end()
    {
        using var watch = await StartAsync();
        var next = watch.NextAsync(Cancel);
        await ChangeAsync(LocalLook.Interval, 2);
        for (var size = 3; size < 7; size++)
        {
            await ChangeAsync(LocalWatch.Quiet, size);
            Assert.False(next.IsCompleted);
        }

        await PassAsync(next);

        Assert.True(await next.Bounded());
        next = watch.NextAsync(Cancel);
        await LookAsync(3);
        Assert.False(next.IsCompleted);
    }

    /// <summary>A program that writes all the time must not hide the change.</summary>
    [Fact]
    public async Task A_burst_without_an_end_is_reported()
    {
        using var watch = await StartAsync();
        var next = watch.NextAsync(Cancel);
        await ChangeAsync(LocalLook.Interval, 2);
        var steps = LocalWatch.Longest / LocalWatch.Quiet;
        for (var i = 0; i < steps; i++)
        {
            Assert.False(next.IsCompleted);
            await ChangeAsync(LocalWatch.Quiet, 3 + i);
        }

        Assert.True(await next.Bounded());
    }

    /// <summary>
    /// A drive that leaves, with real files. On Windows the move fails while anything holds the folder.
    /// </summary>
    [Fact]
    public async Task A_watched_folder_can_leave_and_return()
    {
        using var watch = new LocalLook(FilePath, _clock);
        Assert.True(await watch.NextAsync(Cancel).Bounded());
        foreach (var (from, to) in ((string, string)[])[(Home, Home + "2"), (Home + "2", Home)])
        {
            var next = watch.NextAsync(Cancel);
            Directory.Move(from, to);
            await PassAsync(next);
            Assert.True(await next.Bounded());
        }
    }

    /// <summary>What the look cannot see. The save compares the content.</summary>
    [Fact]
    public void A_change_that_keeps_date_and_size_is_missed()
    {
        var before = FileLook.At(FilePath);
        var time = File.GetLastWriteTimeUtc(FilePath);
        File.WriteAllText(FilePath, Theirs);
        Assert.NotEqual(before, FileLook.At(FilePath));
        File.SetLastWriteTimeUtc(FilePath, time);

        Assert.Equal(before, FileLook.At(FilePath));
    }

    /// <summary>Neither the caller nor the end waits for the drive.</summary>
    [Fact]
    public async Task A_look_that_hangs_holds_up_nothing()
    {
        using var answers = new ManualResetEventSlim();
        using var hangs = new ManualResetEventSlim();
        using var ended = new ManualResetEventSlim();
        var watch = new LocalLook(FilePath, _clock, () =>
        {
            Interlocked.Increment(ref _looks);
            hangs.Set();
            Assert.True(answers.Wait(TestSettings.Bound, CancellationToken.None));
            ended.Set();
            return _now;
        });
        try
        {
            for (var i = 0; i < 5; i++)
            {
                using var stop = new CancellationTokenSource();
                var next = watch.NextAsync(stop.Token);
                Assert.True(hangs.Wait(TestSettings.Bound, Cancel));
                await stop.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next.Bounded());
            }
            var last = watch.NextAsync(Cancel);

            watch.Dispose();

            Assert.False(await last.Bounded());
        }
        finally
        {
            answers.Set();
            Assert.True(ended.Wait(TestSettings.Bound, CancellationToken.None));
            watch.Dispose();
        }
    }

    /// <summary>The last caller gets the answer of the only look, however many gave up before.</summary>
    [Fact]
    public async Task No_other_look_starts_while_one_hangs()
    {
        using var answers = new ManualResetEventSlim();
        using var watch = new LocalLook(FilePath, _clock, () =>
        {
            Interlocked.Increment(ref _looks);
            Assert.True(answers.Wait(TestSettings.Bound, CancellationToken.None));
            return _now;
        });
        Task<bool> last;
        try
        {
            for (var i = 0; i < 5; i++)
            {
                using var stop = new CancellationTokenSource();
                var next = watch.NextAsync(stop.Token);
                await stop.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next.Bounded());
            }
            last = watch.NextAsync(Cancel);
        }
        finally
        {
            answers.Set();
        }

        Assert.True(await last.Bounded());
        Assert.Equal(1, Volatile.Read(ref _looks));
    }

    /// <summary>The caller that comes back gets the answer of the look it did not wait for.</summary>
    [Fact]
    public async Task A_cancel_loses_no_change()
    {
        using var watch = await StartAsync();
        using var stop = new CancellationTokenSource();
        var next = watch.NextAsync(stop.Token);
        _now = _away;
        await Wait.Until(() => _clock.Waiting == 1);
        _clock.Advance(LocalLook.Interval);
        // In the rest after the change.
        await Wait.Until(() => _clock.Waiting == 1);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next.Bounded());

        next = watch.NextAsync(Cancel);
        await PassAsync(next);

        Assert.True(await next.Bounded());
    }

    [Fact]
    public void A_look_tells_the_file_its_absence_and_the_absence_of_its_folder()
    {
        File.WriteAllText(FilePath, "12345");
        var time = File.GetLastWriteTimeUtc(FilePath);
        Assert.Equal(new FileLook(true, 5, time), FileLook.At(FilePath));
        File.Delete(FilePath);
        Assert.Equal(new FileLook(true, null, default), FileLook.At(FilePath));
        Directory.Delete(Home);
        Assert.Equal(_away, FileLook.At(FilePath));
    }

    [Fact]
    public void A_link_is_followed_anew_each_time()
    {
        var link = Folder.File("link.kdbx");
        Links.ToFile(link, FilePath);
        Assert.Equal(FileLook.At(FilePath), FileLook.At(link));
        var other = Path.Combine(Home, "other.kdbx");
        File.WriteAllText(other, "of another size");
        File.Delete(link);
        Links.ToFile(link, other);

        Assert.Equal(FileLook.At(other), FileLook.At(link));
    }

    /// <summary>A failure of the system is an answer: the watch goes on.</summary>
    [Fact]
    public void A_file_that_cannot_be_asked_for_is_away()
    {
        var (first, second) = (Folder.File("first"), Folder.File("second"));
        Links.ToFile(first, second);
        Links.ToFile(second, first);

        Assert.Equal(_away, FileLook.At(first));
    }

    /// <summary>The system decides which kind the store uses, and nothing else asks.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_store_asks_the_system_for_the_kind(bool holdsDrive)
    {
        var store = Store(new Holding(holdsDrive));

        using var watch = store.Watch(Reference(store));

        Assert.Equal(holdsDrive, watch is LocalLook);
        Assert.Equal(OperatingSystem.IsWindows(), Core.Util.Os.OsTraits.Current.WatchHoldsDrive);
    }

    /// <summary>The drive is away, and only a look can tell that it came back.</summary>
    [Fact]
    public void Where_the_system_cannot_watch_the_store_looks()
    {
        var store = Store(new Holding(holdsDrive: false));

        using var watch = store.Watch(Reference(store, Folder.File("none", "mock.kdbx")));

        Assert.IsType<LocalLook>(watch);
    }

    /// <summary>A watch that has made its first look.</summary>
    private async Task<LocalLook> StartAsync()
    {
        var watch = new LocalLook(FilePath, _clock, () =>
        {
            // Counted last: a test then changes only what the next look finds.
            var now = _now;
            Interlocked.Increment(ref _looks);
            return now;
        });
        Assert.True(await watch.NextAsync(Cancel).Bounded());
        return watch;
    }

    /// <summary>Lets the next look, due after a time, find another size.</summary>
    private async Task ChangeAsync(TimeSpan due, long size)
    {
        await Wait.Until(() => _clock.Waiting == 1);
        var before = Volatile.Read(ref _looks);
        _now = _first with { Length = size };
        _clock.Advance(due);
        await Wait.Until(() => Volatile.Read(ref _looks) > before);
    }

    /// <summary>Lets the time pass until a number of looks was made.</summary>
    private async Task LookAsync(int count)
    {
        for (var end = Volatile.Read(ref _looks) + count; Volatile.Read(ref _looks) < end; )
        {
            var before = Volatile.Read(ref _looks);
            await Wait.Until(() => _clock.Waiting > 0);
            _clock.Advance(LocalLook.Interval);
            await Wait.Until(() => Volatile.Read(ref _looks) > before);
        }
    }

    private async Task PassAsync(Task report)
    {
        while (!report.IsCompleted)
        {
            await Wait.Until(() => _clock.Waiting > 0 || report.IsCompleted);
            _clock.Advance(LocalLook.Interval);
        }
    }

    private sealed class Holding(bool holdsDrive) : PassThroughTraits
    {
        public override bool WatchHoldsDrive => holdsDrive;
    }
}

using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>
/// What a watch reports, with the time of the test: one with the events of the system, and one that looks at
/// an interval. Both run on every system.
/// </summary>
public sealed class LocalWatchTests : StoreTest
{
    private readonly TimerClock _clock = new();

    public static TheoryData<string, bool> Changes =>
        new MatrixTheoryData<string, bool>(["write", "replace", "delete", "create"], [false, true]);

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task Each_kind_of_change_is_reported(string change, bool looks)
    {
        if (change == "create")
        {
            File.Delete(FilePath);
        }
        using var watch = await StartAsync(looks);
        var next = watch.NextAsync(Cancel);
        switch (change)
        {
            case "replace":
                File.WriteAllText(Path.Combine(Home, "new"), New);
                File.Move(Path.Combine(Home, "new"), FilePath, overwrite: true);
                break;
            case "delete":
                File.Delete(FilePath);
                break;
            default:
                File.WriteAllText(FilePath, New);
                break;
        }

        await RestAsync(next);

        Assert.True(await next.Bounded());
    }

    /// <summary>The file of another database is written first, and only the marker is reported.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Another_file_in_the_folder_is_not_reported(bool looks)
    {
        using var watch = await StartAsync(looks);
        var next = watch.NextAsync(Cancel);
        File.WriteAllText(Path.Combine(Home, "other.kdbx"), New);
        using var marker = await StartAsync(looks, "marker");
        var marked = marker.NextAsync(Cancel);
        File.WriteAllText(Path.Combine(Home, "marker"), "");
        await RestAsync(marked);
        Assert.True(await marked.Bounded());

        Assert.False(next.IsCompleted);
        File.WriteAllText(FilePath, New);
        await RestAsync(next);
        Assert.True(await next.Bounded());
    }

    /// <summary>Changes within the rest are one; the rest starts again with each.</summary>
    [Fact]
    public async Task A_burst_is_reported_once_and_not_before_its_end()
    {
        using var watch = await StartAsync(looks: false);
        var next = watch.NextAsync(Cancel);
        // Longer than the rest in total, each step shorter.
        for (var i = 0; i < 5; i++)
        {
            var before = _clock.Waiting;
            File.WriteAllText(FilePath, $"part {i}");
            await Wait.Until(() => _clock.Waiting > before);
            _clock.Advance(LocalWatch.Quiet * 0.3);
            Assert.False(next.IsCompleted);
        }

        await RestAsync(next);

        Assert.True(await next.Bounded());
    }

    /// <summary>A program that writes all the time must not hide the change.</summary>
    [Fact]
    public async Task A_burst_without_an_end_is_reported()
    {
        using var watch = await StartAsync(looks: false);
        var next = watch.NextAsync(Cancel);
        for (var i = 0; !next.IsCompleted; i++)
        {
            Assert.True(i < 200, "Never reported.");
            var before = _clock.Waiting;
            File.WriteAllText(FilePath, $"part {i}");
            await Wait.Until(() => _clock.Waiting > before || next.IsCompleted);
            _clock.Advance(LocalWatch.Quiet * 0.3);
        }

        Assert.True(await next.Bounded());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_watch_that_ends_says_so(bool looks)
    {
        var watch = await StartAsync(looks);
        var next = watch.NextAsync(Cancel);

        watch.Dispose();

        Assert.False(await next.Bounded());
        Assert.False(await watch.NextAsync(Cancel).Bounded());
        // Nothing holds the folder any more; on Windows a handle would.
        Directory.Delete(Home, recursive: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cancel_ends_the_wait_only(bool looks)
    {
        using var watch = await StartAsync(looks);
        using var stop = new CancellationTokenSource();
        var next = watch.NextAsync(stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next.Bounded());

        next = watch.NextAsync(Cancel);
        File.WriteAllText(FilePath, New);
        await RestAsync(next);

        Assert.True(await next.Bounded());
    }

    /// <summary>The change was seen, and the wait ended before it was told.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_change_is_told_after_a_cancel_in_its_rest(bool looks)
    {
        using var watch = await StartAsync(looks);
        using var stop = new CancellationTokenSource();
        var next = watch.NextAsync(stop.Token);
        File.WriteAllText(FilePath, New);
        if (looks)
        {
            await Wait.Until(() => _clock.Waiting > 0);
            _clock.Advance(LocalLook.Interval);
        }
        // The rest has begun.
        await Wait.Until(() => _clock.Waiting > 0 && _clock.UntilNext <= LocalWatch.Quiet);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next.Bounded());

        next = watch.NextAsync(Cancel);
        await RestAsync(next);

        Assert.True(await next.Bounded());
    }

    [Fact]
    public async Task A_change_between_two_calls_is_told_by_the_second()
    {
        using var watch = await StartAsync(looks: false);
        using var marker = await StartAsync(looks: false, "marker");
        File.WriteAllText(FilePath, New);
        File.WriteAllText(Path.Combine(Home, "marker"), "");
        // Both watch one folder, so the first change has arrived with the second one.
        var marked = marker.NextAsync(Cancel);
        await RestAsync(marked);

        var next = watch.NextAsync(Cancel);
        await RestAsync(next);

        Assert.True(await next.Bounded());
    }

    /// <summary>The system reads a name as a pattern, in which these mean something.</summary>
    [Theory]
    [InlineData("a\\b.kdbx")]
    [InlineData("a\\*b.kdbx")]
    [InlineData("a*b?.kdbx")]
    [InlineData("[a].kdbx")]
    [InlineData("a\u00e9.kdbx")]
    public async Task Any_name_is_watched(string name)
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows() && name.AsSpan().IndexOfAny('\\', '*', '?') >= 0,
            "No name on Windows."
        );
        File.WriteAllText(Path.Combine(Home, name), Old);
        using var watch = await StartAsync(looks: false, name);
        var next = watch.NextAsync(Cancel);

        File.WriteAllText(Path.Combine(Home, name), New);
        await RestAsync(next);

        Assert.True(await next.Bounded());
    }

    /// <summary>The system tells the stored name, whatever the user typed.</summary>
    [Fact]
    public async Task A_name_in_another_form_is_watched_where_it_is_the_same_file()
    {
        File.WriteAllText(Path.Combine(Home, "a\u00e9.kdbx"), Old);
        var typed = Path.Combine(Home, "Ae\u0301.KDBX");
        Assert.SkipUnless(File.Exists(typed), "Another name on this drive.");
        using var watch = await StartAsync(looks: false, "Ae\u0301.KDBX");
        var next = watch.NextAsync(Cancel);

        File.WriteAllText(Path.Combine(Home, "a\u00e9.kdbx"), New);
        await RestAsync(next);

        Assert.True(await next.Bounded());
    }

    [Fact]
    public async Task The_file_behind_a_link_is_watched()
    {
        var link = Folder.File("link.kdbx");
        Links.ToFile(link, FilePath);
        using var watch = LocalWatch.Start(link, OsTraits.Current, NullLogger.Instance, _clock)
            ?? throw new InvalidOperationException("No watch.");
        var next = watch.NextAsync(Cancel);

        File.WriteAllText(FilePath, New);
        await RestAsync(next);

        Assert.True(await next.Bounded());
        Assert.True(watch.IsInPlace());
        File.Delete(link);
        Links.ToFile(link, Path.Combine(Home, "other"));
        Assert.False(watch.IsInPlace());
    }

    /// <summary>The system goes on to watch the folder that it was given.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_watch_knows_that_its_folder_was_replaced(bool isMoved)
    {
        // Windows does not move a folder that is watched, and uses the other kind.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The folder is held.");
        using var watch = LocalWatch.Start(FilePath, OsTraits.Current, NullLogger.Instance, _clock)
            ?? throw new InvalidOperationException("No watch.");
        Assert.True(watch.IsInPlace());
        // Kept beside, or the drive can give its number again.
        Directory.Move(Home, Folder.File("away"));
        if (!isMoved)
        {
            Assert.False(watch.IsInPlace());
        }
        Directory.CreateDirectory(Home);

        Assert.False(watch.IsInPlace());
    }

    /// <summary>macOS tells the stored form of a letter, Windows the long name behind a short one.</summary>
    [Fact]
    public async Task The_stored_name_counts_and_so_does_none()
    {
        var os = new Spelled(FilePath, Path.Combine(Home, "stored.kdbx"));
        using var watch = LocalWatch.Start(FilePath, os, NullLogger.Instance, _clock)
            ?? throw new InvalidOperationException("No watch.");
        var next = watch.NextAsync(Cancel);
        File.WriteAllText(Path.Combine(Home, "stored.kdbx"), New);
        await RestAsync(next);
        Assert.True(await next.Bounded());

        // The system can leave the name out.
        next = watch.NextAsync(Cancel);
        watch.Mark([null]);
        await RestAsync(next);
        Assert.True(await next.Bounded());
    }

    /// <summary>Lost events can have been changes; after any other failure nothing comes any more.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Lost_events_count_as_a_change_and_a_failure_as_the_end(bool isOverflow)
    {
        using var watch = LocalWatch.Start(FilePath, OsTraits.Current, NullLogger.Instance, _clock)
            ?? throw new InvalidOperationException("No watch.");
        var next = watch.NextAsync(Cancel);

        watch.Fail(isOverflow ? new InternalBufferOverflowException() : new IOException("mock"));
        await RestAsync(next);

        Assert.Equal(isOverflow, await next.Bounded());
    }

    /// <summary>The system has a limit for watches.</summary>
    [Fact]
    public void A_watch_that_does_not_start_is_released()
    {
        var isReleased = false;

        Assert.Null(
            LocalWatch.Start(FilePath, OsTraits.Current, NullLogger.Instance, _clock, watcher =>
            {
                watcher.Disposed += (_, _) => isReleased = true;
                throw new IOException("mock");
            })
        );

        Assert.True(isReleased);
    }

    [Fact]
    public void Without_the_folder_there_is_no_watch() =>
        Assert.Null(
            LocalWatch.Start(
                Folder.File("none", "mock.kdbx"),
                OsTraits.Current,
                NullLogger.Instance,
                _clock
            )
        );

    private async Task<IDatabaseWatch> StartAsync(bool looks, string name = "mock.kdbx")
    {
        var path = Path.Combine(Home, name);
        if (!looks)
        {
            return LocalWatch.Start(path, OsTraits.Current, NullLogger.Instance, _clock)
                ?? throw new InvalidOperationException("No watch.");
        }
        var watch = new LocalLook(path, _clock);
        // Its first report is that it has begun.
        Assert.True(await watch.NextAsync(Cancel).Bounded());
        return watch;
    }

    /// <summary>Waits for the events of the system and lets the rest pass until the report.</summary>
    private async Task RestAsync(Task report)
    {
        while (!report.IsCompleted)
        {
            await Wait.Until(() => _clock.Waiting > 0 || report.IsCompleted);
            _clock.Advance(LocalWatch.Quiet);
        }
    }

    /// <summary>A drive that has stored another spelling of a name.</summary>
    private sealed class Spelled(string given, string stored) : PassThroughTraits
    {
        protected override string? RealName(string path) =>
            path == given ? stored : base.RealName(path);
    }
}

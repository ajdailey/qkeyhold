using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>Changes of the database while it is open: those of others are told, its own are not.</summary>
public sealed class SessionWatchTests : RecoveryTest
{
    private static readonly VersionResult.Other _changed = new(false);

    /// <summary>The reports come from the store of the test, the comparison is real.</summary>
    [Fact]
    public async Task Own_saves_are_not_told_and_the_change_of_another_session_is()
    {
        await CreateAsync();
        var store = new WatchedStore(Store);
        using var session = await OpenAsync(services: Services with { Store = store });
        var change = session.WaitForChangeAsync(Cancel);
        await Wait.Until(() => store.Watches[0].Waits == 1);
        AddEntry(session, "own");
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
        store.Watches[0].Report();
        await Wait.Until(() => store.Watches[0].Waits == 2);
        Assert.False(change.IsCompleted);

        await ChangeAsync("other");
        store.Watches[0].Report();

        Assert.Equal(_changed, await change.Bounded());
        Assert.Equal(_changed, await session.LookAsync(Cancel));
        Assert.Single(store.Watches);
    }

    /// <summary>The file is new already and the session does not know it yet.</summary>
    [Fact]
    public async Task A_look_during_the_own_save_waits_for_its_end()
    {
        await CreateAsync();
        var store = new WatchedStore(Store);
        using var session = await OpenAsync(services: Services with { Store = store });
        AddEntry(session, "own");
        Task<VersionResult>? look = null;
        store.BeforeLook = () =>
        {
            store.BeforeLook = null;
            // The save starts after the look found no operation, and is in place when the look reads.
            store.HoldSave = new TaskCompletionSource();
            store.Save = session.SaveAsync(false, Cancel);
            return store.IsSaved.Task;
        };

        look = session.LookAsync(Cancel);
        await store.Looked.Task.Bounded();
        Assert.False(look.IsCompleted);
        store.HoldSave!.SetResult();

        Assert.IsType<SaveResult.Saved>(await store.Save!.Bounded());
        Assert.IsType<VersionResult.Found>(await look.Bounded());
    }

    /// <summary>The look compares with the version before the save, which is over when it returns.</summary>
    [Fact]
    public async Task An_own_save_that_ends_during_the_look_is_not_told()
    {
        await CreateAsync();
        var store = new WatchedStore(Store);
        using var session = await OpenAsync(services: Services with { Store = store });
        AddEntry(session, "own");
        store.BeforeLook = async () =>
        {
            store.BeforeLook = null;
            Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
        };

        Assert.IsType<VersionResult.Found>(await session.LookAsync(Cancel).Bounded());
        Assert.True(store.Looked.Task.IsCompleted);
    }

    /// <summary>Between the unlock and the first watch nobody would report it.</summary>
    [Fact]
    public async Task A_change_before_the_watch_is_told()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        await ChangeAsync("other");

        Assert.Equal(_changed, await session.WaitForChangeAsync(Cancel).Bounded());
    }

    /// <summary>The look at a time of the caller still finds the change.</summary>
    [Fact]
    public async Task Without_a_watch_the_wait_ends_and_a_look_serves()
    {
        await CreateAsync();
        var store = new WatchedStore(Store) { IsSupported = false };
        using var session = await OpenAsync(services: Services with { Store = store });

        Assert.Null(await session.WaitForChangeAsync(Cancel).Bounded());
        Assert.IsType<VersionResult.Found>(await session.LookAsync(Cancel));
        File.Delete(FilePath);

        Assert.Equal(new VersionResult.Other(true), await session.LookAsync(Cancel));
    }

    [Fact]
    public async Task A_watch_that_failed_is_started_again_by_the_next_wait()
    {
        await CreateAsync();
        var store = new WatchedStore(Store);
        using var session = await OpenAsync(services: Services with { Store = store });
        var wait = session.WaitForChangeAsync(Cancel);
        await Wait.Until(() => store.Watches.Count == 1 && store.Watches[0].Waits == 1);
        store.Watches[0].Dispose();
        Assert.Null(await wait.Bounded());

        wait = session.WaitForChangeAsync(Cancel);
        await Wait.Until(() => store.Watches.Count == 2 && store.Watches[1].Waits == 1);
        await ChangeAsync("other");
        store.Watches[1].Report();

        Assert.Equal(_changed, await wait.Bounded());
    }

    /// <summary>The user can remove the drive after a lock.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_end_of_the_session_ends_the_watch(bool isLock)
    {
        await CreateAsync();
        var store = new WatchedStore(Store);
        var session = await OpenAsync(services: Services with { Store = store });
        var wait = session.WaitForChangeAsync(Cancel);
        await Wait.Until(() => store.Watches.Count == 1 && store.Watches[0].Waits == 1);

        if (isLock)
        {
            await session.LockAsync();
        }
        session.Dispose();

        Assert.Null(await wait.Bounded());
        Assert.True(store.Watches[0].IsDisposed);
        Assert.Null(await session.WaitForChangeAsync(Cancel).Bounded());
        Assert.Single(store.Watches);
    }

    /// <summary>However often the watch reports the same.</summary>
    [Fact]
    public async Task A_drive_that_goes_and_returns_is_told_once_each()
    {
        await CreateAsync();
        var store = new WatchedStore(Store);
        using var session = await OpenAsync(services: Services with { Store = store });
        foreach (var isAway in (bool[])[true, false])
        {
            store.IsAway = isAway;
            var news = session.WaitForChangeAsync(Cancel);
            await Wait.Until(() => store.Watches.Count == 1 || news.IsCompleted);
            store.Watches[0].Report();
            Assert.Equal(isAway, await news.Bounded() is VersionResult.Unreadable);

            var waits = store.Watches[0].Waits;
            using var stop = new CancellationTokenSource();
            news = session.WaitForChangeAsync(stop.Token);
            store.Watches[0].Report();
            store.Watches[0].Report();
            await Wait.Until(() => store.Watches[0].Waits >= waits + 3);
            Assert.False(news.IsCompleted);
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => news.Bounded());
        }
    }

    /// <summary>The watch has reported it already and will not again.</summary>
    [Fact]
    public async Task A_change_whose_comparison_was_canceled_is_told_by_the_next_wait()
    {
        await CreateAsync();
        var store = new WatchedStore(Store);
        using var session = await OpenAsync(services: Services with { Store = store });
        using var stop = new CancellationTokenSource();
        var wait = session.WaitForChangeAsync(stop.Token);
        await Wait.Until(() => store.Watches.Count == 1 && store.Watches[0].Waits == 1);
        await ChangeAsync("other");
        store.BeforeLook = stop.CancelAsync;
        store.Watches[0].Report();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait.Bounded());
        store.BeforeLook = null;

        Assert.Equal(_changed, await session.WaitForChangeAsync(Cancel).Bounded());
    }

    /// <summary>A stick was pulled and put back: the watch sees a folder that is no more.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_watch_that_sees_another_folder_is_started_again(bool byCaller)
    {
        await CreateAsync();
        var store = new WatchedStore(Store);
        using var session = await OpenAsync(services: Services with { Store = store });
        var wait = session.WaitForChangeAsync(Cancel);
        await Wait.Until(() => store.Watches.Count == 1 && store.Watches[0].Waits == 1);
        store.Watches[0].IsGone = true;

        if (byCaller)
        {
            Assert.IsType<VersionResult.Found>(await session.LookAsync(Cancel));
        }
        else
        {
            store.Watches[0].Report();
        }

        await Wait.Until(() => store.Watches.Count == 2 && store.Watches[1].Waits == 1);
        Assert.True(store.Watches[0].IsDisposed);
        await ChangeAsync("other");
        store.Watches[1].Report();
        Assert.Equal(_changed, await wait.Bounded());
    }

    /// <summary>The folder can have the number of the old one, and the watch of the system is gone.</summary>
    [Fact]
    public async Task Each_look_of_the_caller_starts_a_new_watch()
    {
        await CreateAsync();
        var store = new WatchedStore(Store);
        using var session = await OpenAsync(services: Services with { Store = store });
        var wait = session.WaitForChangeAsync(Cancel);
        await Wait.Until(() => store.Watches.Count == 1 && store.Watches[0].Waits == 1);

        Assert.IsType<VersionResult.Found>(await session.LookAsync(Cancel));

        await Wait.Until(() => store.Watches.Count == 2 && store.Watches[1].Waits == 1);
        Assert.True(store.Watches[0].IsDisposed);
        Assert.False(wait.IsCompleted);
        await ChangeAsync("other");
        store.Watches[1].Report();
        Assert.Equal(_changed, await wait.Bounded());
    }

    /// <summary>On a drive whose folders have another number each time, it would run without a pause.</summary>
    [Fact]
    public async Task A_new_watch_is_not_replaced_before_it_told_something()
    {
        await CreateAsync();
        var store = new WatchedStore(Store) { AreGone = true };
        using var session = await OpenAsync(services: Services with { Store = store });
        var wait = session.WaitForChangeAsync(Cancel);
        await Wait.Until(() => store.Watches.Count == 1 && store.Watches[0].Waits == 1);

        store.Watches[0].Report();

        await Wait.Until(() => store.Watches.Count == 2 && store.Watches[1].Waits == 1);
        Assert.False(wait.IsCompleted);
        Assert.Equal(2, store.Watches.Count);
    }

    /// <summary>The same with the folder and the watch of the system.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task After_its_folder_came_back_a_change_is_told(bool hasOldNumber)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Nothing watches the folder there.");
        var home = Folder.File("home");
        Directory.CreateDirectory(home);
        var path = Path.Combine(home, "mock.kdbx");
        await CreateAsync(path);
        var place = Store.Refer(path, Folder.Path);
        using var session = await OpenAsync(
            at: place,
            services: hasOldNumber ? With(new OneNumber()) : null
        );
        var wait = session.WaitForChangeAsync(Cancel);
        Directory.Move(home, Folder.File("away"));
        Directory.CreateDirectory(home);
        File.Copy(Folder.File("away", "mock.kdbx"), path);
        Assert.IsType<VersionResult.Found>(await session.LookAsync(Cancel));

        using (var other = await OpenAsync(at: place))
        {
            AddEntry(other, "other");
            Assert.IsType<SaveResult.Saved>(await other.SaveAsync(false, Cancel));
        }

        VersionResult? news = null;
        while (news is not VersionResult.Other)
        {
            // On the way it can also tell that the folder was away.
            news = await wait.Bounded();
            wait = session.WaitForChangeAsync(Cancel);
        }
        Assert.Equal(_changed, news);
    }

    /// <summary>The file has the version whose save ended without a word; nobody else wrote it.</summary>
    [Fact]
    public async Task The_version_of_an_open_save_is_an_own_one()
    {
        await CreateAsync();
        var store = new WatchedStore(Store) { ForgetsSaves = true };
        using var session = await OpenAsync(services: Services with { Store = store });
        AddEntry(session, "own");
        Assert.IsType<SaveResult.Unknown>(await session.SaveAsync(false, Cancel));

        Assert.IsType<VersionResult.Found>(await session.LookAsync(Cancel));
        await ChangeAsync("other");
        Assert.Equal(_changed, await session.LookAsync(Cancel));
    }

    /// <summary>The whole way with the watch of the system.</summary>
    [Fact]
    public async Task The_system_reports_a_save_of_another_session()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        var change = session.WaitForChangeAsync(Cancel);
        // A change before the watch is told as well, so nothing is missed either way.
        await ChangeAsync("other");

        Assert.Equal(_changed, await change.Bounded());
    }

    private async Task ChangeAsync(string title)
    {
        using var other = await OpenAsync();
        AddEntry(other, title);
        Assert.IsType<SaveResult.Saved>(await other.SaveAsync(false, Cancel));
    }

    /// <summary>Each folder has the number of the one before, as the root of a stick has.</summary>
    private sealed class OneNumber : PassThroughTraits
    {
        public override string? FolderId(string folder) => Directory.Exists(folder) ? "1:2" : null;
    }

    private sealed class WatchedStore(IDatabaseStore store) : PassThroughStore(store)
    {
        internal List<MockWatch> Watches { get; } = [];
        internal bool IsSupported { get; init; } = true;
        internal bool IsAway { get; set; }

        /// <summary>Whether each watch sees another folder than that of the database.</summary>
        internal bool AreGone { get; init; }

        /// <summary>Whether the ending of a save is not known.</summary>
        internal bool ForgetsSaves { get; init; }
        internal Func<Task>? BeforeLook { get; set; }
        internal TaskCompletionSource? HoldSave { get; set; }
        internal TaskCompletionSource IsSaved { get; } = New();
        internal TaskCompletionSource Looked { get; } = New();
        internal Task<SaveResult>? Save { get; set; }

        public override IDatabaseWatch? Watch(DatabaseReference database)
        {
            if (!IsSupported)
            {
                return null;
            }
            Watches.Add(new MockWatch { IsGone = AreGone });
            return Watches[^1];
        }

        public override async Task<VersionResult> LookAsync(
            DatabaseReference database,
            IReadOnlyList<DatabaseStamp> versions,
            CancellationToken cancel
        )
        {
            if (IsAway)
            {
                return new VersionResult.Unreadable();
            }
            var before = BeforeLook?.Invoke();
            if (before is null)
            {
                return await base.LookAsync(database, versions, cancel);
            }
            await before;
            var result = await base.LookAsync(database, versions, cancel);
            Looked.SetResult();
            return result;
        }

        public override async Task<SaveResult> SaveAsync(
            DatabaseReference database,
            IStoredContent content,
            DatabaseStamp? basedOn,
            CancellationToken cancel
        )
        {
            var result = await base.SaveAsync(database, content, basedOn, cancel);
            if (HoldSave is { } hold)
            {
                IsSaved.SetResult();
                await hold.Task;
            }
            return ForgetsSaves
                ? new SaveResult.Unknown(((SaveResult.Saved)result).Stamp, null)
                : result;
        }

        private static TaskCompletionSource New() =>
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class MockWatch : IDatabaseWatch
    {
        /// <summary>Whether it still sees the folder of the database.</summary>
        internal bool IsGone { get; set; }

        public bool IsInPlace() => !IsGone;

        private readonly SemaphoreSlim _reports = new(0);
        private int _waits;

        internal int Waits => Volatile.Read(ref _waits);
        internal bool IsDisposed { get; private set; }

        internal void Report() => _reports.Release();

        public async Task<bool> NextAsync(CancellationToken cancel)
        {
            Interlocked.Increment(ref _waits);
            await _reports.WaitAsync(cancel);
            return !IsDisposed;
        }

        public void Dispose()
        {
            IsDisposed = true;
            _reports.Release();
        }
    }
}

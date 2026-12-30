using QKeyhold.Core.Databases;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// The end of a session with code of the caller, or a drive, that does not go on. The key is cleared and the
/// recovery file is written all the same.
/// </summary>
public sealed class SessionCallerTests : RecoveryTest
{
    /// <summary>What follows an await of the caller can ask a drive that hangs.</summary>
    [Theory]
    [InlineData("wait", true)]
    [InlineData("wait", false)]
    [InlineData("loop", true)]
    [InlineData("loop", false)]
    public async Task What_the_caller_does_next_does_not_hold_up_the_end(string what, bool isLock)
    {
        await CreateAsync();
        var session = await OpenAsync(
            services: Services with
            {
                Store = new LookingStore(Store, FilePath, Clock),
            }
        );
        AddEntry(session, "one");
        var key = session.State.Key;
        using var goesOn = new ManualResetEventSlim();
#pragma warning disable CA2025 // Awaited below.
        var caller = Task.Run(() => CallAsync(session, what, goesOn), Cancel);
        await Wait.Until(() => Clock.Waiting == 1);

        if (isLock)
        {
            var locked = Task.Run(session.LockAsync, Cancel);
            Assert.Equal(new LockResult.Kept(), await locked.Bounded());
        }
        else
        {
            await Task.Run(session.Dispose, Cancel).Bounded();
        }
#pragma warning restore CA2025

        Assert.True(IsCleared(key));
        Assert.Equal(isLock ? 1 : 0, Files().Length);
        goesOn.Set();
        await caller.Bounded();
    }

    /// <summary>What waits for the end of the work with the content can lead to code of the caller too.</summary>
    [Fact]
    public async Task What_waits_for_the_end_does_not_hold_up_a_dispose()
    {
        await CreateAsync();
        var session = await OpenAsync();
        var key = session.State.Key;
        using var goesOn = new ManualResetEventSlim();
        using var hasGoneOn = new ManualResetEventSlim();
        using var waits = session.State.Closed.Register(() =>
        {
            // Longer than the test waits for the dispose.
            goesOn.Wait(2 * TestSettings.Bound);
            hasGoneOn.Set();
        });

        await Task.Run(session.Dispose, Cancel).Bounded();

        Assert.True(IsCleared(key));
        Assert.False(hasGoneOn.IsSet);
        goesOn.Set();
        Assert.True(hasGoneOn.Wait(TestSettings.Bound, Cancel));
    }

    /// <summary>
    /// The user closed the session, so a warning of a failed write would be wrong. The token of the loop
    /// learns of the end only when the pool gets to it.
    /// </summary>
    [Theory]
    [InlineData("dispose")]
    [InlineData("discard")]
    [InlineData("lock")]
    public async Task The_loop_reports_nothing_after_the_end_while_the_pool_is_busy(string end)
    {
        await CreateAsync();
        var session = await OpenAsync();
        AddEntry(session, "one");
        List<RecoveryResult> reports = [];
        var loop = session.RunRecoveryAsync(reports.Add, Cancel);
        using var goesOn = new ManualResetEventSlim();
        using var late = HoldBack(session, goesOn);
        Task? ended = null;
        Writer.Before = () =>
        {
            Writer.Before = null;
            if (end == "dispose")
            {
                session.Dispose();
            }
            else
            {
                ended = end == "lock" ? session.LockAsync() : session.DiscardAsync();
            }
        };
        await Wait.Until(() => Clock.Waiting == 1);

        Clock.Advance(TimeSpan.FromMinutes(1));

        await loop.Bounded();
        Assert.Empty(reports);
        goesOn.Set();
        while (ended?.IsCompleted == false)
        {
            Clock.RingUpTo(TimeSpan.FromMilliseconds(100));
            await Task.Yield();
        }
        await (ended ?? Task.CompletedTask);
    }

    /// <summary>The same for a change of the database that was just being compared.</summary>
    [Fact]
    public async Task A_change_found_after_the_end_is_not_told_while_the_pool_is_busy()
    {
        await CreateAsync();
        using var goesOn = new ManualResetEventSlim();
        CancellationTokenRegistration late = default;
        DatabaseSession? session = null;
        var store = new EndingStore(Store, () =>
        {
            late = HoldBack(session!, goesOn);
            session!.Dispose();
        });
        session = await OpenAsync(services: Services with { Store = store });
        File.Delete(FilePath);

        Assert.Null(await session.WaitForChangeAsync(Cancel).Bounded());

        Assert.True(store.HasEnded);
        goesOn.Set();
        await late.DisposeAsync();
    }

    /// <summary>
    /// Holds back everything that waited for the end before this call: the last registration runs first, and
    /// all of them on one thread.
    /// </summary>
    private static CancellationTokenRegistration HoldBack(
        DatabaseSession session,
        ManualResetEventSlim goesOn
    ) => session.State.Ending.Register(() => goesOn.Wait(2 * TestSettings.Bound));

    /// <summary>The save hangs, and the folder of the recovery files hangs when the limit rings.</summary>
    [Fact]
    public async Task The_limit_clears_the_key_before_it_asks_the_drive()
    {
        await CreateAsync();
        var os = new HookedTraits();
        using var goesOn = new ManualResetEventSlim();
        using var inside = new ManualResetEventSlim();
        var services = With(os);
        var store = new LateStore(services.Store);
        var session = await OpenAsync(services: services with { Store = store });
        AddEntry(session, "one");
        var key = session.State.Key;
        using var isSaved = new ManualResetEventSlim();
        store.AfterSave = () =>
        {
            isSaved.Set();
            Hang();
        };
        var saved = Task.Run(() => session.SaveAsync(false, Cancel), Cancel);
        Assert.True(isSaved.Wait(TestSettings.Bound, Cancel));
        var locked = Task.Run(session.LockAsync, Cancel);
        // The first write of the lock is over, and it waits for the save.
        await Wait.Until(() =>
            Files().Length == 1 && session.WriteRecovery(Cancel) == RecoveryResult.NotNeeded
        );
        os.BeforeFileId = path =>
        {
            if (path.StartsWith(RecoveryPath, StringComparison.Ordinal))
            {
                inside.Set();
                Hang();
            }
        };

        var rings = Task.Run(() => Clock.Advance(TimeSpan.FromSeconds(4)), Cancel);

        Assert.True(inside.Wait(TestSettings.Bound, Cancel));
        await Wait.Until(() => IsCleared(key));
        goesOn.Set();
        await rings.Bounded();
        // The save goes on at the same moment, and can be over when the lock looks.
        Assert.True(await locked.Bounded() is LockResult.Kept or LockResult.Complete);
        await saved.Bounded();

        // Longer than the test waits for the key.
        void Hang() => Assert.True(goesOn.Wait(2 * TestSettings.Bound, Cancel));
    }

    private static async Task CallAsync(
        DatabaseSession session,
        string what,
        ManualResetEventSlim goesOn
    )
    {
        if (what == "wait")
        {
            Assert.Null(await session.WaitForChangeAsync(Cancel).ConfigureAwait(false));
        }
        else
        {
            await session.RunRecoveryAsync(_ => { }, Cancel).ConfigureAwait(false);
        }
        Assert.True(goesOn.Wait(TestSettings.Bound, Cancel));
    }

    /// <summary>A store that looks at an interval, as on Windows.</summary>
    private sealed class LookingStore(IDatabaseStore store, string path, TimeProvider clock)
        : PassThroughStore(store)
    {
        public override IDatabaseWatch? Watch(DatabaseReference database) =>
            new LocalLook(path, clock);
    }

    /// <summary>A store that ends the session before it compares.</summary>
    private sealed class EndingStore(IDatabaseStore store, Action end) : PassThroughStore(store)
    {
        internal bool HasEnded { get; private set; }

        public override Task<VersionResult> LookAsync(
            DatabaseReference database,
            IReadOnlyList<DatabaseStamp> versions,
            CancellationToken cancel
        )
        {
            HasEnded = true;
            end();
            return base.LookAsync(database, versions, cancel);
        }
    }
}

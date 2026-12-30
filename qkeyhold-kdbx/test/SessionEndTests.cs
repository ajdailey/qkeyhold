using System.Security.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>That a session has one end, whoever asks for it and whatever runs meanwhile.</summary>
public sealed class SessionEndTests : RecoveryTest
{
    /// <summary>Idle time, sleep and the lock of the system can come together.</summary>
    [Fact]
    public async Task A_second_lock_gets_the_result_of_the_first()
    {
        await CreateAsync();
        var session = await OpenAsync();
        AddEntry(session, "one");
        Task<LockResult>? second = null;
        Writer.Before = () => second = session.LockAsync();

        var first = await session.LockAsync().Bounded();

        Assert.Equal(new LockResult.Kept(), first);
        Assert.Same(first, await second!.Bounded());
        Assert.Same(first, await session.LockAsync());
        Writer.Before = null;
        Assert.Equal(
            [
                ["one"],
            ],
            await FindAsync()
        );
    }

    /// <summary>A window can close during a lock.</summary>
    [Fact]
    public async Task A_dispose_during_a_lock_leaves_the_end_to_it()
    {
        await CreateAsync();
        var session = await OpenAsync();
        AddEntry(session, "one");
        var key = session.State.Key;
        Writer.Before = () =>
        {
            session.Dispose();
            Assert.False(IsCleared(key));
        };

        Assert.Equal(new LockResult.Kept(), await session.LockAsync().Bounded());

        Assert.True(IsCleared(key));
        Assert.Single(Files());
    }

    [Fact]
    public async Task After_a_dispose_there_is_no_lock()
    {
        await CreateAsync();
        var session = await EditAsync(titles: "one");
        session.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(session.LockAsync);
        Assert.Throws<ObjectDisposedException>(() => session.Use());

        Assert.Single(Files());
    }

    /// <summary>The drive of the database does not answer; that of the recovery files does.</summary>
    [Fact]
    public async Task A_watch_that_hangs_at_its_start_does_not_hold_up_a_lock()
    {
        await CreateAsync();
        using var starts = new ManualResetEventSlim();
        using var goesOn = new ManualResetEventSlim();
        var store = new HangingStore(Store, starts, goesOn);
        var session = await OpenAsync(services: Services with { Store = store });
        AddEntry(session, "one");
        var key = session.State.Key;
        var change = Task.Run(() => session.WaitForChangeAsync(Cancel), Cancel);
        Assert.True(starts.Wait(TestSettings.Bound, Cancel));

        try
        {
            var locked = Task.Run(session.LockAsync, Cancel);
            Assert.Equal(new LockResult.Kept(), await locked.Bounded());
            Assert.True(IsCleared(key));
        }
        finally
        {
            goesOn.Set();
        }

        Assert.Null(await change.Bounded());
        Assert.True(store.IsDisposed);
    }

    /// <summary>A handle of the system can hang when it is given back.</summary>
    [Fact]
    public async Task The_limit_runs_before_the_watch_ends()
    {
        await CreateAsync();
        DerivedKey? key = null;
        var wasCleared = false;
        var store = new HangingStore(Store, null, null)
        {
            AtDispose = () =>
            {
                Clock.Advance(TimeSpan.FromSeconds(4));
                wasCleared = IsCleared(key!);
            },
        };
        var session = await OpenAsync(services: Services with { Store = store });
        key = session.State.Key;
        AddEntry(session, "one");
        var change = session.WaitForChangeAsync(Cancel);
        await Wait.Until(() => store.IsStarted);

        Assert.Equal(new LockResult.Kept(), await session.LockAsync().Bounded());

        Assert.True(wasCleared);
        Assert.Null(await change.Bounded());
    }

    /// <summary>
    /// The derived key opens the database and all its versions. What a write that hangs keeps are the keys of
    /// its one file.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task No_copy_of_the_derived_key_stays_in_a_write_that_hangs(bool isSave)
    {
        await CreateAsync();
        List<byte[]> made = [];
        SecretBytes.Made.Value = bytes =>
        {
            lock (made)
            {
                made.Add(bytes);
            }
        };
        var session = await OpenAsync();
        AddEntry(session, "one");
        var secret = session.State.Key.Key.Span.ToArray();
        var hung = 0;
        Writer.Wrap = file => new ActingStream(file, () =>
        {
            hung++;
            if (!isSave)
            {
                Clock.Advance(TimeSpan.FromSeconds(4));
            }
            else
            {
                session.Dispose();
            }
            lock (made)
            {
                Assert.NotEmpty(made);
                Assert.DoesNotContain(made, each => each.AsSpan().IndexOf(secret) >= 0);
            }
        });

        if (isSave)
        {
            Assert.IsType<SaveResult.Failed>(await session.SaveAsync(false, Cancel));
        }
        else
        {
            Assert.IsType<LockResult.Lost>(await session.LockAsync().Bounded());
        }

        Assert.Equal(1, hung);
        CryptographicOperations.ZeroMemory(secret);
    }

    /// <summary>A worker can be about to edit. The user is not told that such an edit is kept.</summary>
    [Fact]
    public async Task No_edit_gets_in_once_a_lock_has_started()
    {
        await CreateAsync();
        var session = await OpenAsync();
        AddEntry(session, "one");
        Task<LockResult>? locked = null;
        Writer.After = () =>
        {
            Writer.After = null;
            locked = session.LockAsync();
            // The save goes on, and the lock waits for it.
            Assert.Throws<InvalidOperationException>(() => AddEntry(session, "two"));
        };

        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        Assert.Equal(new LockResult.Complete(), await locked!.Bounded());
        using var next = await OpenAsync();
        Assert.Equal(["one"], Titles(next));
    }

    /// <summary>Without a save nothing else refuses it. The write of the file lets edits in.</summary>
    [Fact]
    public async Task An_edit_during_the_write_of_a_lock_is_refused()
    {
        await CreateAsync();
        var session = await EditAsync(titles: "one");
        AddEntry(session, "two");
        Writer.Before = () =>
            Assert.Throws<InvalidOperationException>(() => AddEntry(session, "three"));

        Assert.Equal(new LockResult.Kept(), await session.LockAsync());

        Writer.Before = null;
        Assert.Equal(["one", "two"], Assert.Single(await FindAsync()));
    }

    /// <summary>What the first write of the lock said is old when the save has ended.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_lock_tells_what_the_drive_has_at_its_end(bool fails)
    {
        await CreateAsync();
        var store = new LateStore(Store);
        var session = await OpenAsync(services: Services with { Store = store });
        AddEntry(session, "one");
        Task<LockResult>? locked = null;
        Writer.After = () =>
        {
            Writer.After = null;
            // Counts for the lock, and no save has it.
            AddAfterCheck(store, session, () => locked = session.LockAsync(), fails);
        };

        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        LockResult expected = fails
            ? new LockResult.Lost(RecoveryResult.Failed)
            : new LockResult.Kept();
        Assert.Equal(expected, await locked!.Bounded());
        Writer.Before = null;
        Assert.Equal(fails ? 0 : 1, (await FindAsync()).Length);
    }

    /// <summary>A search and an opened version both have what a lock clears.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Nothing_is_handed_out_after_the_end(bool opens, bool locks)
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        var session = await OpenAsync();
        var version = opens ? await OneAsync(session) : null;
        Task<LockResult>? locked = null;
        List<DerivedKey> keys = [];
        Reader.After = opened =>
        {
            keys.Add(opened.Key);
            if (locks)
            {
                locked = session.LockAsync();
            }
            else
            {
                session.Dispose();
            }
        };

        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
        {
            if (opens)
            {
                await UnsavedVersions.OpenAsync(session, version!, Cancel);
            }
            else
            {
                await UnsavedVersions.FindAsync(session, Cancel);
            }
        });

        Reader.After = null;
        Assert.True(IsCleared(Assert.Single(keys)));
        if (locks)
        {
            // It need not wait for its limit.
            Assert.Equal(new LockResult.Complete(), await locked!.Bounded());
        }
        version?.Dispose();
        Assert.Single(await FindAsync());
    }

    [Fact]
    public async Task A_look_ends_with_the_session()
    {
        await CreateAsync();
        var store = new HangingStore(Store, null, null) { HangsAtLook = true };
        var session = await OpenAsync(services: Services with { Store = store });
        var look = session.LookAsync(Cancel);
        // Its first look, for what changed before it.
        var wait = session.WaitForChangeAsync(Cancel);

        Assert.Equal(new LockResult.Complete(), await session.LockAsync().Bounded());

        await Assert.ThrowsAsync<ObjectDisposedException>(() => look.Bounded());
        Assert.Null(await wait.Bounded());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.LookAsync(Cancel));
    }

    /// <summary>The user gave up the edits, and learns when they stay.</summary>
    [Fact]
    public async Task A_file_that_stays_after_a_discard_is_told()
    {
        await CreateAsync();
        var os = new HookedTraits();
        var session = await EditAsync(With(os), "one");
        var key = session.State.Key;
        var wasCleared = false;
        os.BeforeDelete = _ =>
        {
            wasCleared = IsCleared(key);
            throw PassThroughTraits.Held();
        };

        Assert.False(await session.DiscardAsync().Bounded());

        Assert.True(wasCleared);
        Assert.Single(await FindAsync());
    }

    /// <summary>The last result is that of the lock itself.</summary>
    [Fact]
    public async Task The_loop_reports_nothing_after_the_end()
    {
        await CreateAsync();
        var session = await OpenAsync();
        AddEntry(session, "one");
        List<RecoveryResult> reports = [];
        var loop = session.RunRecoveryAsync(reports.Add, Cancel);
        Task<LockResult>? locked = null;
        Writer.Before = () =>
        {
            Writer.Before = null;
            locked = session.LockAsync();
        };

        await Wait.Until(() => Clock.Waiting == 1);
        Clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(new LockResult.Kept(), await RingAsync(locked!));
        await loop.Bounded();
        Assert.DoesNotContain(RecoveryResult.Ended, reports);
        Assert.DoesNotContain(RecoveryResult.Busy, reports);
    }

    [Fact]
    public async Task The_loop_tries_again_soon_after_an_edit()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        AddEntry(session, "one");
        List<RecoveryResult> reports = [];
        var loop = session.RunRecoveryAsync(reports.Add, Cancel);
        await Wait.Until(() => Clock.Waiting == 1);
        using (((KdbxDatabase)session.Database).UseForEdit())
        {
            Clock.Advance(TimeSpan.FromMinutes(1));
            await Wait.Until(() => Clock.Waiting == 1);
            Assert.InRange(Clock.UntilNext, TimeSpan.Zero, TimeSpan.FromSeconds(1));
        }
        Clock.Advance(TimeSpan.FromSeconds(1));
        await Wait.Until(() => Files().Length == 1 && Clock.Waiting == 1);

        session.Dispose();
        await loop.Bounded();
        Assert.Equal([RecoveryResult.Written], reports);
    }

    /// <summary>Adds an edit after the check of a save, then ends the session before the save returns.</summary>
    private void AddAfterCheck(LateStore store, DatabaseSession session, Action ends, bool fails) =>
        store.AfterSave = () =>
        {
            AddEntry(session, "two");
            ends();
            var file = Assert.Single(Files());
            // Nobody but the drive knows.
            File.Delete(file);
            Writer.Before = fails ? () => throw new IOException("mock") : null;
        };

    /// <summary>A stream that does something of the test once, at the first bytes behind the header.</summary>
    private sealed class ActingStream(Stream file, Action act) : MemoryStream
    {
        private long _length;
        private bool _hasActed;

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (_length > 200 && !_hasActed)
            {
                _hasActed = true;
                act();
            }
            _length += buffer.Length;
            file.Write(buffer);
        }

        public override void Write(byte[] buffer, int offset, int count) =>
            Write(buffer.AsSpan(offset, count));

        public override void Flush() => file.Flush();
    }

    /// <summary>A store whose watch or look waits for the test.</summary>
    private sealed class HangingStore(
        IDatabaseStore store,
        ManualResetEventSlim? starts,
        ManualResetEventSlim? goesOn
    ) : PassThroughStore(store)
    {
        private volatile bool _isStarted;

        internal bool IsStarted => _isStarted;
        internal bool IsDisposed { get; private set; }
        internal Action? AtDispose { get; init; }
        internal bool HangsAtLook { get; init; }

        public override IDatabaseWatch? Watch(DatabaseReference database)
        {
            _isStarted = true;
            starts?.Set();
            goesOn?.Wait(TestSettings.Bound);
            return new SilentWatch(this);
        }

        public override async Task<VersionResult> LookAsync(
            DatabaseReference database,
            IReadOnlyList<DatabaseStamp> versions,
            CancellationToken cancel
        )
        {
            if (HangsAtLook)
            {
                await Task.Delay(Timeout.Infinite, cancel);
            }
            return await base.LookAsync(database, versions, cancel);
        }

        private sealed class SilentWatch(HangingStore owner) : IDatabaseWatch
        {
            public bool IsInPlace() => true;

            public async Task<bool> NextAsync(CancellationToken cancel)
            {
                await Task.Delay(Timeout.Infinite, cancel);
                return false;
            }

            public void Dispose()
            {
                owner.IsDisposed = true;
                owner.AtDispose?.Invoke();
            }
        }
    }
}

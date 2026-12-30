using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>What a lock keeps, and that it always ends with a cleared key.</summary>
public sealed class SessionLockTests : RecoveryTest
{
    [Fact]
    public async Task A_lock_keeps_the_last_edits_and_clears_the_key()
    {
        await CreateAsync();
        var session = await EditAsync(titles: "one");
        AddEntry(session, "two");
        var key = session.State.Key;

        Assert.Equal(new LockResult.Kept(), await session.LockAsync());

        Assert.True(IsCleared(key));
        // The result of the first lock.
        Assert.Equal(new LockResult.Kept(), await session.LockAsync());
        Assert.Equal(
            [
                ["one", "two"],
            ],
            await FindAsync()
        );
    }

    [Fact]
    public async Task A_lock_without_edits_leaves_nothing()
    {
        await CreateAsync();
        var session = await OpenAsync();
        Assert.Equal(new LockResult.Complete(), await session.LockAsync());

        session = await EditAsync(titles: "one");
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
        Assert.Empty(Files());
        Assert.Equal(new LockResult.Complete(), await session.LockAsync());

        Assert.Empty(Everything());
    }

    /// <summary>A checked copy elsewhere has the edits too.</summary>
    [Fact]
    public async Task After_a_saved_copy_the_file_goes()
    {
        await CreateAsync();
        var session = await EditAsync(titles: "one");

        Assert.IsType<SaveResult.Saved>(
            await session.SaveCopyAsync(
                Store.Refer(Folder.File("copy.kdbx"), Folder.Path),
                false,
                Cancel
            )
        );

        Assert.Empty(Files());
        Assert.Equal(new LockResult.Complete(), await session.LockAsync());
    }

    /// <summary>The user learns which edits are gone.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_write_that_fails_at_a_lock_does_not_hold_it_up(bool hasEarlier)
    {
        await CreateAsync();
        var session = hasEarlier ? await EditAsync(titles: "one") : await OpenAsync();
        AddEntry(session, "two");
        var key = session.State.Key;
        Writer.Before = () => throw new IOException("mock");

        var result = await session.LockAsync();

        Writer.Before = null;
        Assert.True(IsCleared(key));
        if (hasEarlier)
        {
            Assert.Equal(
                RecoveryResult.Failed,
                Assert.IsType<LockResult.KeptInPart>(result).Reason
            );
            Assert.Equal(
                [
                    ["one"],
                ],
                await FindAsync()
            );
        }
        else
        {
            Assert.Equal(new LockResult.Lost(RecoveryResult.Failed), result);
            Assert.Empty(Everything());
        }
    }

    /// <summary>The drive does not answer; the time of the limit clears the key all the same.</summary>
    [Fact]
    public async Task The_limit_clears_the_key_during_a_write_that_hangs()
    {
        await CreateAsync();
        var session = await OpenAsync();
        AddEntry(session, "one");
        var key = session.State.Key;
        var wasCleared = false;
        Writer.Before = () =>
        {
            Clock.Advance(TimeSpan.FromSeconds(3.9));
            Assert.False(IsCleared(key));
            Clock.Advance(TimeSpan.FromSeconds(0.1));
            wasCleared = IsCleared(key);
        };

        Assert.Equal(new LockResult.Lost(RecoveryResult.Ended), await session.LockAsync());

        Assert.True(wasCleared);
        Assert.Empty(Everything());
    }

    /// <summary>A lock does not outlast the limit for an edit that never ends either.</summary>
    [Fact]
    public async Task The_limit_ends_the_wait_for_an_edit()
    {
        await CreateAsync();
        var session = await OpenAsync();
        AddEntry(session, "one");
        using var edit = ((KdbxDatabase)session.Database).UseForEdit();

        var locked = session.LockAsync();
        // The limit and the pause between two tries.
        await Wait.Until(() => Clock.Waiting == 2);
        Clock.Advance(TimeSpan.FromSeconds(4));

        Assert.Equal(new LockResult.Lost(RecoveryResult.Ended), await locked.Bounded());
    }

    /// <summary>The lock lets a running save end, which makes the file needless.</summary>
    [Fact]
    public async Task A_save_that_runs_ends_well_and_takes_the_file_along()
    {
        await CreateAsync();
        var session = await OpenAsync();
        AddEntry(session, "one");
        Task<LockResult>? locked = null;
        Writer.After = () =>
        {
            Writer.After = null;
            // Runs to the wait for the save, after it wrote the file.
            locked = session.LockAsync();
            Assert.Single(Files());
            Assert.False(locked.IsCompleted);
            Assert.Throws<ObjectDisposedException>(() => session.Use());
        };

        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        Assert.Equal(new LockResult.Complete(), await locked!.Bounded());
        Assert.Empty(Everything());
        Assert.Empty(await FindAsync());
    }

    [Fact]
    public async Task A_file_written_during_a_save_goes_with_the_save()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        AddEntry(session, "one");
        var write = RecoveryResult.Busy;
        // In the save, before its move: the file has the last edits already when the save ends.
        Writer.After = () =>
        {
            Writer.After = null;
            write = session.WriteRecovery(Cancel);
        };

        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        Assert.Equal(RecoveryResult.Written, write);

        Assert.Empty(Files());
    }

    /// <summary>The save ends first; the end of the write finds that the file is needless.</summary>
    [Fact]
    public async Task A_save_that_ends_during_a_write_leaves_no_file()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        AddEntry(session, "one");
        using var saved = new ManualResetEventSlim();
        using var writes = new ManualResetEventSlim();
        Writer.Before = () =>
        {
            // The save writes through the same hook.
            Writer.Before = null;
            writes.Set();
            Assert.True(saved.Wait(TestSettings.Bound, Cancel));
        };
        var write = Task.Run(() => session.WriteRecovery(Cancel), Cancel);
        Assert.True(writes.Wait(TestSettings.Bound, Cancel));

        var result = await session.SaveAsync(false, Cancel);
        saved.Set();

        Assert.IsType<SaveResult.Saved>(result);
        Assert.Equal(RecoveryResult.Written, await write.Bounded());
        Assert.Empty(Files());
        Assert.False(session.NeedsRecovery);
    }

    /// <summary>A save past the limit removes the file while the lock looks for it. Nothing is lost.</summary>
    [Fact]
    public async Task A_save_that_ends_while_the_result_is_made_counts()
    {
        await CreateAsync();
        var os = new HookedTraits();
        var services = With(os);
        using var session = await OpenAsync(services: services);
        using var recovery = new SessionRecovery(services, session.Reference, session.State);
        AddEntry(session, "one");
        Assert.Equal(RecoveryResult.Written, recovery.Write(Cancel));
        Assert.Equal(new LockResult.Kept(), recovery.Outcome(RecoveryResult.Written));
        os.BeforeFileId = _ =>
        {
            os.BeforeFileId = null;
            recovery.NoteSafe(session.Database.Revision);
        };

        Assert.Equal(new LockResult.Complete(), recovery.Outcome(RecoveryResult.Ended));

        Assert.Empty(Files());
    }

    /// <summary>
    /// The old password can be known to others, so no file may open with it once the change is saved.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task After_a_change_of_the_password_no_file_opens_with_the_old_one(
        bool editsMeanwhile
    )
    {
        await CreateAsync();
        var store = new LateStore(Store);
        var session = await EditAsync(Services with { Store = store }, "one");
        store.AfterSave = () =>
        {
            if (editsMeanwhile)
            {
                AddEntry(session, "two");
                // It has the old key: the session learns of the save after this.
                Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
            }
        };
        using (var other = new SecretText(Other))
        {
            var changed = await session.ChangeKeyAsync(other, null, null, false, Cancel);
            Assert.IsType<SaveResult.Saved>(Assert.IsType<KeyChangeResult.Done>(changed).Save);
        }

        Assert.Equal(editsMeanwhile ? 1 : 0, Files().Length);
        session.Dispose();
        if (editsMeanwhile)
        {
            Assert.False(await OpensAsync(Fixture.Password));
            Assert.Equal(
                [
                    ["one", "two"],
                ],
                await FindAsync(Other)
            );
        }
    }
}

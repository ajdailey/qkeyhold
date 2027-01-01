using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// Kept versions and the end of the session that offers, opens or writes them. A session that has ended is no
/// other window.
/// </summary>
public sealed class UnsavedEndTests : RecoveryTest
{
    /// <summary>The user locks while the drive does not answer. What was opened has the key of all backups.</summary>
    [Theory]
    [InlineData("open")]
    [InlineData("find")]
    [InlineData("delete")]
    public async Task The_limit_clears_a_version_whose_drive_hangs(string what)
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        using var inside = new ManualResetEventSlim();
        using var goesOn = new ManualResetEventSlim();
        var store = new HangingStore(Store, () =>
        {
            inside.Set();
            Assert.True(goesOn.Wait(TestSettings.Bound, Cancel));
        });
        List<byte[]> made = [];
        SecretBytes.Made.Value = bytes =>
        {
            lock (made)
            {
                made.Add(bytes);
            }
        };
        var session = await OpenAsync(services: Services with { Store = store });
        byte[][] secrets =
        [
            session.State.Key.Key.Span.ToArray(),
            // The note, which has the place.
            Encoding.UTF8.GetBytes("mock.kdbx"),
        ];
        var version = what == "open" ? await OneAsync(session) : null;
        if (what == "delete")
        {
            // The same content as the database, beside it.
            File.Copy(FilePath, Folder.File(Kept));
            File.SetLastWriteTimeUtc(Folder.File(Kept), DateTime.UtcNow.AddHours(-1));
        }
        List<KdbxDatabase> opened = [];
        Reader.After = result => opened.Add((KdbxDatabase)result.Database);
        store.Hangs = what;
        var work = Task.Run<object>(
            async () =>
                version is null
                    ? await UnsavedVersions.FindAsync(session, Cancel)
                    : await UnsavedVersions.OpenAsync(session, version, Cancel),
            Cancel
        );
        Assert.True(inside.Wait(TestSettings.Bound, Cancel));
        Assert.False(opened[^1].IsClosed);

        var locked = Task.Run(session.LockAsync, Cancel);
        await Wait.Until(() => Clock.Waiting == 1);
        Clock.Advance(TimeSpan.FromSeconds(4));

        Assert.Equal(new LockResult.Complete(), await locked.Bounded());
        lock (made)
        {
            Assert.DoesNotContain(made, bytes =>
                Array.Exists(secrets, secret => bytes.AsSpan().IndexOf(secret) >= 0)
            );
        }
        Assert.All(opened, database => Assert.True(database.IsClosed));
        goesOn.Set();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => work.Bounded());
        (SecretBytes.Made.Value, Reader.After) = (null, null);
        Assert.Single(await FindAsync());
    }

    /// <summary>The user has not decided yet, and the program holds on to the result.</summary>
    [Theory]
    [InlineData("lock")]
    [InlineData("dispose")]
    [InlineData("discard")]
    public async Task What_a_session_still_offers_is_free_at_its_end(string end)
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        var session = await OpenAsync();
        await OneAsync(session);

        switch (end)
        {
            case "lock":
                await session.LockAsync();
                break;
            case "dispose":
                session.Dispose();
                break;
            default:
                Assert.True(await session.DiscardAsync());
                break;
        }

        Assert.Equal(["one"], Assert.Single(await FindAsync()));
    }

    /// <summary>The user went on with the version, and the window of the first session closes.</summary>
    [Fact]
    public async Task A_version_that_was_opened_stays_with_its_new_session()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        var session = await OpenAsync();
        var version = await OneAsync(session);
        using var recovered = Opened(await UnsavedVersions.OpenAsync(session, version, Cancel));

        session.Dispose();

        using var next = await OpenAsync();
        Assert.Equal([SkipReason.OtherSession], await SkippedAsync(next));
        // Nor is what it has in memory cleared.
        Assert.Equal(["one"], Titles(recovered));
        Assert.IsType<SaveResult.Saved>(await recovered.SaveAsync(false, Cancel));
    }

    [Fact]
    public async Task Nothing_is_offered_after_the_end()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        using var session = await OpenAsync();
        using var version = await OneAsync(session);
        var offers = new SessionOffers();
        Assert.True(offers.TryAdd([version]));

        offers.Dispose();

        Assert.Null(version.Slot);
        Assert.False(offers.TryAdd([]));
    }

    /// <summary>The drive takes longer than the lock, and the user unlocks again.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_lock_that_still_writes_is_no_other_window(bool endsDuringTheLook)
    {
        await CreateAsync();
        var owner = await EditAsync(titles: "one");
        AddEntry(owner, "two");
        using var next = await OpenAsync();
        using var inside = new ManualResetEventSlim();
        using var goesOn = new ManualResetEventSlim();
        Task<LockResult>? locked = null;
        Writer.Before = () =>
        {
            Writer.Before = null;
            inside.Set();
            Assert.True(goesOn.Wait(TestSettings.Bound, Cancel));
        };
        void Lock()
        {
            Reader.BeforeFits = null;
            locked = Task.Run(owner.LockAsync, Cancel);
            Assert.True(inside.Wait(TestSettings.Bound, Cancel));
        }
        if (endsDuringTheLook)
        {
            Reader.BeforeFits = Lock;
        }
        else
        {
            Lock();
        }

        using (var found = await RingAsync(UnsavedVersions.FindAsync(next, Cancel)))
        {
            Assert.Empty(found.Versions);
            Assert.Equal([SkipReason.InUse], found.Skipped.Select(each => each.Reason));
        }

        goesOn.Set();
        await locked!.Bounded();
        using var version = await OneAsync(next);
    }

    /// <summary>Two sets of services, each with an object of its own for the folder.</summary>
    [Fact]
    public async Task Two_looks_through_one_folder_take_turns()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        using var first = await OpenAsync();
        var second = await OpenAsync(services: With(OsTraits.Current));
        Task<FoundVersions>? inside = null;
        Reader.After = _ =>
        {
            Reader.After = null;
#pragma warning disable CA2025 // Awaited below, before the dispose.
            inside = UnsavedVersions.FindAsync(second, Cancel);
#pragma warning restore CA2025
            Assert.False(inside.IsCompleted);
            Assert.Equal(0, Clock.Waiting);
        };

        using (var found = await UnsavedVersions.FindAsync(first, Cancel).Bounded())
        {
            Assert.Single(found.Versions);
        }

        using var late = await RingAsync(inside!);
        // It looks after the first, which offered the file until just now.
        Assert.True(late.Versions.Count == 1 || late.Skipped.Count == 1);
        second.Dispose();
    }

    /// <summary>The copy counts as the content of the database file, and what is equal to it is deleted.</summary>
    [Fact]
    public async Task A_copy_with_an_edit_is_not_the_content_of_the_file()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        using var database = new EditedDatabase(session.Database, () => AddEntry(session, "one"));
        using var state = new SessionState(
            database,
            session.State.Key,
            session.State.Stamp,
            isSaved: true
        );

        Assert.Null(UnsavedVersions.Present(state));
    }

    /// <summary>A store that waits where it asks the drive about a place.</summary>
    private sealed class HangingStore(IDatabaseStore store, Action hang) : PassThroughStore(store)
    {
        internal string? Hangs { get; set; }

        public override DatabaseStamp Locate(DatabaseReference database, DatabaseStamp stamp)
        {
            HangAt("open");
            return base.Locate(database, stamp);
        }

        public override (DatabaseReference Database, DatabaseStamp Stamp)? Recall(
            ReadOnlySpan<byte> text
        )
        {
            HangAt("find");
            return base.Recall(text);
        }

        public override Task<bool> DeleteKeptAsync(
            (DatabaseReference Database, DatabaseStamp Stamp) kept,
            DatabaseReference database,
            DatabaseStamp? holder,
            CancellationToken cancel
        )
        {
            HangAt("delete");
            return base.DeleteKeptAsync(kept, database, holder, cancel);
        }

        private void HangAt(string what)
        {
            if (Hangs == what)
            {
                Hangs = null;
                hang();
            }
        }
    }

    /// <summary>A database with an edit right before the copy is made.</summary>
    private sealed class EditedDatabase(IOpenDatabase database, Action edit) : IOpenDatabase
    {
        public DatabaseHeader Header => database.Header;

        public long Revision => database.Revision;

        public DateTime? KeyChanged
        {
            get => database.KeyChanged;
            set => database.KeyChanged = value;
        }

        public IReadOnlyList<ReadOnlyReason> ReadOnlyReasons => database.ReadOnlyReasons;

        public DatabaseContents Contents => database.Contents;

        public void MarkSaved(DatabaseHeader header) => database.MarkSaved(header);

        public IDisposable Hold() => database.Hold();

        public void Freeze() => database.Freeze();

        public IOpenDatabase? Snapshot(ReadOnlySpan<byte> note)
        {
            edit();
            return database.Snapshot(note);
        }

        public SecretBytes? TakeNote() => database.TakeNote();

        public DatabaseList? List(CancellationToken cancel) => database.List(cancel);

        public bool HasSameContent(IOpenDatabase other, CancellationToken cancel) =>
            database.HasSameContent(other, cancel);

        public void Dispose() => database.Dispose();
    }
}

using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>Which files beside a database a look finds, and when one is deleted.</summary>
public sealed class LocalKeptTests : StoreTest
{
    private const string Shown = "qkeyhold-unsaved-0123456789abcdef.kdbx";
    private const string Hidden = "~qkeyhold-unsaved-fedcba9876543210.tmp";

    [Fact]
    public async Task Both_names_are_found_and_nothing_else()
    {
        Keep(Shown, 2);
        Keep(Hidden, 1);
        Keep("qkeyhold-unsaved-0123456789abcdef.txt", 1);
        Keep("my qkeyhold-unsaved-0123456789abcdef.kdbx", 1);
        // A failed claim of the name.
        Keep("qkeyhold-unsaved-00000000000000aa.kdbx", 1, "");
        // The save of another computer can still work on it, whatever its clock says.
        Keep("qkeyhold-unsaved-00000000000000bb.kdbx", 0);
        Keep("qkeyhold-unsaved-00000000000000cc.kdbx", -0.05);
        // Its clock was far ahead, so its age says nothing for years.
        Keep("qkeyhold-unsaved-00000000000000ee.kdbx", -10_000);
        var store = Store();

        var kept = await store.FindKeptAsync(Reference(store), Cancel);

        Assert.Equal(
            ["qkeyhold-unsaved-00000000000000ee.kdbx", Hidden, Shown],
            kept.Versions.Select(each => each.Database.Name)
        );
        // They are there, and the caller learns of them.
        Assert.Equal([SkipReason.TooNew, SkipReason.TooNew], kept.Skipped.Select(e => e.Reason));
    }

    /// <summary>A link can lead to any file of the account.</summary>
    [Fact]
    public async Task A_link_is_no_kept_version()
    {
        Keep("other.kdbx", 2);
        Links.ToFile(Path.Combine(Home, Shown), Path.Combine(Home, "other.kdbx"));
        var store = Store();
        // The link itself is new, and only the time makes it old enough.
        store.Clock = new LaterClock();

        var kept = await store.FindKeptAsync(Reference(store), Cancel);

        Assert.Empty(kept.Versions);
        Assert.Empty(kept.Skipped);
        // The same with a file, which shows that the age is no reason.
        Keep(Hidden, 0);
        kept = await store.FindKeptAsync(Reference(store), Cancel);
        Assert.Equal(Hidden, Assert.Single(kept.Versions).Database.Name);
    }

    /// <summary>The save that has the turn may have opened the database in another spelling.</summary>
    [Fact]
    public async Task The_turn_is_that_of_the_file_and_not_of_its_spelling()
    {
        Keep(Shown, 1);
        Clock.Step = OsTraits.Patience / 4;
        var os = new Spelled(FilePath, Path.Combine(Home, "Mock.kdbx"));
        var store = Store(os);
        var backups = new DatabaseBackups(
            BackupSettings.Default(new(Folder.File("data"), Core.Config.SettingsMode.User)),
            os,
            NullLogger.Instance
        );
        using (backups.Lock(Path.Combine(Home, "Mock.kdbx")))
        {
            var found = await store.FindKeptAsync(Reference(store), Cancel).Bounded();

            Assert.Empty(found.Versions);
            Assert.Equal(SkipReason.InUse, Assert.Single(found.Skipped).Reason);
        }
    }

    /// <summary>A database that has such a name itself is not beside itself.</summary>
    [Fact]
    public async Task The_opened_file_is_not_its_own_kept_version()
    {
        Keep(Shown, 1);
        var store = Store();
        var opened = Reference(store, Path.Combine(Home, Shown));

        Assert.Empty((await store.FindKeptAsync(opened, Cancel)).Versions);
        var stamp = await StampAsync(store, Path.Combine(Home, Shown));
        Assert.False(await store.DeleteKeptAsync((opened, stamp), opened, null, Cancel));
        Assert.True(File.Exists(Path.Combine(Home, Shown)));
    }

    /// <summary>The save that has the turn may be about to use the file.</summary>
    [Fact]
    public async Task While_another_session_saves_nothing_is_found_or_deleted()
    {
        Keep(Shown, 1);
        Clock.Step = OsTraits.Patience / 4;
        var store = Store();
        var kept = await KeptAsync(store);
        var backups = new DatabaseBackups(
            BackupSettings.Default(new(Folder.File("data"), Core.Config.SettingsMode.User)),
            OsTraits.Current,
            NullLogger.Instance
        );
        using (backups.Lock(OsTraits.Current.RealPath(FilePath)))
        {
            var found = await store.FindKeptAsync(Reference(store), Cancel).Bounded();
            Assert.Empty(found.Versions);
            Assert.Equal(SkipReason.InUse, Assert.Single(found.Skipped).Reason);
            Assert.False(
                await store.DeleteKeptAsync(kept, Reference(store), null, Cancel).Bounded()
            );
        }

        Assert.Single((await store.FindKeptAsync(Reference(store), Cancel)).Versions);
        Assert.True(await store.DeleteKeptAsync(kept, Reference(store), null, Cancel));
        Assert.Equal(["mock.kdbx"], Left());
        // Gone is gone, also for a second call.
        Assert.True(await store.DeleteKeptAsync(kept, Reference(store), null, Cancel));
    }

    /// <summary>The last look decides, not what was compared before.</summary>
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task A_change_of_either_file_keeps_the_kept_one(
        bool keptChanges,
        bool databaseChanges,
        bool isDeleted
    )
    {
        Keep(Shown, 1);
        var store = Store();
        var (kept, holder) = (await KeptAsync(store), await StampAsync(store));
        if (keptChanges)
        {
            Keep(Shown, 1, Theirs);
        }
        if (databaseChanges)
        {
            File.WriteAllText(FilePath, Theirs);
        }

        var result = await store.DeleteKeptAsync(kept, Reference(store), holder, Cancel);

        Assert.Equal(isDeleted, result);
        Assert.Equal(!isDeleted, File.Exists(Path.Combine(Home, Shown)));
        Assert.True(File.Exists(FilePath));
    }

    /// <summary>A defect of the caller must not cost a database.</summary>
    [Fact]
    public async Task Another_file_is_never_deleted()
    {
        var other = Path.Combine(Home, "other.kdbx");
        File.WriteAllText(other, "mock");
        var elsewhere = Folder.File(Shown);
        File.WriteAllText(elsewhere, "mock");
        var store = Store();
        foreach (var path in (string[])[other, elsewhere])
        {
            var stamp = await StampAsync(store, path);

            Assert.False(
                await store.DeleteKeptAsync(
                    (Reference(store, path), stamp),
                    Reference(store),
                    null,
                    Cancel
                )
            );

            Assert.True(File.Exists(path));
        }
    }

    /// <summary>A leftover of a save goes once the same content is in place, and not before.</summary>
    [Fact]
    public async Task What_a_save_left_has_a_stamp_that_deletes_it()
    {
        var store = Store();
        Keep(Shown, 1, New);
        var kept = await KeptAsync(store);

        Assert.False(await store.DeleteKeptAsync(kept, Reference(store), kept.Stamp, Cancel));
        File.WriteAllText(FilePath, New);
        Assert.True(
            await store.DeleteKeptAsync(kept, Reference(store), await StampAsync(store), Cancel)
        );
    }

    /// <summary>Every limit of time follows the clock of the store.</summary>
    [Fact]
    public async Task An_abandoned_file_goes_by_the_clock_of_the_store()
    {
        var abandoned = Path.Combine(Home, $"~qkeyhold-{new string('a', 32)}.tmp");
        File.WriteAllText(abandoned, New);
        var store = Store();
        Is<SaveResult.Saved>(await SaveAsync(store));
        Assert.True(File.Exists(abandoned));
        store.Clock = new LaterClock();

        Is<SaveResult.Saved>(await SaveAsync(store, Theirs));

        Assert.False(File.Exists(abandoned));
    }

    /// <summary>
    /// A save was killed, the drive was away for two days, and the next save finds the abandoned file by its
    /// age.
    /// </summary>
    [Fact]
    public async Task An_abandoned_file_goes_when_its_drive_has_come_back()
    {
        var abandoned = Path.Combine(Home, $"~qkeyhold-{new string('a', 32)}.tmp");
        File.WriteAllText(abandoned, New);
        File.SetLastWriteTimeUtc(abandoned, DateTime.UtcNow.AddDays(-2));
        var away = Folder.File("away");
        var store = Store();
        var stamp = await StampAsync(store);
        Directory.Move(Home, away);
        Assert.Empty((await store.FindKeptAsync(Reference(store), Cancel)).Versions);
        var missing = await store.SaveAsync(Reference(store), new MockContent(New), stamp, Cancel);
        Assert.False(missing is SaveResult.Saved, $"{missing}");
        Directory.Move(away, Home);
        Assert.True(File.Exists(abandoned));

        Is<SaveResult.Saved>(await SaveAsync(store));

        Assert.Equal(["mock.kdbx"], Left());
    }

    private void Keep(string name, double hours, string text = "mock")
    {
        File.WriteAllText(Path.Combine(Home, name), text);
        File.SetLastWriteTimeUtc(Path.Combine(Home, name), DateTime.UtcNow.AddHours(-hours));
    }

    private async Task<(DatabaseReference Database, DatabaseStamp Stamp)> KeptAsync(
        LocalStore store
    )
    {
        var path = Path.Combine(Home, Shown);
        return (Reference(store, path), await StampAsync(store, path));
    }

    /// <summary>A drive that takes one name in two spellings, and has stored the second.</summary>
    private sealed class Spelled(string given, string stored) : PassThroughTraits
    {
        protected override string? RealName(string path) =>
            path == given ? stored : base.RealName(path);
    }
}

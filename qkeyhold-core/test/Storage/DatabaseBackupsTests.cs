using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Tests.Storage;

public sealed class DatabaseBackupsTests : StoreTest
{
    [Fact]
    public async Task The_oldest_backups_go_when_the_number_is_reached()
    {
        var store = Store(backups: 3);

        foreach (var text in new[] { "1", "2", "3", "4", "5" })
        {
            Is<SaveResult.Saved>(await SaveAsync(store, text));
        }

        Assert.Equal(["4", "3", "2"], Backups(store));
    }

    /// <summary>A save that fails must not cost a backup either.</summary>
    [Fact]
    public async Task Nothing_goes_before_the_save_is_made()
    {
        var store = Store(backups: 1);
        await SaveAsync(store, "1");
        store.Step = step =>
        {
            if (step == SaveStep.RightsCopied)
            {
                File.WriteAllText(FilePath, Theirs);
            }
        };

        Assert.Equal(new SaveResult.Changed(false), await SaveAsync(store, "2"));

        // The other program replaced "1", which is in no other file now.
        Assert.Equal(["1", Old], Backups(store));

        // A save that finds its backup there deletes the others as well.
        store.Step = null;
        File.WriteAllText(FilePath, "1");
        Is<SaveResult.Saved>(await SaveAsync(store, "2"));
        Assert.Equal(["1"], Backups(store));
    }

    [Fact]
    public async Task Databases_of_one_name_have_backups_of_their_own()
    {
        var store = Store(backups: 1);
        var other = Folder.File("other", "mock.kdbx");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllText(other, "other");

        await SaveAsync(store);
        await SaveAsync(store, "other 2", other);

        Assert.Equal([Old], Backups(store));
        Assert.Equal(["other"], Backups(store, other));
        Assert.NotEqual(
            store.BackupFolder(Reference(store)),
            store.BackupFolder(Reference(store, other))
        );
    }

    /// <summary>The version before a conversion stays, whatever the number is.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task The_version_before_a_conversion_is_kept_for_good(int count)
    {
        var store = Store(backups: count);
        var converted = await store.SaveAsync(
            Reference(store),
            new MockContent("1") { ReplacesOldFormat = true },
            await StampAsync(store),
            Cancel
        );
        Is<SaveResult.Saved>(converted);

        await SaveAsync(store, "2");
        await SaveAsync(store, "3");

        Assert.Equal(count == 0 ? [Old] : ["2", Old], Backups(store));
        var kept = store.ListBackups(Reference(store))[^1];
        Assert.True(kept.IsOldFormat);
        Assert.EndsWith("-kdbx3.kdbx", kept.Path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task No_backups_can_be_asked_for_and_old_ones_stay()
    {
        await SaveAsync(Store());
        var store = Store(backups: 0);

        Is<SaveResult.Saved>(await SaveAsync(store, "2"));

        Assert.Equal([Old], Backups(store));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BackupSettings(BackupRoot, -1, false));
    }

    /// <summary>A clock that was set back would make the newest backup the oldest.</summary>
    [Fact]
    public async Task A_backup_is_later_than_the_one_before()
    {
        var store = Store(backups: 1);
        await SaveAsync(store, "1");
        var first = Assert.Single(store.ListBackups(Reference(store)));
        var future = Path.Combine(Path.GetDirectoryName(first.Path)!, Ahead(0));
        File.Move(first.Path, future);

        await SaveAsync(store, "2");

        var backup = Assert.Single(store.ListBackups(Reference(store)));
        Assert.Equal("1", File.ReadAllText(backup.Path));
        Assert.Equal(Ahead(1), Path.GetFileName(backup.Path));
    }

    /// <summary>A name of next month, with these milliseconds.</summary>
    private static string Ahead(int milliseconds) =>
        $"{DateTime.UtcNow.AddMonths(1):yyyyMMdd}-120000-{milliseconds:000}.kdbx";

    /// <summary>A flush that fails takes its backup back, or three of them would push out all others.</summary>
    [Fact]
    public async Task A_failed_flush_costs_no_older_backup()
    {
        var os = new BadBackups();
        var store = Store(os, backups: 3);
        foreach (var text in new[] { "1", "2", "3" })
        {
            await SaveAsync(store, text);
        }
        os.IsFlushing = false;
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(
                new SaveResult.Failed(SaveError.BackupFailed),
                await SaveAsync(store, "x")
            );
        }

        Assert.Equal(["2", "1", Old], Backups(store));
    }

    /// <summary>The next save deleted the newest backups when their times were too far ahead to count.</summary>
    [Fact]
    public async Task A_clock_that_was_years_ahead_costs_no_newer_backup()
    {
        var store = Store(backups: 3);
        foreach (var text in new[] { "1", "2", "3" })
        {
            await SaveAsync(store, text);
        }
        foreach (var backup in store.ListBackups(Reference(store)))
        {
            var name = Path.GetFileName(backup.Path);
            var year = DateTime.UtcNow.Year + 2;
            File.Move(
                backup.Path,
                Path.Combine(Path.GetDirectoryName(backup.Path)!, year + name[4..])
            );
        }

        await SaveAsync(store, "4");
        await SaveAsync(store, "5");

        Assert.Equal(["4", "3", "2"], Backups(store));
    }

    /// <summary>Only files with a name of ours are listed and deleted.</summary>
    [Fact]
    public async Task Other_files_in_the_folder_stay()
    {
        var store = Store(backups: 1);
        var folder = store.BackupFolder(Reference(store));
        Directory.CreateDirectory(folder);
        string[] foreign =
        [
            "mine.kdbx",
            "20250101-000000-000 copy.kdbx",
            "20259999-000000-000.kdbx",
        ];
        foreach (var name in foreign)
        {
            File.WriteAllText(Path.Combine(folder, name), "");
        }

        await SaveAsync(store, "1");
        await SaveAsync(store, "2");

        Assert.Equal(["1"], Backups(store));
        Assert.All(foreign, name => Assert.True(File.Exists(Path.Combine(folder, name))));
    }

    /// <summary>A killed process can leave one. It must not cost a real backup its place.</summary>
    [Fact]
    public async Task An_empty_file_is_no_backup()
    {
        var store = Store(backups: 1);
        var folder = store.BackupFolder(Reference(store));
        Directory.CreateDirectory(folder);
        var empty = Path.Combine(folder, Ahead(0));
        File.WriteAllText(empty, "");
        Assert.Empty(store.ListBackups(Reference(store)));

        Is<SaveResult.Saved>(await SaveAsync(store));

        Assert.Equal([Old], Backups(store));
        Assert.False(File.Exists(empty));
    }

    /// <summary>Few later names can follow it, or none.</summary>
    [Theory]
    [InlineData("99981231-235959-999")]
    [InlineData("99991231-235959-999")]
    public async Task A_backup_of_the_last_moment_is_no_obstacle(string name)
    {
        var store = Store();
        var folder = store.BackupFolder(Reference(store));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name + ".kdbx"), "x");

        Is<SaveResult.Saved>(await SaveAsync(store, "1"));
        Is<SaveResult.Saved>(await SaveAsync(store, "2"));

        Assert.Equal(["1", Old], Backups(store));
    }

    /// <summary>The names after the newest one count as none of ours, and each save finds a free one.</summary>
    [Fact]
    public async Task A_backup_of_the_last_moment_that_counts_is_no_obstacle()
    {
        var store = Store();
        var folder = store.BackupFolder(Reference(store));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "99971231-235959-999.kdbx"), "x");

        Is<SaveResult.Saved>(await SaveAsync(store, "1"));
        Is<SaveResult.Saved>(await SaveAsync(store, "2"));

        Assert.Equal(3, Directory.GetFiles(folder, "*.kdbx").Length);
    }

    [Fact]
    public async Task A_backup_is_not_saved_to()
    {
        var store = Store();
        await SaveAsync(store);
        var backup = Assert.Single(store.ListBackups(Reference(store))).Path;

        Assert.Equal(
            new SaveResult.Failed(SaveError.IsBackup),
            await SaveAsync(store, "x", backup)
        );
        Assert.Equal(Old, File.ReadAllText(backup));
    }

    /// <summary>
    /// A save that fails can leave its backup. The next ones find it, so ten of them cost no older version.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Saves_that_fail_push_out_no_backup(bool isOldFormat)
    {
        var store = Store();
        await SaveAsync(store, "1");
        await SaveAsync(store, "2");
        store.Step = step =>
        {
            if (step == SaveStep.BackedUp)
            {
                File.Move(FilePath, FilePath + "x");
            }
        };
        for (var i = 0; i < 10; i++)
        {
            var result = await store.SaveAsync(
                Reference(store),
                new MockContent(New) { ReplacesOldFormat = isOldFormat },
                await StampAsync(store),
                Cancel
            );
            Assert.Equal(new SaveResult.Changed(true), result);
            File.Move(FilePath + "x", FilePath);
        }

        Assert.Equal(["2", "1", Old], Backups(store));
        store.Step = null;
        Is<SaveResult.Saved>(await SaveAsync(store));
        Assert.Equal(["2", "1", Old], Backups(store));
    }

    /// <summary>
    /// A link among the backups can lead to the database, whose old version then goes. With a limit of one
    /// it would also push out the backup.
    /// </summary>
    [Fact]
    public async Task A_link_is_no_backup()
    {
        var store = Store(backups: 1);
        var folder = store.BackupFolder(Reference(store));
        Directory.CreateDirectory(folder);
        var link = Path.Combine(folder, Ahead(0));
        Links.ToFile(link, FilePath);

        Is<SaveResult.Saved>(await SaveAsync(store));

        Assert.Equal([Old], Backups(store));
        Assert.True(File.Exists(link));
    }

    /// <summary>A save that was killed can leave a backup whose name a power failure still takes away.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_backup_serves_only_after_a_flush(bool fails)
    {
        var os = new FlushedBackups();
        var store = Store(os);
        var folder = store.BackupFolder(Reference(store));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, Ahead(0)), Old);
        os.Failures = fails ? 1 : 0;

        Is<SaveResult.Saved>(await SaveAsync(store));

        Assert.Equal(fails ? [Old, Old] : [Old], Backups(store));
        Assert.Contains(BackupRoot, os.Flushed);
        Assert.Contains(folder, os.Flushed);
    }

    /// <summary>The ordinary backup would go one day.</summary>
    [Fact]
    public async Task A_conversion_has_its_own_backup()
    {
        var store = Store();
        store.Step = step =>
        {
            if (step == SaveStep.BackedUp)
            {
                File.Move(FilePath, FilePath + "x");
            }
        };
        await SaveAsync(store);
        File.Move(FilePath + "x", FilePath);
        store.Step = null;
        Assert.False(Assert.Single(store.ListBackups(Reference(store))).IsOldFormat);

        Is<SaveResult.Saved>(
            await store.SaveAsync(
                Reference(store),
                new MockContent(New) { ReplacesOldFormat = true },
                await StampAsync(store),
                Cancel
            )
        );

        Assert.Equal(
            [true, false],
            store.ListBackups(Reference(store)).Select(each => each.IsOldFormat)
        );
    }

    /// <summary>The newest one has the length of the version and another content, or cannot be read.</summary>
    [Fact]
    public async Task A_damaged_backup_does_not_serve()
    {
        var store = Store();
        var folder = store.BackupFolder(Reference(store));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, Ahead(0)), Theirs);

        Is<SaveResult.Saved>(await SaveAsync(store));

        Assert.Equal([Old, Theirs], Backups(store));
    }

    /// <summary>Upkeep that fails does not turn a save that was made into a failure.</summary>
    [Fact]
    public async Task A_backup_that_cannot_be_deleted_stays()
    {
        var store = Store(new HeldBackups(), backups: 1);
        await SaveAsync(store, "1");

        Is<SaveResult.Saved>(await SaveAsync(store, "2"));

        Assert.Equal(["1", Old], Backups(store));
    }

    /// <summary>Every buffer with the content of the file is cleared, however the save ends.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(SaveError.Incorrect)]
    public async Task Buffers_are_cleared(SaveError? error)
    {
        var made = new List<byte[]>();
        SecretBytes.Made.Value = made.Add;
        var store = Store();

        await store.SaveAsync(
            Reference(store),
            new MockContent(New) { Error = error },
            await StampAsync(store),
            Cancel
        );

        Assert.NotEmpty(made);
        Assert.All(made, bytes => Assert.False(bytes.AsSpan().ContainsAnyExcept((byte)0)));
    }

    /// <summary>Fails to flush.</summary>
    private sealed class BadBackups : PassThroughTraits
    {
        internal bool IsFlushing { get; set; } = true;

        public override void FlushFolder(string folder)
        {
            if (!IsFlushing)
            {
                throw new IOException("mock", 5);
            }
        }
    }

    /// <summary>Notes the flushed folders; the first ones of the backups can fail.</summary>
    private sealed class FlushedBackups : PassThroughTraits
    {
        internal int Failures { get; set; }

        internal List<string> Flushed { get; } = [];

        public override void FlushFolder(string folder)
        {
            if (
                Failures > 0
                && Path.GetFileName(folder).StartsWith("mock-", StringComparison.Ordinal)
            )
            {
                Failures--;
                throw new IOException("mock", 5);
            }
            Flushed.Add(folder);
            base.FlushFolder(folder);
        }
    }

    private sealed class HeldBackups : PassThroughTraits
    {
        public override void DeleteFile(string path, TimeSpan patience)
        {
            if (path.EndsWith(".kdbx", StringComparison.Ordinal))
            {
                throw Held();
            }
            base.DeleteFile(path, patience);
        }
    }
}

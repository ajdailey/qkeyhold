using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Config;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>Which folder has the backups of a database, what its name tells and who may read it.</summary>
public sealed class BackupFolderTests : StoreTest
{
    /// <summary>The settings folder is reached by a link on one computer and by its path on the next.</summary>
    [Fact]
    public async Task A_link_to_the_settings_folder_leads_to_the_same_backups()
    {
        await SaveAsync(Store());
        var backup = Assert.Single(Store().ListBackups(Reference(Store()))).Path;
        Directory.CreateDirectory(Folder.File("other"));
        var link = Folder.File("other", "link");
        Links.ToFolder(link, Folder.File("data"));
        var root = Path.Combine(link, "backups");

        Assert.Equal(
            new SaveResult.Failed(SaveError.IsBackup),
            await SaveAsync(StoreAt(root), "x", backup)
        );

        var database = OsTraits.Current.RealPath(Folder.File("data", "mock.kdbx"));
        Assert.Equal(Portable(BackupRoot), Portable(root));

        // Each folder in the temporary one is a drive.
        string Portable(string folder) =>
            Path.GetFileName(
                new DatabaseBackups(
                    new BackupSettings(folder, 5, true),
                    new Drives(OsTraits.Current.RealPath(Folder.Path)),
                    NullLogger.Instance
                ).FolderOf(database)
            );
    }

    /// <summary>The lock is there too, but it only keeps our own sessions apart.</summary>
    [Fact]
    public async Task Without_backups_no_folder_for_them_is_needed()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(BackupRoot)!);
        File.WriteAllText(BackupRoot, "");

        Is<SaveResult.Saved>(await SaveAsync(Store(backups: 0)));

        Assert.Equal(New, File.ReadAllText(FilePath));
    }

    /// <summary>What a killed save left there goes by the same clock as the rest.</summary>
    [Fact]
    public async Task An_abandoned_backup_goes_by_the_clock_of_the_backups()
    {
        var store = Store();
        Is<SaveResult.Saved>(await SaveAsync(store));
        var folder = store.BackupFolder(Reference(store));
        var abandoned = Path.Combine(folder, $"~qkeyhold-{new string('a', 32)}.tmp");
        File.WriteAllText(abandoned, "mock");
        var backups = new DatabaseBackups(
            new BackupSettings(BackupRoot, 5, false),
            OsTraits.Current,
            NullLogger.Instance
        );
        var later = new LocalStore(backups, OsTraits.Current, NullLogger.Instance);
        Is<SaveResult.Saved>(await SaveAsync(later, "young"));
        Assert.True(File.Exists(abandoned));
        backups.Clock = new LaterClock();

        Is<SaveResult.Saved>(await SaveAsync(later, "old"));

        Assert.False(File.Exists(abandoned));
    }

    /// <summary>The default folder is ours. Others can need their rights to one the user chose.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_backup_folder_that_is_open_to_others_is_closed(bool isChosen)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "WindowsAccessTests has the list.");
        UnixMode.SkipUnlessKept(Home);
        const UnixFileMode mine =
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        const UnixFileMode wide =
            mine | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
        var root = isChosen ? Folder.File("chosen") : BackupRoot;
        var store = StoreAt(root);
        await SaveAsync(store, "1");
        var folder = store.BackupFolder(Reference(store));
        UnixMode.Set(root, wide);
        UnixMode.Set(folder, wide);

        await SaveAsync(store, "2");

        Assert.Equal(mine, UnixMode.Of(folder));
        Assert.Equal(isChosen ? wide : mine, UnixMode.Of(root));
    }

    /// <summary>Two sessions have to wait for each other, whatever the user typed.</summary>
    [Fact]
    public void Another_spelling_of_a_database_has_the_same_backups()
    {
        var other = Path.Combine(Home, "MOCK.KDBX");
        Assert.SkipUnless(File.Exists(other), "Case counts on this drive.");
        Assert.SkipWhen(OperatingSystem.IsLinux(), "Linux keeps the name as it was written.");
        var store = Store();

        Assert.Equal(
            store.BackupFolder(Reference(store)),
            store.BackupFolder(Reference(store, other))
        );
    }

    /// <summary>The path of a database is private; its own name is all that shows.</summary>
    [Fact]
    public async Task The_name_of_the_folder_tells_the_file_and_not_the_place()
    {
        var place = Folder.File("private place");
        Directory.CreateDirectory(place);
        var path = Path.Combine(
            place,
            "My \u00e9t\u00e9.2025 base, with a name of more than forty.kdbx"
        );
        File.WriteAllText(path, Old);
        var store = Store();

        await SaveAsync(store, New, path);

        var folder = store.BackupFolder(Reference(store, path));
        Assert.Matches(
            "^My \u00e9t\u00e9_2025 base_ with a name of more th-[0-9a-f]{16}$",
            Path.GetFileName(folder)
        );
        Assert.DoesNotContain(
            Directory.EnumerateFileSystemEntries(BackupRoot, "*", SearchOption.AllDirectories),
            each => each[BackupRoot.Length..].Contains("private", StringComparison.Ordinal)
        );
        // exFAT on macOS deletes them only by the names they were made with, not by those it lists.
        File.Delete(path);
        Directory.Delete(folder, recursive: true);
    }

    /// <summary>The drive has another letter or mount point on the next computer.</summary>
    [Fact]
    public void A_portable_program_finds_its_backups_under_another_drive()
    {
        var first = Name("one", isPortable: true);

        Assert.Equal(first, Name("two", isPortable: true));
        Assert.NotEqual(first, Name("one", isPortable: false));
        // On another drive than the program.
        Assert.NotEqual(first, Name("one", isPortable: true, "elsewhere"));

        string Name(string drive, bool isPortable, string? of = null)
        {
            var root = Folder.File(drive);
            return Path.GetFileName(
                new DatabaseBackups(
                    new BackupSettings(Path.Combine(root, "backups"), 5, isPortable),
                    new Drives(OsTraits.Current.RealPath(Folder.Path)),
                    NullLogger.Instance
                ).FolderOf(
                    OsTraits.Current.RealPath(
                        Path.Combine(of is null ? root : Folder.File(of), "a", "mock.kdbx")
                    )
                )
            );
        }
    }

    [Fact]
    public void The_defaults_follow_the_settings_folder()
    {
        var settings = BackupSettings.Default(
            new SettingsLocation(Folder.Path, SettingsMode.Portable)
        );

        Assert.Equal((Folder.File("backups"), 5), (settings.Folder, settings.Count));
        Assert.True(settings is { IsPortable: true, IsDefaultFolder: true });
        Assert.False(new BackupSettings(settings.Folder, 5, true).IsDefaultFolder);
        Assert.False(
            BackupSettings.Default(new SettingsLocation(Folder.Path, SettingsMode.User)).IsPortable
        );
    }

    /// <summary>Each folder in a root is a drive.</summary>
    private sealed class Drives(string root) : PassThroughTraits
    {
        public override string DriveOf(string path) =>
            Path.Combine(
                root,
                Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar)[0]
            );
    }
}

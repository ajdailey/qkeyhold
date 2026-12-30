using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>Opening and saving when nothing goes wrong, and what is refused.</summary>
public sealed class LocalStoreTests : StoreTest
{
    /// <summary>
    /// Otherwise the bits for the group of the old file would open the new one to the main group of the
    /// account, and those of an access list, its mask, too.
    /// </summary>
    [Fact]
    public async Task A_save_keeps_the_group_and_the_access_list()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses chgrp and setfacl of Linux.");
        var other = (await ChildTest.OutputAsync("id", ["-G"]))
            .Trim()
            .Split(' ')
            .ElementAtOrDefault(1);
        Assert.SkipWhen(other is null, "The account has one group, as in a container.");
        UnixMode.SkipUnlessKept(Home);
        await ChildTest.OutputAsync("chgrp", [other, FilePath]);
        UnixMode.Set(
            FilePath,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead
        );
        var hasLists = File.Exists("/usr/bin/setfacl");
        if (hasLists)
        {
            await UnixMode.SkipUnlessListsAreKeptAsync(Home);
            await ChildTest.OutputAsync("setfacl", ["-m", "u:0:rw,g::-", FilePath]);
        }
        var before = await AccessAsync();

        Is<SaveResult.Saved>(await SaveAsync(Store()));

        Assert.Equal(before, await AccessAsync());
        Assert.SkipUnless(hasLists, "No setfacl; only the group was compared.");

        async Task<string> AccessAsync() =>
            await ChildTest.OutputAsync("stat", ["-c", "%a %g", FilePath])
            + (hasLists ? await ChildTest.OutputAsync("getfacl", ["-cn", FilePath]) : "");
    }

    [Fact]
    public async Task A_save_replaces_the_file_and_keeps_the_old_version()
    {
        var store = Store();

        var saved = Is<SaveResult.Saved>(await SaveAsync(store));

        Assert.Equal(New, File.ReadAllText(FilePath));
        Assert.Equal([Old], Backups(store));
        Assert.Equal(["mock.kdbx"], Left());
        Assert.Equal(await StampAsync(store), saved.Stamp);
        // The next save starts from the stamp of this one.
        var next = await store.SaveAsync(
            Reference(store),
            new MockContent("third"),
            saved.Stamp,
            Cancel
        );
        Is<SaveResult.Saved>(next);
        Assert.Equal([New, Old], Backups(store));
    }

    [Fact]
    public async Task A_new_database_is_created_and_replaces_nothing()
    {
        var store = Store();
        var path = Path.Combine(Home, "new.kdbx");

        var first = await store.SaveAsync(
            Reference(store, path),
            new MockContent(New),
            null,
            Cancel
        );
        var second = await store.SaveAsync(
            Reference(store, path),
            new MockContent("other"),
            null,
            Cancel
        );

        Is<SaveResult.Saved>(first);
        Assert.Equal(new SaveResult.Failed(SaveError.Exists), second);
        Assert.Equal(New, File.ReadAllText(path));
        Assert.Equal(["mock.kdbx", "new.kdbx"], Left());
        Assert.Empty(Backups(store, path));
    }

    /// <summary>Another program creates the file after the last look at the place.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_file_that_appears_at_the_last_moment_is_not_replaced(bool isBareDrive)
    {
        Assert.SkipUnless(!isBareDrive || OperatingSystem.IsLinux(), "Uses the calls of Linux.");
        var store = Store(isBareDrive ? new BareDrive() : null);
        var path = Path.Combine(Home, "new.kdbx");
        store.Step = step =>
        {
            if (step == SaveStep.ComparedAgain && !File.Exists(path))
            {
                File.WriteAllText(path, Theirs);
            }
        };

        var result = await store.SaveAsync(
            Reference(store, path),
            new MockContent(New),
            null,
            Cancel
        );

        Assert.Equal(new SaveResult.Failed(SaveError.Exists), result);
        Assert.Equal(Theirs, File.ReadAllText(path));
        Assert.Equal(["mock.kdbx", "new.kdbx"], Left());
    }

    /// <summary>
    /// macOS lists a name with an accent in another Unicode form than it was written, and exFAT does not
    /// delete the file by that one. Every step has to use the name it was given.
    /// </summary>
    [Theory]
    [InlineData("Caf\u00e9")]
    [InlineData("Cafe\u0301")]
    public async Task A_name_with_an_accent_is_replaced_and_backed_up(string name)
    {
        var store = Store();
        var path = Path.Combine(Home, name + ".kdbx");
        var folder = store.BackupFolder(Reference(store, path));
        try
        {
            Is<SaveResult.Saved>(
                await store.SaveAsync(Reference(store, path), new MockContent(Old), null, Cancel)
            );
            folder = store.BackupFolder(Reference(store, path));
            Is<SaveResult.Saved>(await SaveAsync(store, "1", path));
            Is<SaveResult.Saved>(await SaveAsync(store, "2", path));

            Assert.Equal("2", File.ReadAllText(path));
            Assert.Equal(["1", Old], Backups(store, path));
            // With the database of every test and nothing of the saves.
            Assert.Equal(2, Left().Length);
        }
        finally
        {
            // The deletion of the whole folder goes by the names in the list.
            File.Delete(path);
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// A stick with FAT on macOS, or a mounted cloud, which can give a file another number at each question.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_drive_without_links_takes_a_new_database_and_its_backups(bool numbersChange)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses the calls of Linux.");
        var store = Store(new BareDrive(numbersChange: numbersChange));
        var path = Path.Combine(Home, "new.kdbx");

        var result = await store.SaveAsync(
            Reference(store, path),
            new MockContent(Old),
            null,
            Cancel
        );

        Is<SaveResult.Saved>(result);
        Is<SaveResult.Saved>(await SaveAsync(store, New, path));
        Assert.Equal(New, File.ReadAllText(path));
        Assert.Equal([Old], Backups(store, path));
        Assert.Equal(["mock.kdbx", "new.kdbx"], Left());
    }

    [Fact]
    public async Task What_cannot_be_opened_is_told_apart()
    {
        var store = Store(longest: 5);

        Assert.Equal(
            new LoadResult.Failed(LoadError.TooLarge),
            await store.OpenAsync(Reference(store), Cancel)
        );
        Assert.Equal(
            new LoadResult.Failed(LoadError.Missing),
            await store.OpenAsync(Reference(store, "missing.kdbx"), Cancel)
        );
        Assert.Throws<IOException>(() => Reference(store, Home));
    }

    [Fact]
    public async Task What_was_read_back_wrong_is_not_saved()
    {
        var store = Store();
        var stamp = await StampAsync(store);
        var damaged = new MockContent(New)
        {
            Writing = target =>
            {
                target.Seek(0, SeekOrigin.Begin);
                target.WriteByte((byte)'X');
            },
        };

        var result = await store.SaveAsync(Reference(store), damaged, stamp, Cancel);

        Assert.Equal(new SaveResult.Failed(SaveError.Incorrect), result);
        Assert.Equal(1, damaged.Checks);
        Unchanged(store);
    }

    [Theory]
    [InlineData(false, SaveError.DiskFull)]
    [InlineData(true, SaveError.TooLarge)]
    public async Task A_full_drive_and_a_limit_of_the_size_have_names(bool isLimit, SaveError error)
    {
        var store = Store();
        var content = new MockContent(New)
        {
            Writing = _ =>
                throw (
                    isLimit
                        ? new ArgumentOutOfRangeException(null, "mock")
                        : new IOException(
                            "mock",
                            OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28
                        )
                ),
        };

        var result = await store.SaveAsync(
            Reference(store),
            content,
            await StampAsync(store),
            Cancel
        );

        Assert.Equal(new SaveResult.Failed(error), result);
        Unchanged(store);
    }

    [Fact]
    public async Task A_link_stays_and_its_target_is_replaced()
    {
        var store = Store();
        var links = Directory.CreateDirectory(Folder.File("links")).FullName;
        var link = Path.Combine(links, "link.kdbx");
        Links.ToFile(link, FilePath);

        Is<SaveResult.Saved>(await SaveAsync(store, New, link));

        Assert.Equal(FilePath, new FileInfo(link).LinkTarget);
        Assert.Equal(New, File.ReadAllText(FilePath));
        Assert.Single(Directory.GetFileSystemEntries(links));
        // Both paths name one database.
        Assert.Equal([Old], Backups(store));
        Assert.Equal([Old], Backups(store, link));
    }

    /// <summary>The link leads elsewhere by the time of the move.</summary>
    [Fact]
    public async Task A_link_that_changed_meanwhile_stops_the_save()
    {
        var store = Store();
        var link = Path.Combine(Home, "link.kdbx");
        var other = Path.Combine(Home, "other.kdbx");
        File.WriteAllText(other, Old);
        Links.ToFile(link, FilePath);
        store.Step = step =>
        {
            if (step == SaveStep.RightsCopied)
            {
                File.Delete(link);
                Links.ToFile(link, other);
            }
        };

        Assert.Equal(new SaveResult.Changed(false), await SaveAsync(store, New, link));

        Assert.Equal(Old, File.ReadAllText(FilePath));
        Assert.Equal(Old, File.ReadAllText(other));
    }

    [Fact]
    public async Task A_read_only_file_is_not_replaced()
    {
        SkipForRoot();
        if (!OperatingSystem.IsWindows())
        {
            UnixMode.SkipUnlessKept(Home);
        }
        var store = Store();
        var file = new FileInfo(FilePath) { IsReadOnly = true };
        try
        {
            Assert.Equal(new SaveResult.Failed(SaveError.ReadOnly), await SaveAsync(store));
        }
        finally
        {
            file.IsReadOnly = false;
        }
        Unchanged(store);
    }

    [Fact]
    public async Task A_read_only_folder_is_named()
    {
        SkipForRoot();
        UnixMode.SkipUnlessKept(Home);
        var store = Store();
        var mode = UnixMode.Of(Home);
        UnixMode.Set(Home, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.Equal(new SaveResult.Failed(SaveError.FolderReadOnly), await SaveAsync(store));
        }
        finally
        {
            UnixMode.Set(Home, mode);
        }
        Unchanged(store);
    }

    /// <summary>The mode here; <c>WindowsAccessTests</c> has the access list.</summary>
    [Fact]
    public async Task The_new_version_has_the_rights_of_the_old_one()
    {
        UnixMode.SkipUnlessKept(Home);
        const UnixFileMode shared =
            UnixFileMode.UserRead
            | UnixFileMode.UserWrite
            | UnixFileMode.GroupRead
            | UnixFileMode.GroupWrite;
        const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        UnixMode.Set(FilePath, shared);
        var store = Store();
        UnixFileMode? temporary = null;
        store.Step = step =>
        {
            if (step == SaveStep.Written)
            {
                temporary = UnixMode.Of(Directory.GetFiles(Home, "*.tmp").Single());
            }
        };

        Is<SaveResult.Saved>(await SaveAsync(store));

        Assert.Equal(ownerOnly, temporary);
        Assert.Equal(shared, UnixMode.Of(FilePath));
        var backup = Assert.Single(store.ListBackups(Reference(store)));
        Assert.Equal(ownerOnly, UnixMode.Of(backup.Path));
        Assert.Equal(
            ownerOnly | UnixFileMode.UserExecute,
            UnixMode.Of(Path.GetDirectoryName(backup.Path)!)
        );
    }

    [Fact]
    public async Task Nothing_of_another_store_is_accepted()
    {
        var store = Store();
        var stamp = await StampAsync(store);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.OpenAsync(new OtherReference(), Cancel)
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.SaveAsync(Reference(store), new MockContent(New), new OtherStamp(), Cancel)
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.SaveAsync(new OtherReference(), new MockContent(New), stamp, Cancel)
        );
        Assert.Equal("mock.kdbx", Reference(store).Name);
        Assert.Equal("(database)", Reference(store).ToString());
    }

    private static void SkipForRoot() =>
        Assert.SkipWhen(
            !OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess,
            "Root may write everything."
        );

    private void Unchanged(LocalStore store)
    {
        Assert.Equal(Old, File.ReadAllText(FilePath));
        Assert.Equal(["mock.kdbx"], Left());
        Assert.Empty(Backups(store));
    }

    private sealed class OtherReference : DatabaseReference
    {
        public override string Name => "mock";
    }

    private sealed record OtherStamp : DatabaseStamp
    {
        public override bool HasSameContent(DatabaseStamp other) => false;
    }

    /// <summary>The database was replaced by a link that leads to itself.</summary>
    [Fact]
    public async Task A_path_that_cannot_be_followed_cannot_be_read()
    {
        var store = Store();
        var stamp = await StampAsync(store);
        File.Delete(FilePath);
        Links.ToFile(FilePath, FilePath);

        Assert.Equal(
            new VersionResult.Unreadable(),
            await store.LookAsync(Reference(store), [stamp], Cancel)
        );
    }
}

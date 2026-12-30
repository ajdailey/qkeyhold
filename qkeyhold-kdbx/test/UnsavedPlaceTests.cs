using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>How far a session trusts the place and the version that a recovery file names.</summary>
public sealed class UnsavedPlaceTests : RecoveryTest
{
    /// <summary>
    /// Who has the old password can make such a file for the present version, which needs no password to
    /// read its hash.
    /// </summary>
    [Fact]
    public async Task With_an_old_key_the_version_in_a_note_does_not_count()
    {
        await CreateAsync();
        var old = Folder.File("old.kdbx");
        File.Copy(FilePath, old);
        using (var session = await OpenAsync())
        using (var other = new SecretText(Other))
        {
            await session.ChangeKeyAsync(other, null, null, false, Cancel);
        }
        await WriteAsync(old, FilePath);

        using var recovered = Opened(await OpenOrphanAsync());

        Assert.Equal("mock.kdbx", recovered.Reference.Name);
        Assert.Equal(new SaveResult.Changed(false), await recovered.SaveAsync(false, Cancel));
        using var present = await OpenAsync(Other);
        Assert.Empty(Titles(present));
    }

    /// <summary>The same file with the present key is what the program itself leaves.</summary>
    [Fact]
    public async Task With_the_present_key_the_version_in_a_note_counts()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();

        using var recovered = Opened(await OpenOrphanAsync());

        Assert.IsType<SaveResult.Saved>(await recovered.SaveAsync(false, Cancel));
        Assert.Empty(Files());
    }

    /// <summary>
    /// Windows contacts the computer in a path and offers it the sign-in of the account, already for a
    /// question about the folder.
    /// </summary>
    [Fact]
    public async Task A_place_on_the_network_is_not_touched_without_the_user()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        List<string> touched = [];
        var os = new HookedTraits
        {
            Network = path => path == FilePath,
            BeforeFolderId = touched.Add,
            BeforeOpen = path =>
            {
                if (!path.StartsWith(RecoveryPath, StringComparison.Ordinal))
                {
                    touched.Add(path);
                }
            },
        };
        List<DerivedKey> keys = [];
        Reader.After = opened => keys.Add(opened.Key);

        var result = await OpenOrphanAsync(services: With(os));

        Assert.Equal("mock.kdbx", Assert.IsType<SessionResult.OnNetwork>(result).Place.Name);
        Assert.Empty(touched);
        Assert.True(IsCleared(Assert.Single(keys)));
        Reader.After = null;
        // The file is free for the next call.
        using var recovered = Opened(await OpenOrphanAsync(services: With(os), usesNetwork: true));
        Assert.Equal(["one"], Titles(recovered));
        Assert.NotEmpty(touched);
    }

    /// <summary>Anybody can put a file beside a database.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task No_note_makes_the_program_touch_its_place(bool isKept)
    {
        await CreateAsync();
        Directory.CreateDirectory(Folder.File("elsewhere"));
        var place = Path.Combine(Folder.File("elsewhere"), "theirs.kdbx");
        File.Copy(FilePath, place);
        await WriteAsync(FilePath, place);
        if (isKept)
        {
            File.Move(Files()[0], Folder.File(Kept));
            File.SetLastWriteTimeUtc(Folder.File(Kept), DateTime.UtcNow.AddHours(-1));
        }
        List<string> touched = [];
        var os = new HookedTraits { BeforeFolderId = touched.Add, BeforeOpen = touched.Add };
        using var session = await OpenAsync(services: With(os));

        using var version = await OneAsync(session);
        using var recovered = Opened(await UnsavedVersions.OpenAsync(session, version, Cancel));

        Assert.NotEmpty(touched);
        Assert.DoesNotContain(touched, path =>
            path.Contains("elsewhere", StringComparison.Ordinal)
        );
        // It is shown all the same.
        Assert.Equal(isKept ? null : "theirs.kdbx", version.Source?.Name);
        Assert.Equal("mock.kdbx", recovered.Reference.Name);
        // Nor does it go out with a later save.
        Assert.Null(recovered.Database.TakeNote());
    }

    /// <summary>A place that cannot be followed is one more reason to open the edits.</summary>
    [Theory]
    [InlineData("folder")]
    [InlineData("circle")]
    [InlineData("gone")]
    public async Task A_place_without_a_database_does_not_keep_the_edits(string what)
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        File.Delete(FilePath);
        if (what == "folder")
        {
            Directory.CreateDirectory(FilePath);
        }
        else if (what == "circle")
        {
            Links.ToFile(FilePath, FilePath);
        }

        using var recovered = Opened(await OpenOrphanAsync());

        Assert.Equal(["one"], Titles(recovered));
        Assert.True(recovered.HasUnsavedChanges);
        Assert.IsNotType<SaveResult.Saved>(await recovered.SaveAsync(false, Cancel));
        Assert.Equal(new LockResult.Kept(), await recovered.LockAsync());
    }

    /// <summary>What was opened is cleared when no session comes of it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failure_after_the_file_was_opened_leaves_no_key(bool isAlone)
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        using var session = await OpenAsync();
        var version = isAlone ? null : await OneAsync(session);
        List<OpenResult.Opened> opened = [];
        Reader.After = opened.Add;
        var broken = new BrokenStore(Store);
        using var other = await OpenAsync(services: Services with { Store = broken });
        opened.Clear();

        await Assert.ThrowsAsync<NotSupportedException>(async () =>
        {
            if (version is null)
            {
                await OpenOrphanAsync(services: Services with { Store = broken });
            }
            else
            {
                await UnsavedVersions.OpenAsync(other, version, Cancel);
            }
        });

        var one = Assert.Single(opened);
        Assert.True(IsCleared(one.Key));
        Assert.True(((KdbxDatabase)one.Database).IsClosed);
        version?.Dispose();
        Reader.After = null;
        Assert.Single(await FindAsync());
    }

    /// <summary>A file that is not there any more is no damage.</summary>
    [Fact]
    public async Task A_file_that_is_gone_or_held_says_so()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        var orphan = Assert.Single(Recovery.FindOrphans().Files);
        var path = Files()[0];
        using var password = new SecretText(Fixture.Password);
        using (
            File.Open(
                Path.ChangeExtension(path, ".lock"),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None
            )
        )
        {
            Assert.Equal(LoadError.Busy, await ErrorAsync());
        }
        File.Delete(path);
        Assert.Equal(LoadError.Missing, await ErrorAsync());

        async Task<LoadError> ErrorAsync() =>
            Assert
                .IsType<SessionResult.NotLoaded>(
                    await UnsavedVersions.OpenAsync(
                        Services,
                        orphan,
                        Store.Refer(FilePath, Folder.Path),
                        password,
                        null,
                        KeyDerivationLimits.Default,
                        false,
                        Cancel
                    )
                )
                .Error;
    }

    /// <summary>The user decides later, and the drive can be away by then.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_version_that_cannot_be_read_any_more_is_a_result(bool isKept)
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        if (isKept)
        {
            File.Move(Files()[0], Folder.File(Kept));
            File.SetLastWriteTimeUtc(Folder.File(Kept), DateTime.UtcNow.AddHours(-1));
        }
        using var session = await OpenAsync();
        using var version = await OneAsync(session);
        File.Delete(isKept ? Folder.File(Kept) : Files()[0]);

        Assert.Equal(
            new SessionResult.NotLoaded(LoadError.Unreadable),
            await UnsavedVersions.OpenAsync(session, version, Cancel)
        );
    }

    /// <summary>Writes a recovery file from one database, with a note for the version of another.</summary>
    private async Task WriteAsync(string from, string place)
    {
        using var session = await OpenAsync(at: Store.Refer(from, Folder.Path));
        AddEntry(session, "theirs");
        var reference = Store.Refer(place, Folder.Path);
        var loaded = Assert.IsType<LoadResult.Loaded>(await Store.OpenAsync(reference, Cancel));
        loaded.Content.Dispose();
        using var copy = session.Database.Snapshot(
            RecoveryNote.Text(Store, reference, loaded.Stamp, DateTimeOffset.UtcNow)
        )!;
        Directory.CreateDirectory(RecoveryPath);
        using var file = File.Create(Path.Combine(RecoveryPath, $"{new string('a', 32)}.kdbx"));
        Assert.IsType<WriteResult.Written>(
            Writer.Write(copy, file, session.State.Key, true, Cancel)
        );
    }

    /// <summary>A store with a defect at the end of the work.</summary>
    private sealed class BrokenStore(LocalStore store) : PassThroughStore(store)
    {
        public override DatabaseStamp Locate(DatabaseReference database, DatabaseStamp stamp) =>
            throw new NotSupportedException("mock");
    }
}

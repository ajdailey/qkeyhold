using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>The drive goes away during a save. No version is lost, and nothing is taken for a missing file.</summary>
public sealed class DriveAwayTests : InDoubtTest
{
    /// <summary>Where the folder of the database is while its drive is away.</summary>
    private string Away => Folder.File("away");

    /// <summary>
    /// A replacement that is a deletion and a rename stops between the two, and the drive goes away then or
    /// during the second move. It is back for the cleanup.
    /// </summary>
    [Theory]
    [InlineData(false, 5)]
    [InlineData(false, 0)]
    [InlineData(true, 5)]
    [InlineData(true, 0)]
    public async Task A_drive_that_goes_away_costs_no_version(bool isLate, int backups)
    {
        var os = new FailingDrive(FilePath)
        {
            Replacing = () =>
            {
                File.Delete(FilePath);
                Leave(!isLate);
            },
            Naming = _ => Leave(isLate),
            Deleting = () => Return(),
        };
        var store = Store(os, backups);

        var result = Is<SaveResult.Unknown>(await SaveAsync(store));

        Return();
        Assert.Equal(backups == 0 ? [] : [Old], Backups(store));
        // The drive did not answer, so the name is that of the move.
        Assert.Matches(@"^~qkeyhold-unsaved-[0-9a-f]{16}\.tmp$", result.Kept!.Name);
        await IsKeptAsync(result.Kept.Name);
    }

    /// <summary>The second move was made and only its answer was lost.</summary>
    [Fact]
    public async Task A_move_without_an_answer_is_unknown()
    {
        var os = new FailingDrive(FilePath)
        {
            Replacing = () => File.Delete(FilePath),
            Naming = source =>
            {
                File.Move(source, FilePath);
                Leave(true);
            },
        };

        Is<SaveResult.Unknown>(await SaveAsync(Store(os)));

        Return();
        Assert.Equal(New, File.ReadAllText(FilePath));
        Assert.Equal(["mock.kdbx"], Left());
    }

    [Fact]
    public async Task A_new_database_on_a_drive_that_goes_away_is_kept()
    {
        var path = Path.Combine(Home, "new.kdbx");
        var os = new FailingDrive(path) { Naming = _ => Leave(true) };
        var store = Store(os);

        var result = Is<SaveResult.Unknown>(
            await store.SaveAsync(Reference(store, path), new MockContent(New), null, Cancel)
        );

        Return();
        Assert.Equal(New, File.ReadAllText(Path.Combine(Home, result.Kept!.Name)));
    }

    /// <summary>
    /// A stick is pulled out right after the move. Its folder is gone, or the empty one it was mounted on
    /// shows.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_drive_that_was_pulled_out_is_no_missing_database(bool isNew, bool isEmpty)
    {
        var path = isNew ? Path.Combine(Home, "new.kdbx") : FilePath;
        var os = new FailingDrive(path) { Replacing = Pull, Naming = _ => Pull() };
        var store = Store(os);
        var stamp = isNew ? null : await StampAsync(store);

        var result = Is<SaveResult.Unknown>(
            await store.SaveAsync(Reference(store, path), new MockContent(New), stamp, Cancel)
        );

        Assert.IsType<VersionResult.Unreadable>(
            await store.LookAsync(Reference(store, path), [result.Written], Cancel)
        );
        if (isEmpty)
        {
            Directory.Delete(Home);
        }
        Return();
        Assert.Equal(
            isNew ? new VersionResult.Other(true) : new VersionResult.Other(false),
            await store.LookAsync(Reference(store, path), [result.Written], Cancel)
        );
        Assert.Equal(New, File.ReadAllText(Path.Combine(Home, result.Kept!.Name)));

        void Pull()
        {
            Leave(true);
            if (isEmpty)
            {
                Directory.CreateDirectory(Home);
            }
        }
    }

    /// <summary>
    /// What Windows says about a drive that is gone, and a fault of any other one. The drive is back for the
    /// cleanup, which must delete nothing.
    /// </summary>
    [Theory]
    [InlineData(3, true)]
    [InlineData(3, false)]
    [InlineData(5, false)]
    [InlineData(21, false)]
    [InlineData(55, false)]
    [InlineData(64, false)]
    [InlineData(1167, true)]
    [InlineData(1167, false)]
    public async Task A_drive_that_answers_with_an_error_is_no_missing_database(
        int number,
        bool isNew
    )
    {
        var path = isNew ? Path.Combine(Home, "new.kdbx") : FilePath;
        var isAway = false;
        var os = new FailingDrive(path)
        {
            Replacing = () => isAway = true,
            Naming = _ => isAway = true,
            Opening = _ =>
                !isAway ? null
                : number == 3 ? new DirectoryNotFoundException("mock")
                : number == 5 ? new UnauthorizedAccessException("mock")
                : new IOException("mock", unchecked((int)0x80070000) | number),
            HasFolder = () => !isAway,
        };
        var store = Store(os);
        var stamp = isNew ? null : await StampAsync(store);

        var result = Is<SaveResult.Unknown>(
            await store.SaveAsync(Reference(store, path), new MockContent(New), stamp, Cancel)
        );

        Assert.IsType<VersionResult.Unreadable>(
            await store.LookAsync(Reference(store, path), [result.Written], Cancel)
        );
        isAway = false;
        Assert.Equal(New, File.ReadAllText(Path.Combine(Home, result.Kept!.Name)));
        Assert.Equal(isNew ? [] : [Old], Backups(store, path));
    }

    /// <summary>The drive is back right after the file was not found, so that proves nothing.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_drive_that_is_back_at_once_is_no_missing_database(bool isNew)
    {
        var path = isNew ? Path.Combine(Home, "new.kdbx") : FilePath;
        var isAway = false;
        var os = new FailingDrive(path)
        {
            Replacing = () => isAway = true,
            Naming = _ => isAway = true,
            Opening = _ =>
            {
                var failure = isAway ? new DirectoryNotFoundException("mock") : null;
                isAway = false;
                return failure;
            },
            HasFolder = () => !isAway,
        };
        var store = Store(os);
        var stamp = isNew ? null : await StampAsync(store);

        Is<SaveResult.Unknown>(
            await store.SaveAsync(Reference(store, path), new MockContent(New), stamp, Cancel)
        );
    }

    /// <summary>The user pulls out the stick and then saves. Another program removed nothing.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_save_without_the_drive_reports_no_missing_database(bool isEmpty)
    {
        var store = Store();
        var stamp = await StampAsync(store);
        Leave(true);
        if (isEmpty)
        {
            Directory.CreateDirectory(Home);
        }

        var result = await store.SaveAsync(Reference(store), new MockContent(New), stamp, Cancel);

        Assert.Equal(new SaveResult.Failed(SaveError.Failed), result);
    }

    /// <summary>The drive goes away: the folder is not there, and nothing in it can be opened.</summary>
    private void Leave(bool isDue)
    {
        if (isDue && !Directory.Exists(Away))
        {
            Directory.Move(Home, Away);
        }
    }

    private void Return()
    {
        if (Directory.Exists(Away))
        {
            Directory.Move(Away, Home);
        }
    }
}

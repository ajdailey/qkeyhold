using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>
/// The move fails, and the old version may be gone. The new version is deleted only when a look proves that
/// one of the two has the name.
/// </summary>
public sealed class SaveInDoubtTests : InDoubtTest
{
    /// <summary>Nothing has the name before and after, so nothing is lost and nothing stays.</summary>
    [Fact]
    public async Task A_new_database_that_gets_no_name_leaves_nothing()
    {
        var path = Path.Combine(Home, "new.kdbx");
        var store = Store(new FailingDrive(path) { Naming = _ => { } });

        Assert.Equal(
            new SaveResult.Failed(SaveError.Failed),
            await store.SaveAsync(Reference(store, path), new MockContent(New), null, Cancel)
        );

        Assert.Equal(["mock.kdbx"], Left());
    }

    /// <summary>The file cannot be read any more, but the old version is in place.</summary>
    [Fact]
    public async Task A_file_that_cannot_be_read_after_the_move_is_unknown()
    {
        var isClosed = false;
        var os = new FailingDrive(FilePath)
        {
            Replacing = () => isClosed = true,
            Opening = path =>
                isClosed && path == FilePath ? new UnauthorizedAccessException("mock") : null,
        };
        var store = Store(os);

        var result = Is<SaveResult.Unknown>(await SaveAsync(store));

        isClosed = false;
        Assert.Equal(Old, File.ReadAllText(FilePath));
        Assert.Equal([Old], Backups(store));
        await IsKeptAsync(result.Kept!.Name);
    }

    /// <summary>
    /// The name has something else after the move failed: half a copy, or the version of another program.
    /// Nothing tells the two apart.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_third_content_under_the_name_costs_no_version(bool isHeld)
    {
        var os = new FailingDrive(FilePath)
        {
            Replacing = () =>
            {
                File.WriteAllText(FilePath, Theirs);
                if (isHeld)
                {
                    throw PassThroughTraits.Held();
                }
            },
        };
        var store = Store(os);

        var result = Is<SaveResult.KeptAside>(await SaveAsync(store));

        Assert.Equal(Theirs, File.ReadAllText(FilePath));
        Assert.Equal([Old], Backups(store));
        Assert.Matches(@"^qkeyhold-unsaved-[0-9a-f]{16}\.kdbx$", result.Database.Name);
        await IsKeptAsync(result.Database.Name);
    }

    /// <summary>The new version can get no name for the user, or gets it without an answer.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_kept_file_that_is_not_renamed_is_named_as_it_is(bool isRenamed)
    {
        var os = new FailingDrive(FilePath)
        {
            Replacing = () => File.WriteAllText(FilePath, Theirs),
            Showing = (source, target) =>
            {
                if (isRenamed)
                {
                    File.Move(source, target);
                }
            },
        };

        var result = Is<SaveResult.KeptAside>(await SaveAsync(Store(os)));

        Assert.EndsWith(
            isRenamed ? ".kdbx" : ".tmp",
            result.Database.Name,
            StringComparison.Ordinal
        );
        await IsKeptAsync(result.Database.Name);
    }

    /// <summary>What happens to the file after the first move failed and the old version was seen.</summary>
    public enum Later
    {
        IsMoved,
        Disappears,
        IsWritten,
    }

    /// <summary>
    /// A drive can make a move after it reported a failure, so no later look forgets that one was tried.
    /// </summary>
    [Theory]
    [InlineData(Later.IsMoved, 5)]
    [InlineData(Later.IsMoved, 0)]
    [InlineData(Later.Disappears, 5)]
    [InlineData(Later.Disappears, 0)]
    [InlineData(Later.IsWritten, 5)]
    public async Task A_move_that_was_tried_is_not_forgotten(Later what, int backups)
    {
        var copies = 0;
        var os = new FailingDrive(FilePath) { Replacing = () => throw PassThroughTraits.Held() };
        var store = Store(os, backups);
        store.Step = step =>
        {
            // The first copy is made before the backup, the second before the first move.
            if (step != SaveStep.RightsCopied || ++copies != 3)
            {
                return;
            }
            switch (what)
            {
                case Later.IsMoved:
                    var kept = Directory.GetFiles(Home, "~qkeyhold-unsaved-*").Single();
                    File.Move(kept, FilePath, overwrite: true);
                    break;
                case Later.Disappears:
                    File.Delete(FilePath);
                    break;
                default:
                    File.WriteAllText(FilePath, Theirs);
                    break;
            }
        };

        var result = await SaveAsync(store);

        Assert.Equal(backups == 0 ? [] : [Old], Backups(store));
        if (what == Later.IsWritten)
        {
            Assert.Equal(Theirs, File.ReadAllText(FilePath));
            await IsKeptAsync(Is<SaveResult.KeptAside>(result).Database.Name);
            return;
        }
        Is<SaveResult.Saved>(result);
        Assert.Equal(New, File.ReadAllText(FilePath));
        Assert.Equal(["mock.kdbx"], Left());
    }

    /// <summary>The same between the later look and the copy of the rights, which then fails.</summary>
    [Fact]
    public async Task A_move_that_was_tried_is_not_forgotten_by_the_rights()
    {
        var os = new FailingDrive(FilePath)
        {
            Replacing = () => throw PassThroughTraits.Held(),
            Copying = copies =>
            {
                if (copies == 2)
                {
                    File.Delete(FilePath);
                }
            },
        };

        Is<SaveResult.Saved>(await SaveAsync(Store(os, backups: 0)));

        Assert.Equal(New, File.ReadAllText(FilePath));
        Assert.Equal(["mock.kdbx"], Left());
    }

    /// <summary>The result names what failed last, not the holder of before.</summary>
    [Fact]
    public async Task Rights_that_are_refused_after_a_move_are_the_reason()
    {
        Clock.Step = LocalTarget.Limit / 2;
        var os = new FailingDrive(FilePath)
        {
            Replacing = () => throw PassThroughTraits.Held(),
            Copying = copies =>
            {
                if (copies >= 2)
                {
                    throw new UnauthorizedAccessException("mock");
                }
            },
        };
        var store = Store(os);

        Assert.Equal(new SaveResult.Failed(SaveError.RightsNotCopied), await SaveAsync(store));

        Assert.Equal(Old, File.ReadAllText(FilePath));
        Assert.Equal(["mock.kdbx"], Left());
        Assert.Empty(Backups(store));
    }

    /// <summary>
    /// The drive refuses the move for a fault, and another program gives the name to its file: with the
    /// answer or before a second try, which is refused for the name.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_database_that_may_be_moved_is_kept(bool isSecond)
    {
        var path = Path.Combine(Home, "new.kdbx");
        var tries = 0;
        var os = new FailingDrive(path)
        {
            Naming = source =>
            {
                if (isSecond && ++tries == 1)
                {
                    throw PassThroughTraits.Held();
                }
                File.WriteAllText(path, Theirs);
                if (isSecond)
                {
                    OsTraits.Current.MoveNewFile(source, path, TimeSpan.Zero);
                }
            },
        };
        var store = Store(os);

        var result = Is<SaveResult.KeptAside>(
            await store.SaveAsync(Reference(store, path), new MockContent(New), null, Cancel)
        );

        Assert.Equal(Theirs, File.ReadAllText(path));
        Assert.Equal(New, File.ReadAllText(Path.Combine(Home, result.Database.Name)));
    }

    /// <summary>The first move was made, its answer was lost, and another program took the file away.</summary>
    [Fact]
    public async Task A_version_that_was_in_place_is_not_looked_for()
    {
        var os = new FailingDrive(FilePath);
        os.Replacing = () =>
        {
            File.Delete(Directory.GetFiles(Home, "~qkeyhold-unsaved-*").Single());
            File.Delete(FilePath);
        };
        var store = Store(os);

        Assert.Equal(new SaveResult.Changed(true), await SaveAsync(store));

        Assert.Equal([Old], Backups(store));
    }

    /// <summary>A drive whose replacement is a deletion and a rename stops between the two.</summary>
    [Theory]
    [InlineData(false, 5)]
    [InlineData(false, 0)]
    [InlineData(true, 5)]
    [InlineData(true, 0)]
    public async Task A_replacement_that_stops_half_way_keeps_the_new_version(
        bool refusesNames,
        int backups
    )
    {
        var store = Store(new HalfWay(FilePath, refusesNames), backups);

        var result = await SaveAsync(store);

        string kept;
        if (refusesNames)
        {
            var name = Is<SaveResult.KeptAside>(result).Database.Name;
            Assert.Equal([name], Left());
            kept = Path.Combine(Home, name);
        }
        else
        {
            Is<SaveResult.Saved>(result);
            Assert.Equal(["mock.kdbx"], Left());
            kept = FilePath;
        }
        Assert.Equal(New, File.ReadAllText(kept));
        Assert.Equal(backups == 0 ? [] : [Old], Backups(store));
        if (refusesNames)
        {
            await IsKeptAsync(Path.GetFileName(kept));
        }
    }

    /// <summary>Deletes the target, stops, and then can refuse to name any database.</summary>
    private sealed class HalfWay(string path, bool refusesNames) : PassThroughTraits
    {
        public override void ReplaceFile(string source, string target, TimeSpan patience)
        {
            File.Delete(target);
            throw new IOException("mock", 5);
        }

        public override void MoveNewFile(string source, string target, TimeSpan patience)
        {
            if (refusesNames && target == path)
            {
                throw new IOException("mock", 5);
            }
            base.MoveNewFile(source, target, patience);
        }
    }
}

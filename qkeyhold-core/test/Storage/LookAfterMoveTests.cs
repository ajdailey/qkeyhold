using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>
/// The look at the file after a move that failed: how long it takes, and what another time of the file means.
/// </summary>
public sealed class LookAfterMoveTests : InDoubtTest
{
    /// <summary>
    /// The file is held for good after the move. The look has one limit of time, and a shorter one after a
    /// cancel, or the end of the program would wait for it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_look_ends(bool isCanceled)
    {
        using var cancel = new CancellationTokenSource();
        var (isMoved, opened) = (false, 0);
        var os = new FailingDrive(FilePath)
        {
            Replacing = () =>
            {
                isMoved = true;
                Clock.Step = isCanceled ? TimeSpan.Zero : LocalTarget.Limit / 4;
                Clock.Rings = isCanceled;
                if (isCanceled)
                {
                    cancel.Cancel();
                }
            },
            Opening = path =>
            {
                if (!isMoved || path != FilePath)
                {
                    return null;
                }
                opened++;
                return PassThroughTraits.Held();
            },
        };
        var store = Store(os);
        var stamp = await StampAsync(store);

        var result = await store
            .SaveAsync(Reference(store), new MockContent(New), stamp, cancel.Token)
            .Bounded();

        Is<SaveResult.Unknown>(result);
        Assert.InRange(opened, 0, 5);
        Assert.Equal([Old], Backups(store));
    }

    /// <summary>
    /// A program sets the time of the file and changes nothing: once before the move, or on our own version
    /// after a move without an answer.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Another_time_alone_is_no_change(bool isMoved)
    {
        var os = new TouchedFile(FilePath, isMoved);
        var store = Store(os);
        var stamp = await StampAsync(store);
        os.Touches = 3;

        Is<SaveResult.Saved>(
            await store.SaveAsync(Reference(store), new MockContent(New), stamp, Cancel)
        );

        Assert.Equal(0, os.Touches);
        Assert.Equal(New, File.ReadAllText(FilePath));
        Assert.Equal([Old], Backups(store));
    }

    /// <summary>The drive makes the move while the last look computes the hash of what it read.</summary>
    [Fact]
    public async Task A_move_made_during_the_look_costs_no_backup()
    {
        var os = new TouchedFile(FilePath, false)
        {
            IsBusy = true,
            Late = () =>
            {
                if (Directory.GetFiles(Home, "~qkeyhold-unsaved-*") is [var kept])
                {
                    File.Move(kept, FilePath, overwrite: true);
                }
            },
        };
        var store = Store(os);
        var stamp = await StampAsync(store);

        await store.SaveAsync(Reference(store), new MockContent(New), stamp, Cancel);

        Assert.Equal(New, File.ReadAllText(FilePath));
        Assert.Equal([Old], Backups(store));
    }

    /// <summary>
    /// The first look was proof, a later one was canceled, and the file is gone since: the proof is void.
    /// </summary>
    [Fact]
    public async Task A_canceled_look_leaves_no_older_proof()
    {
        using var cancel = new CancellationTokenSource();
        var (copies, looks) = (0, 0);
        var os = new FailingDrive(FilePath)
        {
            Copying = made =>
            {
                copies = made + 1;
                if (copies == 2)
                {
                    // The look before counts no more, so the save looks again and waits.
                    File.SetLastWriteTimeUtc(FilePath, DateTime.UtcNow);
                }
            },
            Opening = path =>
            {
                if (path != FilePath || copies != 2 || ++looks != 2)
                {
                    return null;
                }
                File.Delete(FilePath);
                cancel.Cancel();
                return new OperationCanceledException(cancel.Token);
            },
        };
        var store = Store(os);
        var stamp = await StampAsync(store);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            store.SaveAsync(Reference(store), new MockContent(New), stamp, cancel.Token).Bounded()
        );

        Assert.Equal([Old], Backups(store));
    }

    /// <summary>After a move the content alone tells that the old version is in place.</summary>
    [Fact]
    public async Task A_time_that_keeps_changing_leaves_no_doubt()
    {
        var store = Store(new TouchedFile(FilePath, false) { IsBusy = true });

        Assert.Equal(new SaveResult.Failed(SaveError.Failed), await SaveAsync(store));

        Assert.Equal(["mock.kdbx"], Left());
        // The drive could have made the move after the look.
        Assert.Equal([Old], Backups(store));
    }

    /// <summary>
    /// Sets the time of the file each time it was read whole and is closed; can report a failure for the
    /// replacement it made.
    /// </summary>
    private sealed class TouchedFile(string path, bool failsMoves) : PassThroughTraits
    {
        internal int Touches { get; set; }

        /// <summary>Runs in place of a new time.</summary>
        internal Action? Late { get; init; }

        /// <summary>Whether no move is made and the time never stops changing afterwards.</summary>
        internal bool IsBusy { get; init; }

        public override FileStream OpenExisting(string file, FileAccess access, FileShare share)
        {
            var open = base.OpenExisting(file, access, share);
            open.Dispose();
            return file == path && access == FileAccess.Read
                ? new Touching(file, share, this)
                : base.OpenExisting(file, access, share);
        }

        public override void ReplaceFile(string source, string target, TimeSpan patience)
        {
            if (IsBusy)
            {
                Touches = int.MaxValue;
                throw new IOException("mock", 5);
            }
            base.ReplaceFile(source, target, patience);
            if (failsMoves)
            {
                Touches = 1;
                throw new IOException("mock", 5);
            }
        }

        private sealed class Touching(string file, FileShare share, TouchedFile owner)
            : FileStream(file, FileMode.Open, FileAccess.Read, share, 0)
        {
            public override async ValueTask DisposeAsync()
            {
                await base.DisposeAsync();
                if (owner.Touches > 0)
                {
                    owner.Touches--;
                    if (owner.Late is not null)
                    {
                        owner.Late();
                        return;
                    }
                    var written = File.GetLastWriteTimeUtc(Name);
                    File.SetLastWriteTimeUtc(Name, written.AddMinutes(1));
                }
                GC.SuppressFinalize(this);
            }
        }
    }
}

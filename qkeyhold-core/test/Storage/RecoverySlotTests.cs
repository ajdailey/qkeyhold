using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>Which file a place replaces or deletes, and what it says when the drive does not tell.</summary>
public sealed class RecoverySlotTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly ActingTraits _os = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private string Root => _folder.File("recovery");

    private string FilePath => Assert.Single(Directory.GetFiles(Root, "*.kdbx"));

    public void Dispose() => _folder.Dispose();

    /// <summary>A program that synchronizes a portable folder writes in place, which keeps the number.</summary>
    [Theory]
    [InlineData("length", true)]
    [InlineData("time", true)]
    [InlineData("length", false)]
    [InlineData("time", false)]
    public void Another_file_written_in_place_stays(string difference, bool hasNumbers)
    {
        _os.HasNumbers = hasNumbers;
        using var slot = Claim();
        Assert.Same(slot, Write(slot, "mine"));
        var path = FilePath;
        File.WriteAllText(path, difference == "length" ? "theirs" : "them");
        if (difference == "time")
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-1));
        }

        Assert.False(slot.IsInPlace);
        Assert.False(slot.CanReplace);
        Assert.False(slot.Remove());
        using var other = Write(slot, "newer");

        Assert.NotSame(slot, other);
        Assert.StartsWith("the", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Equal(2, Directory.GetFiles(Root, "*.kdbx").Length);
    }

    /// <summary>FAT and some network drives round the time once the file is closed.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_rounded_time_makes_no_other_file(bool hasNumbers)
    {
        _os.HasNumbers = hasNumbers;
        using var slot = Claim();
        Write(slot, "mine");
        Round();

        Assert.True(slot.IsInPlace);
        Assert.Same(slot, Write(slot, "newer"));
        Round();
        Assert.True(slot.Remove());

        Assert.Empty(Directory.GetFiles(Root, "*.kdbx"));

        void Round()
        {
            var time = File.GetLastWriteTimeUtc(FilePath);
            File.SetLastWriteTimeUtc(FilePath, time.AddTicks(-(time.Ticks % 20_000_000)));
        }
    }

    /// <summary>Another number is another file, however equal it looks.</summary>
    [Fact]
    public void A_file_with_another_number_stays()
    {
        using var slot = Claim();
        Write(slot, "mine");
        var path = FilePath;
        var time = File.GetLastWriteTimeUtc(path);
        // Beside the old one first, or the drive can give its number again.
        File.WriteAllText(_folder.File("theirs"), "them");
        File.SetLastWriteTimeUtc(_folder.File("theirs"), time);
        File.Move(_folder.File("theirs"), path, overwrite: true);

        Assert.False(slot.CanReplace);
        Assert.False(slot.Remove());

        Assert.Equal("them", File.ReadAllText(path));
    }

    /// <summary>Without locks another process can write while this one does.</summary>
    [Fact]
    public void A_file_that_comes_during_the_write_stays()
    {
        using var slot = Claim();
        Write(slot, "mine");
        var path = FilePath;

        using var other = slot.Write(
            stream =>
            {
                stream.Write("newer"u8);
                File.WriteAllText(path, "of another process");
            },
            Cancel
        );

        Assert.NotSame(slot, other);
        Assert.Equal("of another process", File.ReadAllText(path));
        Assert.True(other.IsInPlace);
    }

    /// <summary>The user is told that something is deleted, and the stick brings it back.</summary>
    [Fact]
    public void A_file_whose_drive_is_away_is_not_gone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Nobody can move the folder of an open file.");
        using var slot = Claim();
        Write(slot, "mine");
        Directory.Move(Root, _folder.File("away"));

        Assert.False(slot.Remove());
        // The empty folder where the drive was.
        Directory.CreateDirectory(Root);
        Assert.False(slot.Remove());
        Directory.Delete(Root);
        Directory.Move(_folder.File("away"), Root);

        Assert.True(slot.Remove());
        Assert.True(slot.Remove());
        Assert.Empty(Directory.GetFiles(Root, "*.kdbx"));
    }

    /// <summary>The drive goes or comes back between the questions for the lock and for the file.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_drive_that_changes_during_the_question_says_nothing(bool returns)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Nobody can move the folder of an open file.");
        using var slot = Claim();
        Write(slot, "mine");
        if (returns)
        {
            Directory.Move(Root, _folder.File("away"));
        }
        _os.AfterFileId = () =>
        {
            _os.AfterFileId = null;
            if (returns)
            {
                Directory.Move(_folder.File("away"), Root);
                // Not seen either.
                File.Move(FilePath, _folder.File("hidden"));
            }
            else
            {
                Directory.Move(Root, _folder.File("away"));
            }
        };

        Assert.False(slot.Remove());
    }

    /// <summary>What nobody has read can have other edits, so it is not the file to delete later.</summary>
    [Fact]
    public async Task A_file_that_is_replaced_after_the_read_is_not_the_one_that_was_read()
    {
        using (var made = Claim())
        {
            Write(made, "mine");
        }
        var path = FilePath;
        using var slot = Folder().Take(Assert.Single(Folder().FindOrphans().Files), out _)!;
        _os.AfterClose = closed =>
        {
            if (closed == path)
            {
                _os.AfterClose = null;
                File.WriteAllText(_folder.File("theirs"), "theirs");
                File.Move(_folder.File("theirs"), path, overwrite: true);
            }
        };

        using (var content = await slot.ReadAsync(Cancel))
        {
            Assert.Equal("mine", Encoding.UTF8.GetString(content.Memory.Span));
        }

        Assert.Null(_os.AfterClose);
        Assert.False(slot.Remove());
        Assert.Equal("theirs", File.ReadAllText(path));
    }

    /// <summary>
    /// Another session takes the file as soon as the lock is free, deletes it and goes on with the place. Its
    /// lock file is not deleted under it.
    /// </summary>
    [Fact]
    public void The_lock_file_of_the_next_session_stays()
    {
        var slot = Claim();
        Write(slot, "mine");
        var (path, held) = (FilePath, Assert.Single(Directory.GetFiles(Root, "*.lock")));
        _os.AfterClose = closed =>
        {
            if (closed == held)
            {
                _os.AfterClose = null;
                File.Delete(path);
            }
        };

        slot.Dispose();

        Assert.Null(_os.AfterClose);
        Assert.True(File.Exists(held));
    }

    private RecoveryFolder Folder() =>
        new(
            new RecoverySettings(Root, TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(4)),
            _os,
            NullLogger.Instance
        );

    private RecoverySlot Claim() => Folder().Claim();

    private static RecoverySlot Write(RecoverySlot slot, string text) =>
        slot.Write(stream => stream.Write(Encoding.UTF8.GetBytes(text)), Cancel);

    /// <summary>The system, with something of the test after some of its calls.</summary>
    private sealed class ActingTraits : PassThroughTraits
    {
        internal bool HasNumbers { get; set; } = true;
        internal Action? AfterFileId { get; set; }

        /// <summary>Gets the path of a file that was just closed.</summary>
        internal Action<string>? AfterClose { get; set; }

        public override string? FileId(string path)
        {
            var id = base.FileId(path);
            AfterFileId?.Invoke();
            return id is null || HasNumbers ? id : "";
        }

        public override FileStream OpenExisting(string path, FileAccess access, FileShare share) =>
            access == FileAccess.Read
                ? new ActingFile(path, new FileStreamOptions { Share = share }, () =>
                    AfterClose?.Invoke(path)
                )
                : base.OpenExisting(path, access, share);

        public override FileStream OpenOwnerOnly(string path, FileStreamOptions options) =>
            new ActingFile(path, options, () => AfterClose?.Invoke(path));
    }

    private sealed class ActingFile(string path, FileStreamOptions options, Action after)
        : FileStream(path, options)
    {
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                after();
            }
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            after();
        }
    }
}

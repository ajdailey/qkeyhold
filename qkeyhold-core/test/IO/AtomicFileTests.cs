using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.IO;

public sealed class AtomicFileTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void The_text_replaces_the_file_and_no_temporary_file_stays()
    {
        var path = _folder.File("new", "a.conf");

        AtomicFile.Write(path, "one", OsTraits.Current);
        AtomicFile.Write(path, "two", OsTraits.Current);

        Assert.Equal("two", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(_folder.File("new")));
    }

    [Fact]
    public void A_link_under_a_guessed_temporary_name_is_not_followed()
    {
        var victim = _folder.File("victim");
        File.WriteAllText(victim, "old");
        var path = _folder.File("a.conf");
        Links.ToFile($"{path}.{Environment.ProcessId}.tmp", victim);

        AtomicFile.Write(path, "new", OsTraits.Current);

        Assert.Equal("old", File.ReadAllText(victim));
        Assert.Null(new FileInfo(path).LinkTarget);
    }

    /// <summary>The same kind of exception means a size limit when our own write throws it.</summary>
    [Fact]
    public void A_fault_of_the_caller_is_not_taken_for_a_size_limit()
    {
        var path = _folder.File("a.conf");
        File.WriteAllText(path, "old");
        var fault = new ArgumentOutOfRangeException("mock");

        var failure = Assert.Throws<ArgumentOutOfRangeException>(() =>
            AtomicFile.Write(
                path,
                _ => throw fault,
                OsTraits.Current,
                TestContext.Current.CancellationToken
            )
        );

        Assert.Same(fault, failure);
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(_folder.Path));
    }

    [Fact]
    public void A_failed_replacement_leaves_no_temporary_file()
    {
        var path = _folder.File("occupied");
        Directory.CreateDirectory(path);

        Assert.ThrowsAny<Exception>(() => AtomicFile.Write(path, "new", OsTraits.Current));

        Assert.Empty(Directory.GetFiles(_folder.Path));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Content_that_fails_or_is_canceled_leaves_the_old_file_and_nothing_else(bool cancels)
    {
        var path = _folder.File("a.csv");
        File.WriteAllText(path, "old");
        using var stop = new CancellationTokenSource();

        Assert.ThrowsAny<Exception>(() =>
            AtomicFile.WriteWithFolderAccess(
                path,
                stream =>
                {
                    stream.Write(new byte[100_000]);
                    if (!cancels)
                    {
                        throw new IOException("mock: the drive is full");
                    }
                    // After the last byte, so only the check before the move is left.
                    stop.Cancel();
                },
                OsTraits.Current,
                stop.Token
            )
        );

        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(_folder.Path));
    }

    [Fact]
    public void Content_from_a_writer_replaces_the_file_and_makes_no_folder()
    {
        var path = _folder.File("a.csv");
        File.WriteAllText(path, "old");

        AtomicFile.WriteWithFolderAccess(
            path,
            stream => stream.Write("new"u8),
            OsTraits.Current,
            TestContext.Current.CancellationToken
        );

        Assert.Equal("new", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(_folder.Path));
        Assert.Throws<DirectoryNotFoundException>(() =>
            AtomicFile.WriteWithFolderAccess(
                _folder.File("no", "b"),
                _ => { },
                OsTraits.Current,
                TestContext.Current.CancellationToken
            )
        );
        Assert.False(Directory.Exists(_folder.File("no")));
    }

    /// <summary>The device takes no byte, as a full drive does.</summary>
    [Fact]
    public void The_device_that_is_always_full_counts_as_a_full_drive()
    {
        Assert.SkipUnless(File.Exists("/dev/full"), "Only Linux has this device");
        var full = Assert.ThrowsAny<IOException>(() =>
        {
            using var stream = new FileStream("/dev/full", FileMode.Open, FileAccess.Write);
            stream.Write([1]);
            stream.Flush();
        });

        Assert.True(OsTraits.Current.IsDiskFull(full));
    }

    [Fact]
    public async Task On_Windows_a_held_file_is_replaced_once_released()
    {
        Assert.SkipUnless(Path.DirectorySeparatorChar == '\\', "Only Windows refuses the move");
        var from = _folder.File("from");
        var to = _folder.File("to");
        File.WriteAllText(from, "new");
        File.WriteAllText(to, "old");
        var held = new FileStream(to, FileMode.Open, FileAccess.Read, FileShare.Read);
        Task move;
        try
        {
            Assert.ThrowsAny<Exception>(() => OsTraits.Current.MoveFile(from, to, TimeSpan.Zero));
            move = Task.Run(
                () => OsTraits.Current.MoveFile(from, to, TestSettings.Bound),
                TestContext.Current.CancellationToken
            );
        }
        finally
        {
            held.Dispose();
        }

        await move;
        Assert.Equal("new", File.ReadAllText(to));
    }

    [Fact]
    public void On_Unix_folder_and_file_belong_to_the_owner_only()
    {
        UnixMode.SkipUnlessKept(_folder.Path);
        var path = _folder.File("new", "a.conf");

        AtomicFile.Write(path, "one", OsTraits.Current);

#pragma warning disable CA1416 // Skipped on Windows above.
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
            File.GetUnixFileMode(_folder.File("new"))
        );
#pragma warning restore CA1416
    }

    /// <summary>
    /// A buffer would be written again by the dispose after a write that failed. That second failure would
    /// take the place of the first, which says that the drive is full.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_with_the_access_of_the_folder_has_no_buffer(bool replaces)
    {
        var (path, old) = (_folder.File("new"), _folder.File("old"));
        if (replaces)
        {
            File.WriteAllText(old, "old");
        }

        using var file = OsTraits.Current.CreateWithFolderAccess(path, old);
        file.WriteByte(1);

        using var other = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Assert.Equal(1, other.Length);
    }
}

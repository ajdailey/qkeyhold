using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

public sealed class OsTraitsTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Only_macOS_has_Cmd_and_an_application_menu()
    {
        Assert.Equal([false, false, true], All.Select(os => os.HasCommandKey));
        Assert.Equal([false, false, true], All.Select(os => os.HasApplicationMenu));
        Assert.Equal([false, false, true], All.Select(os => os.DeadKeysNeedInputMethod));
    }

    [Theory]
    [InlineData("notes.txt", true, true)]
    [InlineData(".profile", true, true)]
    [InlineData("a..b", true, true)]
    [InlineData("caf\u00e9 \u6f22", true, true)]
    [InlineData("COM", true, true)]
    [InlineData("COM10", true, true)]
    [InlineData("console.log", true, true)]
    [InlineData("", false, false)]
    [InlineData(".", false, false)]
    [InlineData("..", false, false)]
    [InlineData("a/b", false, false)]
    [InlineData("/etc", false, false)]
    [InlineData("a\0b", false, false)]
    [InlineData("a\\b", true, false)]
    [InlineData("C:", true, false)]
    [InlineData("C:notes", true, false)]
    [InlineData("notes.txt:stream", true, false)]
    [InlineData("notes.", true, false)]
    [InlineData("notes ", true, false)]
    [InlineData(".. ", true, false)]
    [InlineData("a\nb", true, false)]
    [InlineData("what?", true, false)]
    [InlineData("NUL", true, false)]
    [InlineData("nul.txt", true, false)]
    [InlineData("Con .tar.gz", true, false)]
    [InlineData("com1.log", true, false)]
    [InlineData("LPT\u00b2", true, false)]
    [InlineData("CONIN$", true, false)]
    public void A_plain_name_is_one_step_and_no_device(string name, bool unix, bool windows)
    {
        Assert.Equal(unix, new LinuxTraits().IsFileName(name));
        Assert.Equal(unix, new MacTraits().IsFileName(name));
        Assert.Equal(windows, new WindowsTraits().IsFileName(name));
    }

    [Fact]
    public void Another_try_can_help_only_against_a_holder()
    {
        Assert.Equal(
            [false, true, true],
            All.Select(os => os.CanBeHeld(new IOException("mock", 11)))
        );
        Assert.Equal(
            [true, false, false],
            All.Select(os => os.CanBeHeld(new UnauthorizedAccessException()))
        );
        Exception[] never =
        [
            new FileNotFoundException(),
            new DirectoryNotFoundException(),
            new InvalidDataException(),
        ];
        Assert.All(never, failure => Assert.DoesNotContain(All, os => os.CanBeHeld(failure)));
    }

    /// <summary>
    /// The number of Windows: another try for every error took seconds for each taken name, and called a
    /// fault of the drive a held file.
    /// </summary>
    [Theory]
    [InlineData(32, true)]
    [InlineData(33, true)]
    [InlineData(303, true)]
    [InlineData(1224, true)]
    [InlineData(21, false)]
    [InlineData(55, false)]
    [InlineData(64, false)]
    [InlineData(80, false)]
    [InlineData(112, false)]
    [InlineData(183, false)]
    [InlineData(231, false)]
    [InlineData(1117, false)]
    [InlineData(1167, false)]
    public void On_Windows_the_number_tells_a_holder(int number, bool isHeld)
    {
        var failure = new IOException("mock", unchecked((int)0x80070000) | number);

        Assert.Equal(isHeld, new WindowsTraits().CanBeHeld(failure));
        Assert.False(new WindowsTraits().CanBeHeld(new IOException("mock")));
        Assert.False(new WindowsTraits().CanBeHeld(new NotAFileException()));
    }

    [Theory]
    [InlineData(28, false)]
    [InlineData(unchecked((int)0x80070070), true)]
    [InlineData(unchecked((int)0x80070027), true)]
    public void A_full_drive_has_a_number_of_its_own(int number, bool isWindows)
    {
        var failure = new IOException("mock", number);

        Assert.Equal(isWindows, new WindowsTraits().IsDiskFull(failure));
        Assert.Equal(!isWindows, new LinuxTraits().IsDiskFull(failure));
        Assert.DoesNotContain(All, os => os.IsDiskFull(new IOException("mock")));
    }

    /// <summary>
    /// A reader lets others write and finds a file that one writer keeps for itself.
    /// </summary>
    [Fact]
    public void A_reader_and_a_single_writer_exclude_each_other_or_not_as_stated()
    {
        var path = _folder.File("a");
        File.WriteAllText(path, "mock");
        using (Open(FileAccess.Read, OsTraits.Current.Reader))
        {
            using var other = Open(FileAccess.Read, OsTraits.Current.Reader);
            using var writer = Open(FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        }
        using (Open(FileAccess.Write, FileShare.None))
        {
            var failure = Assert.ThrowsAny<IOException>(() =>
                Open(FileAccess.Read, OsTraits.Current.Reader)
            );
            Assert.True(OsTraits.Current.CanBeHeld(failure));
        }

        FileStream Open(FileAccess access, FileShare share) =>
            new(path, FileMode.Open, access, share);
    }

    /// <summary>The open by the calls of the system fails as that of .NET does.</summary>
    [Fact]
    public void An_open_reads_and_writes_and_its_failures_are_told_apart()
    {
        var os = OsTraits.Current;
        var path = _folder.File("caf\u00e9");
        File.WriteAllText(path, "mock");
        using (var file = os.OpenExisting(path, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal('m', file.ReadByte());
            file.WriteByte((byte)'0');
            Assert.Equal(4, file.Length);
            Assert.True(
                os.CanBeHeld(
                    Assert.ThrowsAny<IOException>(() =>
                        os.OpenExisting(path, FileAccess.Read, os.Reader)
                    )
                )
            );
        }
        Assert.Equal("m0ck", File.ReadAllText(path));

        Assert.Throws<FileNotFoundException>(() => Read(_folder.File("missing")));
        Assert.ThrowsAny<IOException>(() => Read(Path.Combine(path, "below")));
        Assert.Throws<UnauthorizedAccessException>(() => Read(_folder.Path));
        Assert.ThrowsAny<Exception>(() => Read(path + "\0"));
        // exFAT on macOS deletes a file only by the name it was made with, not by the one it lists.
        File.Delete(path);

        void Read(string from) => os.OpenExisting(from, FileAccess.Read, os.Reader).Dispose();
    }

    [Fact]
    public void A_move_to_a_new_name_replaces_nothing()
    {
        var (source, target) = (_folder.File("a"), _folder.File("b"));
        File.WriteAllText(source, "a");
        File.WriteAllText(target, "b");

        Assert.ThrowsAny<IOException>(() =>
            OsTraits.Current.MoveNewFile(source, target, TimeSpan.Zero)
        );
        Assert.Equal("b", File.ReadAllText(target));

        File.Delete(target);
        OsTraits.Current.MoveNewFile(source, target, TimeSpan.Zero);
        Assert.Equal("a", File.ReadAllText(target));
        Assert.False(File.Exists(source));
    }

    [Fact]
    public void A_replacement_leaves_the_new_file_under_the_name()
    {
        var (source, target) = (_folder.File("a"), _folder.File("b"));
        File.WriteAllText(source, "a");
        File.WriteAllText(target, "b");

        OsTraits.Current.ReplaceFile(source, target, OsTraits.Patience);

        Assert.Equal("a", File.ReadAllText(target));
        Assert.Equal([target], Directory.GetFiles(_folder.Path));
    }

    [Fact]
    public void A_file_marked_read_only_may_not_be_written()
    {
        Assert.SkipWhen(
            !OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess,
            "Root may write everything."
        );
        if (!OperatingSystem.IsWindows())
        {
            UnixMode.SkipUnlessKept(_folder.Path);
        }
        var path = _folder.File("a");
        File.WriteAllText(path, "mock");
        Assert.True(OsTraits.Current.CanWrite(path));

        var file = new FileInfo(path) { IsReadOnly = true };
        Assert.False(OsTraits.Current.CanWrite(path));
        file.IsReadOnly = false;

        Assert.ThrowsAny<IOException>(() => OsTraits.Current.CanWrite(_folder.File("missing")));
        Assert.Equal("mock", File.ReadAllText(path));
    }

    /// <summary>An empty folder at the same path is another one.</summary>
    [Fact]
    public void A_folder_is_told_from_the_one_that_was_there()
    {
        var os = OsTraits.Current;
        var folder = _folder.File("folder");
        Assert.Null(os.FolderId(folder));
        Directory.CreateDirectory(folder);
        var id = os.FolderId(folder);
        Assert.NotNull(id);
        File.WriteAllText(Path.Combine(folder, "a"), "");
        Assert.Equal(id, os.FolderId(folder));

        Directory.Move(folder, _folder.File("away"));
        Directory.CreateDirectory(folder);

        Assert.NotEqual(id, os.FolderId(folder));
        Assert.Equal(id, os.FolderId(_folder.File("away")));
    }

    [Fact]
    public void On_Windows_a_hidden_file_stays_hidden()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has the mark.");
        var (source, target) = (_folder.File("a"), _folder.File("b"));
        File.WriteAllText(source, "a");
        File.WriteAllText(target, "b");
        File.SetAttributes(source, File.GetAttributes(source) | FileAttributes.Hidden);

        OsTraits.Current.CopyAccess(source, target);

        Assert.True(File.GetAttributes(target).HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void A_drive_holds_its_paths()
    {
        var drive = OsTraits.Current.DriveOf(_folder.File("missing"));

        Assert.StartsWith(drive, _folder.Path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(drive, OsTraits.Current.DriveOf(drive));
    }

    private static OsTraits[] All => [new WindowsTraits(), new LinuxTraits(), new MacTraits()];

    [Fact]
    public void Each_system_has_its_own_source_of_the_sleep_and_its_own_marks()
    {
        OsTraits[] all = [new WindowsTraits(), new MacTraits(), new LinuxTraits()];

        Assert.Equal(
            [DesktopSource.WindowMessages, DesktopSource.Workspace, DesktopSource.MessageBus],
            all.Select(os => os.DesktopSource)
        );
        Assert.Equal([3, 1, 1], all.Select(os => os.ClipboardMarks.Count));
        Assert.Equal([true, false, false], all.Select(os => os.MarkedClipboard is not null));
    }
}

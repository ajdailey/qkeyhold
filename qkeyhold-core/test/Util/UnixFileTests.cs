using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

/// <summary>The rights of a file and the names of files, by the calls of Linux and macOS.</summary>
public sealed class UnixFileTests : IDisposable
{
    private const string FolderVariable = "QKEYHOLD_TEST_RELATIVE_FOLDER";
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>
    /// Two programs make the same name at the same moment. A look before the rename would let both have
    /// it, and the file of the other one would be gone.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_name_is_given_once(bool isBareDrive)
    {
        var os = Traits(isBareDrive);
        var target = _folder.File("target");
        using var start = new Barrier(2);
        for (var i = 0; i < 2_000; i++)
        {
            var source = _folder.File("source");
            File.WriteAllText(source, "ours");
            var theirs = Task.Run(
                () => Is(() => new FileStream(target, FileMode.CreateNew).Dispose()),
                TestContext.Current.CancellationToken
            );
            var isOurs = Is(() => os.MoveNewFile(source, target, OsTraits.Patience));

            Assert.NotEqual(isOurs, await theirs.Bounded());
            Assert.Equal(isOurs, !File.Exists(source));
            File.Delete(target);
        }

        bool Is(Action make)
        {
            Assert.True(start.SignalAndWait(TestSettings.Bound));
            try
            {
                make();
                return true;
            }
            catch (IOException)
            {
                // The other one was first.
                return false;
            }
        }
    }

    /// <summary>What another program does with the empty file that takes the name.</summary>
    public enum Interference
    {
        None,
        Writes,
        Replaces,
        ReplacesByEmpty,
        Links,
        Deletes,
    }

    /// <summary>Only our own empty file is replaced, and nothing of another program is deleted.</summary>
    [Theory]
    [InlineData(Interference.None)]
    [InlineData(Interference.Writes)]
    [InlineData(Interference.Replaces)]
    [InlineData(Interference.ReplacesByEmpty)]
    [InlineData(Interference.Links)]
    [InlineData(Interference.Deletes)]
    public void A_name_that_was_taken_away_is_not_replaced(Interference what)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses the calls of Linux.");
        var (source, target) = (_folder.File("source"), _folder.File("target"));
        var other = _folder.File("other");
        File.WriteAllText(source, "ours");
        File.WriteAllText(other, what == Interference.ReplacesByEmpty ? "" : "theirs");
        var os = new BareDrive(() =>
        {
            Assert.Equal(OwnerOnly, UnixMode.Of(target));
            switch (what)
            {
                case Interference.Writes:
                    File.WriteAllText(target, "theirs");
                    break;
                case Interference.Replaces or Interference.ReplacesByEmpty:
                    File.Move(other, target, overwrite: true);
                    break;
                case Interference.Links:
                    // To our own file, so that only the link is wrong.
                    File.Move(target, _folder.File("away"));
                    Links.ToFile(target, _folder.File("away"));
                    break;
                case Interference.Deletes:
                    File.Delete(target);
                    break;
            }
        });

        var failure = Record.Exception(() => os.MoveNewFile(source, target, OsTraits.Patience));

        if (what == Interference.None)
        {
            Assert.Null(failure);
            Assert.False(File.Exists(source));
            Assert.Equal("ours", File.ReadAllText(target));
            return;
        }
        Assert.IsAssignableFrom<IOException>(failure);
        Assert.Equal("ours", File.ReadAllText(source));
        Assert.Equal(what != Interference.Deletes, File.Exists(target));
        if (what is Interference.Writes or Interference.Replaces)
        {
            Assert.Equal("theirs", File.ReadAllText(target));
        }
        Assert.Equal(what == Interference.Links, new FileInfo(target).LinkTarget is not null);
    }

    /// <summary>The file has its new name, so a caller that tries again would add another one.</summary>
    [Fact]
    public async Task An_old_name_that_stays_is_no_failure_of_the_move()
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux() && !Environment.IsPrivilegedProcess,
            "Uses the calls of Linux and a folder the account may not change."
        );
        var (source, target) = (_folder.File("closed", "source"), _folder.File("target"));
        var closed = Directory.CreateDirectory(_folder.File("closed")).FullName;
        File.WriteAllText(source, "ours");
        var (code, _, text) = await ChildTest.TryAsync("ln", [source, _folder.File("other")]);
        Assert.SkipUnless(code == 0, $"This drive has no links: {text}");
        UnixMode.Set(closed, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        var failure = Record.Exception(() =>
            new BareDrive(hasLinks: true).MoveNewFile(source, target, OsTraits.Patience)
        );

        UnixMode.Set(closed, OwnerOnly | UnixFileMode.UserExecute);
        Assert.Null(failure);
        Assert.Equal("ours", File.ReadAllText(target));
    }

    /// <summary>Only a drive without links gets the empty file, not one on which a link failed.</summary>
    [Fact]
    public void A_link_that_fails_takes_no_name()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses the calls of Linux.");
        var isClaimed = false;
        var os = new BareDrive(() => isClaimed = true, hasLinks: true);

        Assert.ThrowsAny<IOException>(() =>
            os.MoveNewFile(_folder.File("missing"), _folder.File("target"), OsTraits.Patience)
        );

        Assert.False(isClaimed);
        Assert.False(File.Exists(_folder.File("target")));
    }

    /// <summary>A rename that fails leaves no empty file under the name.</summary>
    [Fact]
    public void A_name_that_was_not_used_is_free_again()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses the calls of Linux.");
        var target = _folder.File("target");

        Assert.Throws<FileNotFoundException>(() =>
            new BareDrive().MoveNewFile(_folder.File("missing"), target, OsTraits.Patience)
        );

        Assert.False(File.Exists(target));
    }

    /// <summary>
    /// The new file gets a list from its folder. It has no effect until the file gets the mode of the old
    /// one, which has no list.
    /// </summary>
    [Fact]
    public async Task A_list_of_the_folder_does_not_stay_on_a_copy()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses setfacl of Linux.");
        Assert.SkipUnless(File.Exists("/usr/bin/setfacl"), "No setfacl.");
        await UnixMode.SkipUnlessListsAreKeptAsync(_folder.Path);
        var (old, copy) = Files(OwnerOnly | UnixFileMode.GroupRead);
        File.Delete(copy);
        await ChildTest.OutputAsync("setfacl", ["-d", "-m", "u:65534:r", _folder.Path]);
        OsTraits
            .Current.OpenOwnerOnly(
                copy,
                new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write }
            )
            .Dispose();

        OsTraits.Current.CopyAccess(old, copy);

        Assert.Equal(await ListAsync(old), await ListAsync(copy));

        static Task<string> ListAsync(string path) =>
            ChildTest.OutputAsync("getfacl", ["-cn", path]);
    }

    /// <summary>The bits of the old file would give such a list its effect.</summary>
    [Fact]
    public async Task A_document_that_replaces_another_has_no_list_of_the_folder()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses setfacl of Linux.");
        Assert.SkipUnless(File.Exists("/usr/bin/setfacl"), "No setfacl.");
        await UnixMode.SkipUnlessListsAreKeptAsync(_folder.Path);
        var (old, made) = Files(OwnerOnly | UnixFileMode.GroupRead);
        File.Delete(made);
        await ChildTest.OutputAsync("setfacl", ["-d", "-m", "u:65534:r", _folder.Path]);

        OsTraits.Current.CreateWithFolderAccess(made, old).Dispose();

        Assert.DoesNotContain(
            "65534",
            await ChildTest.OutputAsync("getfacl", ["-cn", made]),
            StringComparison.Ordinal
        );
        Assert.Equal(UnixMode.Of(old), UnixMode.Of(made));
    }

    /// <summary>The list of the old file, and none of the folder; the same for a new folder.</summary>
    [Fact]
    public async Task On_macOS_a_list_is_copied_and_none_is_inherited()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses chmod +a of macOS.");
        await UnixMode.SkipUnlessListsAreKeptAsync(_folder.Path);
        var os = OsTraits.Current;
        var (plain, _) = Files(OwnerOnly);
        var listed = _folder.File("listed");
        File.WriteAllText(listed, "old");
        await ChildTest.OutputAsync("chmod", ["+a", "guest deny write", listed]);
        await ChildTest.OutputAsync(
            "chmod",
            ["+a", "guest allow read,file_inherit,directory_inherit", _folder.Path]
        );

        foreach (var (source, entry) in new[] { (plain, null), (listed, "guest deny write") })
        {
            var copy = _folder.File("new");
            os.OpenOwnerOnly(
                    copy,
                    new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write }
                )
                .Dispose();
            Assert.DoesNotContain("guest", await ListAsync(copy), StringComparison.Ordinal);

            os.CopyAccess(source, copy);

            var list = await ListAsync(copy);
            Assert.DoesNotContain("allow", list, StringComparison.Ordinal);
            Assert.Equal(entry is not null, list.Contains("guest", StringComparison.Ordinal));
            File.Delete(copy);
        }
        var folder = _folder.File("a", "b");
        os.CreateOwnerOnlyFolder(folder);
        Assert.DoesNotContain("guest", await ListAsync(folder), StringComparison.Ordinal);

        static Task<string> ListAsync(string path) => ChildTest.OutputAsync("ls", ["-lde", path]);
    }

    /// <summary>
    /// Who is in the group of the old file has fewer rights than all others there, and would count as one
    /// of them.
    /// </summary>
    [Fact]
    public void Without_the_group_only_the_account_has_rights()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses the calls of Linux.");
        Assert.SkipWhen(Environment.IsPrivilegedProcess, "Root may give any group.");
        UnixMode.SkipUnlessKept(_folder.Path);
        var (old, copy) = Files(OwnerOnly | UnixFileMode.OtherRead);

        new ForeignGroup().CopyAccess(old, copy);

        Assert.Equal(OwnerOnly, UnixMode.Of(copy));
    }

    /// <summary>A save copies them twice, and the first copy can take the right to write.</summary>
    [Fact]
    public void Rights_without_writing_are_copied_twice()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no mode.");
        Assert.SkipWhen(Environment.IsPrivilegedProcess, "Root may write everything.");
        UnixMode.SkipUnlessKept(_folder.Path);
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.GroupRead;
        var (old, copy) = Files(mode);

        OsTraits.Current.CopyAccess(old, copy);
        OsTraits.Current.CopyAccess(old, copy);

        Assert.Equal(mode, UnixMode.Of(copy));
    }

    /// <summary>One call for all would give the mode to the last folder only.</summary>
    [Fact]
    public void Every_missing_folder_is_for_the_account_only()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "WindowsAccessTests has the list.");
        UnixMode.SkipUnlessKept(_folder.Path);
        const UnixFileMode wide = OwnerOnly | UnixFileMode.UserExecute | UnixFileMode.OtherRead;
        UnixMode.Set(_folder.Path, wide);

        OsTraits.Current.CreateOwnerOnlyFolder(_folder.File("a", "b", "c"));

        Assert.Equal(wide, UnixMode.Of(_folder.Path));
        Assert.All(
            new[] { _folder.File("a"), _folder.File("a", "b"), _folder.File("a", "b", "c") },
            path => Assert.Equal(OwnerOnly | UnixFileMode.UserExecute, UnixMode.Of(path))
        );
    }

    /// <summary>
    /// A loop over the parents of a relative path would find no end and fill the memory, so it runs in a
    /// process with little of it.
    /// </summary>
    [Fact]
    public async Task A_relative_folder_is_made_below_the_current_one()
    {
        var (code, text) = await ChildTest.RunAsync(
            typeof(UnixFileTests),
            nameof(Makes_a_relative_folder),
            (FolderVariable, _folder.Path),
            ("DOTNET_GCHeapHardLimit", "0x10000000")
        );

        Assert.True(code == 0, $"{code} {text}");
        Assert.True(Directory.Exists(_folder.File("a", "b")));
    }

    /// <summary>Runs only when named, by the test above.</summary>
    [Fact(Explicit = true)]
    public void Makes_a_relative_folder()
    {
        Environment.CurrentDirectory = Environment.GetEnvironmentVariable(FolderVariable)!;

        OsTraits.Current.CreateOwnerOnlyFolder(Path.Combine("a", "b"));
    }

    /// <summary>A drive that ignores case, as usual on Windows and macOS, and a link.</summary>
    [Fact]
    public void Two_spellings_of_a_file_have_one_real_path()
    {
        var os = OsTraits.Current;
        var folder = Directory.CreateDirectory(_folder.File("Folder")).FullName;
        var path = Path.Combine(folder, "Caf\u00e9.kdbx");
        File.WriteAllText(path, "");
        // exFAT on macOS deletes a file only by the name it was made with, not by the one it lists.
        using var file = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            1,
            FileOptions.DeleteOnClose
        );
        var link = _folder.File("link");
        Links.ToFolder(link, folder);
        var real = os.RealPath(path);

        Assert.EndsWith(Path.Combine("Folder", "Caf\u00e9.kdbx"), real, StringComparison.Ordinal);
        Assert.Equal(real, os.RealPath(Path.Combine(link, "Caf\u00e9.kdbx")));
        Assert.Equal(
            Path.Combine(Path.GetDirectoryName(real)!, "missing", "too"),
            os.RealPath(Path.Combine(link, "missing", "too"))
        );
        var other = Path.Combine(_folder.File("FOLDER"), "CAFE\u0301.KDBX");
        Assert.SkipUnless(File.Exists(_folder.File("FOLDER", "CAF\u00c9.KDBX")), "Case counts.");
        Assert.Equal(real, os.RealPath(_folder.File("FOLDER", "CAF\u00c9.KDBX")));
        if (File.Exists(other))
        {
            Assert.Equal(real, os.RealPath(other));
        }
    }

    /// <summary>The calls have to accept a folder.</summary>
    [Fact]
    public void A_folder_can_be_flushed() => OsTraits.Current.FlushFolder(_folder.Path);

    private static OsTraits Traits(bool isBareDrive)
    {
        Assert.SkipUnless(!isBareDrive || OperatingSystem.IsLinux(), "Uses the calls of Linux.");
        return isBareDrive ? new BareDrive() : OsTraits.Current;
    }

    private (string Old, string Copy) Files(UnixFileMode mode)
    {
        var (old, copy) = (_folder.File("old"), _folder.File("copy"));
        File.WriteAllText(old, "old");
        File.WriteAllText(copy, "copy");
        UnixMode.Set(old, mode);
        UnixMode.Set(copy, OwnerOnly);
        return (old, copy);
    }

    /// <summary>The first file asked for has a group the account is not in.</summary>
    private sealed class ForeignGroup : LinuxFile
    {
        private int _asked;

        private protected override UnixStatus? StatusOf(int number) =>
            base.StatusOf(number) is { } status
                ? status with
                {
                    Group = _asked++ is 0 or 2 ? 54321 : status.Group,
                }
                : null;
    }
}

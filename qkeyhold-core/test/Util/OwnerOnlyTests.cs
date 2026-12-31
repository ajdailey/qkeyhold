using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

/// <summary>What the open of a file of the program itself does on Linux and macOS.</summary>
public sealed class OwnerOnlyTests : IDisposable
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private const string FolderVariable = "QKEYHOLD_TEST_NAME_FOLDER";

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>
    /// Another file takes the name as soon as the first one is open. A second open by the path would give
    /// that one, which nobody checked; for a pipe it would wait without an end.
    /// </summary>
    [Theory]
    [InlineData(FileMode.Open)]
    [InlineData(FileMode.OpenOrCreate)]
    [InlineData(FileMode.Append)]
    public void The_file_that_was_checked_is_the_one_that_is_open(FileMode mode)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses the calls of Linux.");
        var (path, other) = (_folder.File("file"), _folder.File("other"));
        File.WriteAllText(path, "checked");
        File.WriteAllText(other, "");
        var os = new HookedOpen { Checked = () => File.Move(other, path, overwrite: true) };

        using var file = os.OpenOwnerOnly(path, Options(mode, FileAccess.Write));

        Assert.Null(os.Checked);
        Assert.Equal(7, file.Length);
        Assert.Equal(0, new FileInfo(path).Length);
    }

    /// <summary>What a mode does with a file that exists; its rights stay.</summary>
    [Theory]
    [InlineData(FileMode.Open, "new")]
    [InlineData(FileMode.OpenOrCreate, "new")]
    [InlineData(FileMode.Append, "old|new")]
    [InlineData(FileMode.Create, "new")]
    [InlineData(FileMode.Truncate, "new")]
    [InlineData(FileMode.CreateNew, null)]
    public void An_existing_file_is_opened_as_the_mode_says(FileMode mode, string? content)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "WindowsAccessTests has its own.");
        UnixMode.SkipUnlessKept(_folder.Path);
        // Without the right to read, which a file for writing does not need.
        const UnixFileMode rights = UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        var path = _folder.File("file");
        File.WriteAllText(path, mode is FileMode.Create or FileMode.Truncate ? "old|old" : "old|");
        UnixMode.Set(path, rights);

        var failure = Record.Exception(() =>
        {
            using var file = OsTraits.Current.OpenOwnerOnly(path, Options(mode, FileAccess.Write));
            file.Write("new"u8);
        });

        Assert.Equal(content is null, failure is not null && OsTraits.Current.IsTaken(failure));
        Assert.Equal(rights, UnixMode.Of(path));
        UnixMode.Set(path, OwnerOnly);
        // Only two modes empty the file.
        Assert.StartsWith(content ?? "old|", File.ReadAllText(path), StringComparison.Ordinal);
        if (mode is FileMode.Create or FileMode.Truncate)
        {
            Assert.Equal("new", File.ReadAllText(path));
        }
    }

    [Theory]
    [InlineData(FileMode.OpenOrCreate, true)]
    [InlineData(FileMode.Append, true)]
    [InlineData(FileMode.Create, true)]
    [InlineData(FileMode.CreateNew, true)]
    [InlineData(FileMode.Open, false)]
    [InlineData(FileMode.Truncate, false)]
    public void A_missing_file_is_made_for_the_account_only(FileMode mode, bool makes)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "WindowsAccessTests has its own.");
        UnixMode.SkipUnlessKept(_folder.Path);
        var path = _folder.File("file");

        var failure = Record.Exception(() =>
            OsTraits.Current.OpenOwnerOnly(path, Options(mode, FileAccess.Write)).Dispose()
        );

        Assert.Equal(makes, failure is null);
        Assert.Equal(makes, File.Exists(path));
        if (makes)
        {
            Assert.Equal(OwnerOnly, UnixMode.Of(path));
        }
        else
        {
            Assert.True(OsTraits.IsMissing(failure!));
        }
        Assert.ThrowsAny<DirectoryNotFoundException>(() =>
            OsTraits.Current.OpenOwnerOnly(
                _folder.File("none", "file"),
                Options(FileMode.OpenOrCreate, FileAccess.Write)
            )
        );
    }

    /// <summary>The link stays, whether its file exists or not.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_link_leads_to_the_file_that_is_opened(bool exists)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses links of Linux and macOS.");
        UnixMode.SkipUnlessKept(_folder.Path);
        var (link, target) = (_folder.File("link"), _folder.File("target"));
        Links.ToFile(_folder.File("second"), "target");
        Links.ToFile(link, _folder.File("second"));
        if (exists)
        {
            File.WriteAllText(target, "old|");
        }

        using (
            var file = OsTraits.Current.OpenOwnerOnly(
                link,
                Options(FileMode.Append, FileAccess.Write)
            )
        )
        {
            file.Write("new"u8);
        }

        Assert.Equal(exists ? "old|new" : "new", File.ReadAllText(target));
        Assert.NotNull(new FileInfo(link).LinkTarget);
        Assert.True(exists || UnixMode.Of(target) == OwnerOnly);
    }

    /// <summary>
    /// The system counts ".." from the folder a link leads to, not from the text of the path. Two opens reach
    /// one file, where an open of the system finds it too.
    /// </summary>
    [Theory]
    [InlineData("../made")]
    [InlineData("../../real/sub/../made")]
    [InlineData("full")]
    public void A_missing_file_is_made_where_the_system_would_make_it(string target)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses links of Linux and macOS.");
        Directory.CreateDirectory(_folder.File("real", "sub"));
        Directory.CreateDirectory(_folder.File("home"));
        Links.ToFolder(_folder.File("home", "sub"), _folder.File("real", "sub"));
        Links.ToFile(
            _folder.File("real", "sub", "log"),
            target == "full" ? _folder.File("home") + "/sub/../made" : target
        );
        var path = _folder.File("home", "sub", "log");

        for (var i = 0; i < 2; i++)
        {
            using var file = OsTraits.Current.OpenOwnerOnly(
                path,
                Options(FileMode.Append, FileAccess.Write)
            );
            file.Write("a"u8);
        }

        Assert.Equal("aa", File.ReadAllText(_folder.File("real", "made")));
        Assert.Equal("aa", File.ReadAllText(path));
        Assert.False(File.Exists(_folder.File("home", "made")));
    }

    /// <summary>The system does not find the way back out of a folder that is missing.</summary>
    [Theory]
    [InlineData("../none/../made")]
    [InlineData("none/made")]
    public void A_link_through_a_missing_folder_makes_no_file(string target)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses links of Linux and macOS.");
        Directory.CreateDirectory(_folder.File("real"));
        Links.ToFile(_folder.File("real", "log"), target);

        for (var i = 0; i < 2; i++)
        {
            Assert.Throws<DirectoryNotFoundException>(() =>
                OsTraits.Current.OpenOwnerOnly(
                    _folder.File("real", "log"),
                    Options(FileMode.Append, FileAccess.Write)
                )
            );
        }

        Assert.Single(
            Directory.GetFileSystemEntries(_folder.Path, "*", SearchOption.AllDirectories),
            path => path != _folder.File("real")
        );
    }

    /// <summary>A name alone starts from the current folder, which only a process of its own may change.</summary>
    [Fact]
    public async Task A_link_with_a_name_alone_makes_its_file_beside_it()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses links of Linux and macOS.");
        Links.ToFile(_folder.File("link"), "made");

        var (code, text) = await ChildTest.RunAsync(
            typeof(OwnerOnlyTests),
            nameof(Opens_a_name_alone),
            (FolderVariable, _folder.Path)
        );

        Assert.True(code == 0, text);
        Assert.Equal("new", File.ReadAllText(_folder.File("made")));
    }

    [Fact(Explicit = true)]
    public void Opens_a_name_alone()
    {
        Environment.CurrentDirectory = Environment.GetEnvironmentVariable(FolderVariable)!;

        using var file = OsTraits.Current.OpenOwnerOnly(
            "link",
            Options(FileMode.Append, FileAccess.Write)
        );
        file.Write("new"u8);
    }

    /// <summary>Another session creates the lock file between the two steps, or deletes it each time.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_name_that_comes_and_goes_is_tried_again(bool goesAgain)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses the calls of Linux.");
        var path = _folder.File("file");
        var os = new HookedOpen
        {
            Creates = () =>
            {
                File.WriteAllText(path, "theirs");
                return goesAgain;
            },
        };

        var failure = Record.Exception(() =>
        {
            using var file = os.OpenOwnerOnly(
                path,
                Options(FileMode.OpenOrCreate, FileAccess.ReadWrite)
            );
            Assert.Equal(6, file.Length);
        });

        Assert.Equal(goesAgain, failure is not null && os.IsTaken(failure));
    }

    private static FileStreamOptions Options(FileMode mode, FileAccess access) =>
        new() { Mode = mode, Access = access };

    /// <summary>Linux, where something happens at a step of an open.</summary>
    private sealed class HookedOpen : UnixTraits
    {
        private readonly HookedFile _files = new();

        /// <summary>Runs once, when an open file is asked what it is.</summary>
        internal Action? Checked
        {
            get => _files.Checked;
            set => _files.Checked = value;
        }

        /// <summary>Runs before a file is created; the file it makes goes again when it says so.</summary>
        internal Func<bool>? Creates { get; init; }

        private protected override UnixFile Files => _files;

        public override string UserSettings(Func<string, string?> environment, string home) => home;

        private protected override FileStream CreateOwnerOnly(
            string path,
            FileStreamOptions options
        )
        {
            var goesAgain = Creates?.Invoke() == true;
            try
            {
                return base.CreateOwnerOnly(path, options);
            }
            finally
            {
                if (goesAgain)
                {
                    File.Delete(path);
                }
            }
        }
    }

    private sealed class HookedFile : LinuxFile
    {
        private Action? _checked;

        internal Action? Checked
        {
            get => _checked;
            set => _checked = value;
        }

        private protected override UnixStatus? StatusOf(int number)
        {
            var status = base.StatusOf(number);
            Interlocked.Exchange(ref _checked, null)?.Invoke();
            return status;
        }
    }
}

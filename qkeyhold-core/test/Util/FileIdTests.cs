using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

/// <summary>What tells one file from another, and a place here from one on another computer.</summary>
public sealed class FileIdTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void A_file_keeps_its_number_under_another_name_and_through_a_link()
    {
        var (first, second) = (Make("first"), Make("second"));
        var id = OsTraits.Current.FileId(first);

        Assert.False(string.IsNullOrEmpty(id));
        Assert.NotEqual(id, OsTraits.Current.FileId(second));
        File.AppendAllText(first, "more");
        Assert.Equal(id, OsTraits.Current.FileId(first));
        File.Move(first, _folder.File("third"));
        Assert.Equal(id, OsTraits.Current.FileId(_folder.File("third")));
        File.Move(second, _folder.File("third"), overwrite: true);
        Assert.NotEqual(id, OsTraits.Current.FileId(_folder.File("third")));
        Links.ToFile(_folder.File("link"), _folder.File("third"));
        Assert.Equal(
            OsTraits.Current.FileId(_folder.File("third")),
            OsTraits.Current.FileId(_folder.File("link"))
        );
    }

    [Fact]
    public void Without_a_file_there_is_no_number()
    {
        Assert.Null(OsTraits.Current.FileId(_folder.File("none")));
        Assert.Null(OsTraits.Current.FileId(_folder.File("none", "none")));
    }

    [Fact]
    public void The_temporary_folder_is_on_this_computer()
    {
        Assert.False(OsTraits.Current.IsOnNetwork(_folder.Path));
        Assert.False(OsTraits.Current.IsOnNetwork(_folder.File("none", "none")));
    }

    /// <summary>The name decides, so nobody is contacted: the names are of no computer.</summary>
    [Theory]
    [InlineData(@"\\mock-host.invalid\share\a.kdbx")]
    [InlineData(@"\\?\UNC\mock-host.invalid\share\a.kdbx")]
    [InlineData(@"\\mock-host.invalid@SSL\share\a.kdbx")]
    public void A_share_of_Windows_is_on_the_network(string path)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Paths of Windows.");

        Assert.True(OsTraits.Current.IsOnNetwork(path));
    }

    /// <summary>A path without a letter, as in the note of a recovery file that somebody made.</summary>
    [Fact]
    public void A_root_that_Windows_does_not_know_counts_as_the_network()
    {
        // On Linux and macOS this path has no root at all, which .NET refuses in the same way.
        Assert.True(new WindowsTraits().IsOnNetwork(@"\??\UNC\mock-host.invalid\share\a.kdbx"));
    }

    /// <summary>The first use of such a folder mounts a share.</summary>
    [Fact]
    public void A_folder_that_mounts_a_share_is_on_the_network()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Reads the mounts of Linux.");
        var place = File.ReadLines("/proc/self/mounts")
            .Select(line => line.Split(' '))
            .FirstOrDefault(parts => parts is [_, not "/proc/sys/fs/binfmt_misc", "autofs", ..]);
        Assert.SkipWhen(place is null, "No such folder here.");

        Assert.True(OsTraits.Current.IsOnNetwork(Path.Combine(place![1], "none", "a.kdbx")));
    }

    /// <summary>
    /// The folder does not exist, so a look at it before the question for its mount would say "no share". A
    /// share whose computer is gone would keep that look waiting.
    /// </summary>
    [Theory]
    [InlineData("nfs4")]
    [InlineData("cifs")]
    [InlineData("fuse.sshfs")]
    [InlineData("autofs")]
    [InlineData("proc")]
    [InlineData("mock-unknown")]
    public void The_type_of_a_mount_is_known_before_the_mount_is_used(string type)
    {
        SkipOnWindows();
        var os = new MountedTraits((_folder.File("share"), type));

        Assert.True(os.IsOnNetwork(_folder.File("share")));
        Assert.True(os.IsOnNetwork(_folder.File("share", "a", "b.kdbx")));
        Assert.False(os.IsOnNetwork(_folder.File("shared", "b.kdbx")));
        Assert.False(os.IsOnNetwork(_folder.Path));
    }

    [Theory]
    [InlineData("ext4")]
    [InlineData("fuseblk")]
    public void A_drive_of_this_computer_is_no_share(string type)
    {
        SkipOnWindows();

        Assert.False(
            new MountedTraits((_folder.File("a"), type)).IsOnNetwork(_folder.File("a", "b"))
        );
    }

    /// <summary>Each path leads to the share, or stays here although it names the folder of the share.</summary>
    [Fact]
    public void A_link_is_followed_to_the_mount_it_leads_to()
    {
        SkipOnWindows();
        Directory.CreateDirectory(_folder.File("here", "deep"));
        var share = _folder.File("share");
        Links.ToFolder(_folder.File("full"), share);
        Links.ToFolder(_folder.File("here", "relative"), "../share/below");
        Links.ToFolder(_folder.File("chain"), _folder.File("here", "relative"));
        Links.ToFolder(_folder.File("local"), _folder.File("here", "deep"));
        Links.ToFolder(_folder.File("here", "up"), "deep/../../here");
        Links.ToFile(_folder.File("here", "file.kdbx"), Path.Combine(share, "file.kdbx"));
        var os = new MountedTraits((share, "nfs"));

        Assert.All(
            [
                ["full"],
                ["full", "a"],
                ["here", "relative", "a"],
                ["chain"],
                ["here", "file.kdbx"],
            ],
            (string[] parts) => Assert.True(os.IsOnNetwork(_folder.File(parts)), parts[^1])
        );
        Assert.All(
            [
                ["local"],
                ["local", "a"],
                ["here", "up", "deep", "a"],
                ["none", "share", "a"],
            ],
            (string[] parts) => Assert.False(os.IsOnNetwork(_folder.File(parts)), parts[^1])
        );
    }

    /// <summary>The system does not follow such a path either.</summary>
    [Fact]
    public void A_path_without_an_end_leads_to_no_share()
    {
        SkipOnWindows();
        Links.ToFile(_folder.File("one"), _folder.File("two"));
        Links.ToFile(_folder.File("two"), _folder.File("one"));
        File.WriteAllText(_folder.File("file"), "");
        var os = new MountedTraits();

        Assert.False(os.IsOnNetwork(_folder.File("one")));
        Assert.False(os.IsOnNetwork(_folder.File("file", "below")));
    }

    [Fact]
    public void Without_a_list_of_mounts_every_path_counts_as_the_network()
    {
        SkipOnWindows();

        Assert.True(new MountedTraits(list: "").IsOnNetwork(_folder.Path));
        Assert.True(new MountedTraits(list: "1 0 8:1 / / rw").IsOnNetwork(_folder.Path));
        Assert.True(new MountedTraits(list: null).IsOnNetwork(_folder.Path));
    }

    [Fact]
    public void A_folder_the_account_may_not_enter_counts_as_the_network()
    {
        SkipOnWindows();
        Assert.SkipWhen(Environment.IsPrivilegedProcess, "Root may enter every folder.");
        UnixMode.SkipUnlessKept(_folder.Path);
        var closed = _folder.File("closed");
        Directory.CreateDirectory(closed);
        UnixMode.Set(closed, UnixFileMode.None);
        try
        {
            Assert.True(new MountedTraits().IsOnNetwork(Path.Combine(closed, "a.kdbx")));
        }
        finally
        {
            UnixMode.Set(closed, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }
    }

    /// <summary>The kernel writes some characters as numbers, and lists what a later mount hides.</summary>
    [Fact]
    public void The_list_of_mounts_is_read_as_the_kernel_writes_it()
    {
        var mounts = new LinuxMounts(
            """
            1 0 8:1 / / rw,relatime shared:1 - ext4 /dev/mock rw
            2 1 0:5 / /with\040space\134and\011tab rw - nfs4 mock:/a rw
            3 1 0:6 / /automatic rw master:2 shared:9 - autofs mock rw
            4 3 8:2 / /automatic rw - ext4 /dev/mock rw
            5 1 8:3 / /covered rw - ext4 /dev/mock rw
            6 5 0:7 / /covered rw - cifs //mock/b rw
            7 1 0:8 / /re\rturn rw - nfs mock:/c rw

            """.Replace("\\r", "\r", StringComparison.Ordinal)
        );

        Assert.True(mounts.IsShare("/with space\\and\ttab"));
        Assert.True(mounts.IsShare("/covered"));
        Assert.True(mounts.IsShare("/re\rturn"));
        Assert.False(mounts.IsShare("/automatic"));
        Assert.False(mounts.IsShare("/"));
        Assert.False(mounts.IsShare("/elsewhere"));
    }

    /// <summary>A stick, for example, finds a folder under another case, and so a share in it.</summary>
    [Theory]
    [InlineData("/media/usb/Share", "/media/USB/share", true)]
    [InlineData("/media/usb/B\u00FCro", "/media/usb/Bu\u0308ro", true)]
    [InlineData("/media/usb/Stra\u00DFe", "/media/usb/STRA\u1E9EE", true)]
    [InlineData("/media/usb/Share", "/media/usb/shared", false)]
    // A name without a letter of ASCII is not taken for the root.
    [InlineData("/\u6570\u636E", "/", false)]
    [InlineData("/\u6570\u636E", "/\u6570\u636E", true)]
    public void A_mount_is_found_under_each_form_of_its_name(
        string folder,
        string asked,
        bool isShare
    ) =>
        Assert.Equal(
            isShare,
            new LinuxMounts(
                $"1 0 8:1 / / rw - ext4 a rw\n2 1 0:5 / {folder} rw - nfs b rw"
            ).IsShare(asked)
        );

    /// <summary>
    /// Such a drive finds a folder under more names than the list has: with dots at the end, or a short one. So
    /// with a share anywhere in it, all of the drive counts. Without one it is an ordinary stick.
    /// </summary>
    [Theory]
    [InlineData("vfat", "/media/usb/Share Folder", true)]
    [InlineData("exfat", "/media/usb/deep/share", true)]
    [InlineData("ntfs3", "/media/USB/share", true)]
    [InlineData("vfat", "/media/usb2/share", false)]
    [InlineData("vfat", "/mnt/share", false)]
    [InlineData("ext4", "/media/usb/share", false)]
    public void A_drive_that_changes_names_counts_whole_with_a_share_in_it(
        string type,
        string share,
        bool counts
    )
    {
        var mounts = new LinuxMounts(
            $"1 0 8:1 / / rw - ext4 a rw\n2 1 8:2 / /media/usb rw - {type} b rw\n"
                + $"3 2 0:5 / {share.Replace(" ", "\\040", StringComparison.Ordinal)} rw - nfs c rw"
        );

        foreach (var name in new[] { "Share Folder.", "SHAREF~1", "other" })
        {
            Assert.Equal(
                counts,
                UnixPath.LeadsToShare($"/media/usb/{name}/a", mounts.IsShare, _ => "")
            );
        }
        Assert.False(UnixPath.LeadsToShare("/home/a", mounts.IsShare, _ => ""));
    }

    /// <summary>Only a mount at the same name covers one. The kernel writes no line without its first fields.</summary>
    [Fact]
    public void The_list_of_mounts_is_read_strictly()
    {
        const string root = "1 0 8:1 / / rw - ext4 a rw\n";
        var mounts = new LinuxMounts(
            root + "2 1 0:5 / /m/share rw - nfs b rw\n3 2 0:6 / /m/SHARE rw - tmpfs c rw"
        );

        Assert.True(mounts.IsShare("/m/share"));
        Assert.Throws<IOException>(() => new LinuxMounts(root + "2 1 0:5 / - nfs b rw"));
    }

    /// <summary>A process keeps the root it started with, also when a later mount covers it.</summary>
    [Fact]
    public void A_root_on_a_share_stays_one_under_another_mount()
    {
        SkipOnWindows();
        var os = new MountedTraits(
            list: "1 0 0:5 / / rw - nfs mock:/a rw\n2 1 0:6 / / rw - tmpfs mock rw\n"
        );

        Assert.True(os.IsOnNetwork(_folder.Path));
    }

    [Fact]
    public void A_name_that_is_no_text_counts_as_the_network()
    {
        SkipOnWindows();

        Assert.True(new MountedTraits().IsOnNetwork(_folder.File("\uFFFE")));
    }

    /// <summary>As many links as Linux follows, and one more, which it refuses.</summary>
    [Theory]
    [InlineData(40, true)]
    [InlineData(41, false)]
    public void Links_are_followed_as_far_as_the_system_does(int count, bool isShare) =>
        Assert.Equal(
            isShare,
            UnixPath.LeadsToShare(
                "/1",
                folder => folder == "/share",
                path => path == $"/{count}" ? "/share" : $"{int.Parse(path[1..], null) + 1}"
            )
        );

    /// <summary>.NET shows bytes that are no text as this character, so the real name is not known.</summary>
    [Fact]
    public void A_link_whose_target_is_no_text_counts_as_a_share() =>
        Assert.True(UnixPath.LeadsToShare("/a", _ => false, _ => "b\uFFFD"));

    /// <summary>What comes after a missing name is not asked for, and a share there is out of reach.</summary>
    [Fact]
    public void Nothing_is_asked_after_a_missing_name()
    {
        var asked = new List<string>();

        Assert.False(
            UnixPath.LeadsToShare(
                "/none/../share",
                folder => folder == "/share",
                path =>
                {
                    asked.Add(path);
                    return null;
                }
            )
        );

        Assert.Equal(["/none"], asked);
    }

    private static void SkipOnWindows() =>
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no such mounts.");

    /// <summary>Linux with mounts that are only in the list.</summary>
    private sealed class MountedTraits(string? list) : UnixTraits
    {
        internal MountedTraits(params (string Folder, string Type)[] mounts)
            : this(
                string.Concat(
                    mounts
                        .Prepend(("/", "ext4"))
                        .Select(
                            (each, i) =>
                                $"{i + 1} {(i == 0 ? 0 : 1)} 0:{i} / {each.Item1} rw - {each.Item2} mock rw\n"
                        )
                )
            ) { }

        public override string UserSettings(Func<string, string?> environment, string home) => home;

        private protected override Func<string, bool> ShareList() =>
            list is null ? throw new IOException("mock") : new LinuxMounts(list).IsShare;
    }

    private string Make(string name)
    {
        File.WriteAllText(_folder.File(name), name);
        return _folder.File(name);
    }
}

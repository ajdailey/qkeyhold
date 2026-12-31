using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

/// <summary>Drives that store no access rights, on Linux and macOS.</summary>
public sealed class OpenDriveTests : IDisposable
{
    private const string FolderVariable = "QKEYHOLD_TEST_OPEN_DRIVE";

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>What Linux 7.0 listed and showed for real drives of these types.</summary>
    [Theory]
    [InlineData("vfat", "rw,fmask=0022,dmask=0022,codepage=437", 0b111_101_101, true)]
    [InlineData("exfat", "rw,uid=1000,gid=1000,fmask=0022,dmask=0022", 0b111_101_101, true)]
    [InlineData("msdos", "rw,fmask=0022,dmask=0022", 0b111_101_101, true)]
    [InlineData("fuseblk", "rw,user_id=0,group_id=0,allow_other", 0b111_111_111, true)]
    // The mount keeps others out, by its folders or by its files.
    [InlineData("vfat", "rw,fmask=0077,dmask=0077", 0b111_000_000, false)]
    [InlineData("vfat", "rw,fmask=0177,dmask=0022", 0b111_101_101, false)]
    [InlineData("vfat", "rw,fmask=0133,dmask=0022", 0b111_101_101, true)]
    [InlineData("vfat", "rw,fmask=0137,dmask=0027", 0b111_101_000, true)]
    [InlineData("fuseblk", "rw,default_permissions,allow_other", 0b111_000_000, false)]
    // These store modes.
    [InlineData("ntfs3", "rw,uid=1000,gid=1000,dmask=0022,fmask=0022", 0b111_101_101, false)]
    [InlineData("ext4", "rw", 0b111_111_111, false)]
    public void The_type_and_the_masks_of_a_mount_tell_an_open_drive(
        string type,
        string options,
        int mode,
        bool isOpen
    )
    {
        var mounts = new LinuxMounts(
            $"1 0 8:1 / / rw - ext4 a rw\n2 1 8:17 / /mock rw shared:1 - {type} /dev/mock {options}"
        );

        Assert.Equal(isOpen, mounts.IsOpenDrive(Folder(17, mode)));
        // Another drive.
        Assert.False(mounts.IsOpenDrive(Folder(1, mode)));
        Assert.False(mounts.IsOpenDrive(Folder(18, mode)));

        static UnixStatus Folder(long minor, int mode) =>
            new(0x4000 | mode, 0, 8 | (minor << 32), 1, 0, false);
    }

    [Theory]
    [InlineData("8")]
    [InlineData("8:")]
    [InlineData("a:1")]
    [InlineData("8:-1")]
    public void A_list_with_a_device_that_is_no_number_is_refused(string device) =>
        Assert.Throws<IOException>(() => new LinuxMounts($"1 0 {device} / / rw - ext4 a rw"));

    /// <summary>The folder can be missing, or be a link to the drive.</summary>
    [Fact]
    public void The_drive_of_the_nearest_folder_answers()
    {
        SkipElsewhere();
        Directory.CreateDirectory(_folder.File("drive"));
        Links.ToFolder(_folder.File("link"), _folder.File("drive"));
        // As a drive without modes shows every folder.
        UnixMode.Set(_folder.Path, (UnixFileMode)0b111_101_101);
        UnixMode.Set(_folder.File("drive"), (UnixFileMode)0b111_101_101);
        var os = new ListedTraits(_folder.Path, "vfat");

        Assert.False(os.StoresAccess(_folder.File("drive")));
        Assert.False(os.StoresAccess(_folder.File("none", "deep")));
        Assert.False(os.StoresAccess(_folder.File("link", "none")));
        Assert.True(new ListedTraits(_folder.Path, "ext4").StoresAccess(_folder.File("drive")));
    }

    /// <summary>A computer that is gone answers nothing, so the folder of a share is not even looked at.</summary>
    [Fact]
    public void A_share_is_not_asked()
    {
        SkipElsewhere();
        var drive = Directory.CreateDirectory(_folder.File("drive")).FullName;
        var os = new ListedTraits(drive, "vfat", share: _folder.File("share"));

        Assert.True(os.StoresAccess(_folder.File("share", "settings")));

        Assert.NotEmpty(os.Asked);
        Assert.DoesNotContain(os.Asked, path => path.Contains("share", StringComparison.Ordinal));
    }

    [Fact]
    public void Nothing_is_said_against_a_drive_nobody_knows()
    {
        SkipElsewhere();

        Assert.True(new ListedTraits(_folder.Path, type: null).StoresAccess(_folder.Path));
    }

    [Fact]
    public void The_drive_of_the_temporary_folder_agrees_with_a_file_on_it()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "WindowsAccessTests has its own.");
        UnixMode.SkipUnlessKept(_folder.Path);

        Assert.True(OsTraits.Current.StoresAccess(_folder.Path));
    }

    /// <summary>
    /// A real drive, which nobody can mount without rights on Linux. On macOS the mode of a file does not show
    /// that others can read it.
    /// </summary>
    [Fact]
    public void A_real_drive_without_access_rights_is_told()
    {
        var root = Environment.GetEnvironmentVariable(FolderVariable);
        Assert.SkipWhen(string.IsNullOrEmpty(root), $"{FolderVariable} names no folder.");
        var folder = Path.Combine(Path.GetFullPath(root!), $"qkeyhold-test-{Guid.NewGuid():N}");

        Assert.False(OsTraits.Current.StoresAccess(folder));

        OsTraits.Current.CreateOwnerOnlyFolder(folder);
        try
        {
            Assert.False(OsTraits.Current.StoresAccess(folder));
            var path = Path.Combine(folder, "file");
            OsTraits
                .Current.OpenOwnerOnly(
                    path,
                    new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write }
                )
                .Dispose();
            if (OperatingSystem.IsLinux())
            {
                Assert.True(UnixMode.Of(path).HasFlag(UnixFileMode.OtherRead));
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void SkipElsewhere() =>
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses the calls of Linux.");

    /// <summary>Linux, where the list of mounts gives the drive of a folder another type.</summary>
    private sealed class ListedTraits : UnixTraits
    {
        private readonly string? _list;

        /// <param name="folder">The folder.</param>
        /// <param name="type">The type of its drive, or null for a list that cannot be read.</param>
        /// <param name="share">A folder that is a share.</param>
        internal ListedTraits(string folder, string? type, string share = "/mock")
        {
            var device = new LinuxFile().StatusOf(folder).Device;
            var number = $"{(uint)device}:{device >> 32}";
            _list = type is null
                ? null
                : $"1 0 8:1 / / rw - ext4 a rw\n2 1 {number} / {folder} rw - {type} b rw,fmask=0022\n"
                    + $"3 1 0:999 / {share} rw - nfs c rw";
        }

        internal List<string> Asked { get; } = [];

        public override string UserSettings(Func<string, string?> environment, string home) => home;

        private protected override string MountList() => _list ?? throw new IOException("mock");

        private protected override string? LinkOf(string path)
        {
            Asked.Add(path);
            return base.LinkOf(path);
        }
    }
}

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

/// <summary>The mounts of macOS, from a list of the test and from the system.</summary>
public sealed class MacMountsTests : IDisposable
{
    private const uint Local = 0x1000;

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("apfs", Local, false)]
    [InlineData("exfat", Local | 1, false)]
    [InlineData("smbfs", 0, true)]
    [InlineData("nfs", 0, true)]
    [InlineData("autofs", 0, true)]
    // A share can claim to be local there.
    [InlineData("macfuse", Local, true)]
    [InlineData("apfs", 0, true)]
    public void The_type_tells_a_share(string type, uint flags, bool isShare)
    {
        var mounts = Mounts(("/", "apfs", Local), ("/Volumes/Mock", type, flags));

        Assert.Equal(isShare, mounts.IsShare("/Volumes/Mock"));
        Assert.False(mounts.IsShare("/"));
        Assert.False(mounts.IsShare("/Volumes"));
        Assert.False(mounts.IsShare("/Volumes/Mock2"));
    }

    /// <summary>With owners ignored, every account has the rights of the owner.</summary>
    [Theory]
    [InlineData("apfs", Local, false)]
    [InlineData("apfs", Local | 0x200000, true)]
    [InlineData("hfs", Local | 0x200000, true)]
    [InlineData("msdos", Local, true)]
    [InlineData("exfat", Local | 0x200000, true)]
    public void The_type_and_the_flags_tell_an_open_drive(string type, uint flags, bool isOpen)
    {
        var mounts = MacMounts.Read([
            .. Entry("/", "apfs", Local, 1),
            .. Entry("/Volumes/Mock", type, flags, 2),
        ]);

        Assert.Equal(isOpen, MacMounts.IsOpenDrive(mounts, 2));
        Assert.False(MacMounts.IsOpenDrive(mounts, 1));
        Assert.False(MacMounts.IsOpenDrive(mounts, 3));
    }

    /// <summary>The system finds the mount under each of these names.</summary>
    [Theory]
    [InlineData("/Volumes/Mock", "/volumes/mOCK")]
    [InlineData("/Volumes/B\u00FCro", "/Volumes/Bu\u0308ro")]
    [InlineData("/Volumes/Bu\u0308ro", "/Volumes/B\u00DCRO")]
    [InlineData("/Volumes/Stra\u00DFe", "/Volumes/STRASSE")]
    [InlineData("/Volumes/STRA\u1E9EE", "/Volumes/strasse")]
    [InlineData("/Volumes/\uFB01le", "/Volumes/FILE")]
    [InlineData("/Volumes/Mo\u200Bck", "/Volumes/Mock")]
    [InlineData("/System/Volumes/Data/Users/mock/share", "/Users/mock/share")]
    [InlineData("/Users/mock/share", "/System/Volumes/Data/Users/mock/share")]
    public void A_share_has_more_than_one_name(string folder, string asked) =>
        Assert.True(Mounts(("/", "apfs", Local), (folder, "smbfs", 0)).IsShare(asked));

    /// <summary>These lead to a file by its number, or change how the rest is read.</summary>
    [Theory]
    [InlineData("/.vol")]
    [InlineData("/.nofollow")]
    [InlineData("/.resolve")]
    public void A_name_of_the_system_that_leads_anywhere_counts_as_a_share(string folder) =>
        Assert.True(Mounts(("/", "apfs", Local)).IsShare(folder));

    [Fact]
    public void A_list_that_cannot_be_read_is_refused()
    {
        var one = Entry("/", "apfs", Local);

        Assert.Throws<IOException>(() => MacMounts.Read(one.AsSpan(1)));
        Assert.Throws<IOException>(() => MacMounts.Read(new byte[MacMounts.Size]));
        Assert.Throws<IOException>(() => new MacMounts(MacMounts.Read([])));
        Assert.Throws<IOException>(() => Mounts(("/Volumes/Mock", "apfs", Local)));
        // A name without an end.
        one.AsSpan(88, 1024).Fill((byte)'a');
        Assert.Throws<IOException>(() => MacMounts.Read(one));
    }

    /// <summary><c>mount</c> of the system shows the same list, which proves where each field is.</summary>
    [Fact]
    public async Task The_list_of_the_system_is_read_as_mount_shows_it()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Reads the mounts of macOS.");
        // As "/dev/disk1s1 on /System/Volumes/Data (apfs, local, journaled)".
        var shown = (await ChildTest.OutputAsync("/sbin/mount", []))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line =>
                Regex.Match(line, @" on (/.*) \(([^,)]+)(.*)\)$", RegexOptions.NonBacktracking)
            )
            .Select(match =>
                (
                    match.Groups[1].Value,
                    match.Groups[2].Value,
                    match.Groups[3].Value.Contains(", local", StringComparison.Ordinal),
                    match.Groups[3].Value.Contains(", noowners", StringComparison.Ordinal)
                )
            );

        var mounts = MacMounts.Read(MacFile.Mounts());

        Assert.Contains(mounts, mount => mount is { Folder: "/", Type: "apfs", IsLocal: true });
        Assert.Equal(
            shown.Order(),
            mounts
                .Select(mount => (mount.Folder, mount.Type, mount.IsLocal, mount.IgnoresOwners))
                .Order()
        );
        // The number is the one a folder on the drive has. Those on the volume of the system have that of the
        // data volume, which belongs to it.
        const string data = "/System/Volumes/Data";
        var number = mounts.Single(mount => mount.Folder == data).Device;
        foreach (var folder in new[] { "/", data })
        {
            var shownNumber = await ChildTest.OutputAsync("/usr/bin/stat", ["-f", "%d", folder]);
            Assert.Equal(long.Parse(shownNumber, CultureInfo.InvariantCulture), number);
            Assert.Equal(number, new MacFile().StatusOf(folder).Device);
        }
    }

    /// <summary>A file or folder of iCloud, for example, whose content is not here.</summary>
    [Theory]
    [InlineData(0x40000000u, true)]
    [InlineData(0x40000020u, true)]
    // A folder of the system, a compressed file, and one that nobody may remove.
    [InlineData(0x00800000u, false)]
    [InlineData(0x00080020u, false)]
    public void A_file_without_its_content_is_told_by_its_flags(uint flags, bool isAbsent)
    {
        var status = new byte[256];
        status.AsSpan().Fill(0xFF);
        BinaryPrimitives.WriteUInt32LittleEndian(status.AsSpan(116), flags);

        Assert.Equal(isAbsent, MacFile.IsAbsent(status));
    }

    /// <summary><c>stat</c> of the system shows the same flags, which proves where they are.</summary>
    [Fact]
    public async Task The_flags_of_a_file_are_read_as_stat_shows_them()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Reads the flags of macOS.");
        File.WriteAllText(_folder.File("file"), "");
        await ChildTest.OutputAsync("/usr/bin/chflags", ["nodump,hidden", _folder.File("file")]);
        Links.ToFile(_folder.File("link"), _folder.File("file"));

        foreach (var path in new[] { _folder.File("file"), _folder.File("link"), "/Users", "/etc" })
        {
            var shown = await ChildTest.OutputAsync("/usr/bin/stat", ["-f", "%Xf", path]);
            Assert.Equal(
                Convert.ToUInt32(shown.Trim(), 16),
                BinaryPrimitives.ReadUInt32LittleEndian(MacFile.StatusOfName(path).AsSpan(116))
            );
        }
        Assert.Null(MacFile.StatusOfName(_folder.File("none", "a")));
        Assert.Null(MacFile.StatusOfName(_folder.File("file", "a")));
    }

    [Fact]
    public void A_real_folder_is_on_this_computer_under_each_name()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses the folders of macOS.");
        Links.ToFolder(_folder.File("link"), _folder.Path);
        var os = OsTraits.Current;

        Assert.All(
            [_folder.Path, _folder.File("link", "none"), "/System/Volumes/Data/Users", "/Users"],
            path => Assert.False(os.IsOnNetwork(path), path)
        );
        Assert.True(os.IsOnNetwork("/.vol/1/2"));
    }

    /// <summary>macOS mounts something below such a folder at its first use.</summary>
    [Fact]
    public void A_real_folder_that_mounts_a_share_is_on_the_network()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Reads the mounts of macOS.");
        var place = MacMounts
            .Read(MacFile.Mounts())
            .FirstOrDefault(mount => mount.Type == "autofs");
        Assert.SkipWhen(place is null, "No such folder here.");

        Assert.True(OsTraits.Current.IsOnNetwork(Path.Combine(place!.Folder, "none", "a.kdbx")));
    }

    private static MacMounts Mounts(params (string Folder, string Type, uint Flags)[] mounts) =>
        new(
            MacMounts.Read(
                mounts.SelectMany(each => Entry(each.Folder, each.Type, each.Flags)).ToArray()
            )
        );

    private static byte[] Entry(string folder, string type, uint flags, int device = 0)
    {
        var entry = new byte[MacMounts.Size];
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(64), flags);
        BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(48), device);
        Encoding.UTF8.GetBytes(type, entry.AsSpan(72));
        Encoding.UTF8.GetBytes(folder, entry.AsSpan(88));
        Encoding.UTF8.GetBytes("mock", entry.AsSpan(1112));
        return entry;
    }
}

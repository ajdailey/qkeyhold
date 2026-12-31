using System.Buffers.Binary;
using System.Text;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

/// <summary>
/// Where a path of Windows leads. The first tests follow it through a table and run everywhere, the last ones
/// on a real drive. No path of another computer is opened, and its name is of none.
/// </summary>
public sealed class WindowsPathTests : IDisposable
{
    private const string Share = @"\\qkeyhold-test.invalid\share";
    private const string StoredShare = @"\??\UNC\qkeyhold-test.invalid\share";
    private const string Volume = "Volume{01234567-89ab-cdef-0123-456789abcdef}";

    private readonly TemporaryFolder _folder = new();

    /// <summary>What a letter or volume stands for, as the system says it.</summary>
    private readonly Dictionary<string, string> _devices = new()
    {
        ["C:"] = @"\Device\HarddiskVolume3",
        [Volume] = @"\Device\HarddiskVolume7",
        ["M:"] = @"\Device\LanmanRedirector\;M:000000000001\qkeyhold-test.invalid\share",
        ["W:"] = @"\Device\WebDavRedirector\;W:000000000001\qkeyhold-test.invalid\share",
        ["S:"] = @"\??\C:\folder",
        ["P:"] = @"\??\C:\data\deep",
        ["T:"] = @"\??\C:\toshare\below",
        ["U:"] = StoredShare,
        ["O:"] = @"\??\O:\again",
        ["V:"] = @"\Device\VeraCryptVolumeV",
        ["G:"] = @"\Device\Volume{76543210-89ab-cdef-0123-456789abcdef}",
    };

    /// <summary>What is on the drives: folders and files, and links with their target.</summary>
    private readonly Dictionary<string, string> _places = new()
    {
        [@"C:\folder"] = "",
        [@"C:\folder\deep"] = "",
        [@"C:\folder\file.kdbx"] = "",
        [Volume + @"\folder"] = "",
        [@"V:\folder"] = "",
        [@"C:\toshare"] = StoredShare,
        [@"C:\folder\tofile.kdbx"] = StoredShare + @"\a.kdbx",
        [@"C:\plain"] = @"C:\folder",
        [@"C:\junction"] = @"\??\C:\folder",
        [@"C:\mounted"] = @"\??\" + Volume + @"\",
        [Volume + @"\back"] = @"\??\C:\toshare",
        [@"C:\mapped"] = @"\??\M:\",
        [@"C:\folder\beside"] = @"deep",
        [@"C:\folder\up"] = @"..\toshare",
        [@"C:\folder\deep\up"] = @"..\..\folder\.\file.kdbx",
        [@"C:\folder\over"] = @"..\..\..\toshare",
        [@"C:\folder\unclear"] = @"deep\..\file.kdbx",
        [@"C:\rooted"] = @"\folder",
        [@"C:\pipe"] = @"\??\pipe\mock",
        [@"C:\global"] = @"\??\GLOBALROOT\Device\Mup\qkeyhold-test.invalid\share",
        [@"C:\data\deep\up"] = @"..\x",
        [@"C:\data\deep\beside"] = "file",
        [@"C:\data\deep\file"] = "",
        [@"C:\data\x"] = "",
        [@"C:\data"] = "",
        [@"C:\data\deep"] = "",
        [@"C:\j"] = @"\??\C:\data\deep",
        [@"C:\x"] = StoredShare,
        [@"C:\one"] = @"\??\C:\two",
        [@"C:\two"] = @"one",
    };

    private readonly List<string> _asked = [];
    private readonly List<string> _junctions = [];

    /// <summary>
    /// Removes the junctions first and each alone: .NET takes one for a mounted volume when it deletes a folder
    /// with its contents, and the system can refuse that.
    /// </summary>
    public void Dispose()
    {
        foreach (var junction in _junctions)
        {
            Directory.Delete(junction);
        }
        _folder.Dispose();
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\folder\file.kdbx")]
    [InlineData(@"C:\none\a.kdbx")]
    [InlineData(@"C:\folder\file.kdbx\below")]
    [InlineData(@"N:\a.kdbx")]
    [InlineData(@"\\?\C:\folder\file.kdbx")]
    [InlineData(@"\??\C:\folder\file.kdbx")]
    [InlineData(@"\\?\" + Volume + @"\folder")]
    [InlineData(@"C:\plain\file.kdbx")]
    [InlineData(@"C:\junction\deep")]
    [InlineData(@"C:\junction\beside")]
    [InlineData(@"C:\mounted\folder")]
    [InlineData(@"C:\folder\deep\up")]
    [InlineData(@"S:\file.kdbx")]
    [InlineData(@"V:\folder")]
    [InlineData(@"C:\data\deep\up")]
    [InlineData(@"C:\j\beside")]
    [InlineData(@"C:\one")]
    [InlineData(@"O:\a.kdbx")]
    public void A_path_that_stays_on_this_computer(string path) =>
        Assert.False(Leads(path), string.Join(' ', _asked));

    [Theory]
    [InlineData(Share)]
    [InlineData(Share + @"\a.kdbx")]
    [InlineData(@"\\?\UNC\qkeyhold-test.invalid\share\a.kdbx")]
    [InlineData(StoredShare + @"\a.kdbx")]
    [InlineData(@"M:\a.kdbx")]
    [InlineData(@"W:\a.kdbx")]
    [InlineData(@"U:\a.kdbx")]
    [InlineData(@"T:\a.kdbx")]
    [InlineData(@"C:\toshare")]
    [InlineData(@"C:\toshare\none\a.kdbx")]
    [InlineData(@"C:\junction\tofile.kdbx")]
    [InlineData(@"C:\folder\up\a.kdbx")]
    [InlineData(@"C:\folder\over\a.kdbx")]
    [InlineData(@"C:\mounted\back\a.kdbx")]
    [InlineData(@"C:\mapped\a.kdbx")]
    [InlineData(@"S:\up")]
    public void A_path_that_leads_to_a_share(string path)
    {
        Assert.True(Leads(path));

        // Only names on the drives of this computer were asked, never one of the share.
        Assert.All(_asked, each =>
            Assert.Matches(@"^\\\\\?\\(C:|Volume\{[^}]*\})\\(?!.*(invalid|none|a\.kdbx))", each)
        );
    }

    /// <summary>A program for cloud storage makes a drive of the kind of G.</summary>
    [Theory]
    [InlineData(@"G:\a.kdbx")]
    [InlineData(@"C:\folder\unclear")]
    // From the junction this is the link C:\x to a share, from the folder it leads to C:\data\x.
    [InlineData(@"C:\j\up")]
    [InlineData(@"P:\up")]
    [InlineData(@"C:\rooted")]
    [InlineData(@"C:\pipe")]
    [InlineData(@"C:\global")]
    [InlineData(@"\\.\pipe\mock")]
    [InlineData(@"\folder\a.kdbx")]
    [InlineData(@"C:folder")]
    [InlineData(@"C:\folder.\a.kdbx")]
    [InlineData(@"C:\folder/deep")]
    [InlineData(@"C:\folder\NUL")]
    [InlineData("")]
    public void What_nobody_can_judge_counts_as_a_share(string path) => Assert.True(Leads(path));

    [Fact]
    public void Links_that_are_too_many_for_the_system_lead_nowhere()
    {
        for (var i = 0; i <= 63; i++)
        {
            _places[$@"C:\l{i}"] = $"l{i + 1}";
        }
        _places[@"C:\l64"] = StoredShare;

        Assert.False(Leads(@"C:\l0"));
        Assert.True(Leads(@"C:\l2"));
    }

    [Theory]
    [InlineData(0xA000000C, 20)]
    [InlineData(0xA0000003, 16)]
    public void The_target_of_a_link_is_the_one_the_system_follows(uint tag, int start)
    {
        // The name for display comes first and leads elsewhere.
        var data = Stored(tag, start, StoredShare, @"C:\harmless");

        Assert.Equal(StoredShare, WindowsLink.TargetOf(0x410, () => data));
        Assert.Throws<IOException>(() => WindowsLink.TargetOf(0x410, () => data[..^2]));
        Assert.Throws<IOException>(() => WindowsLink.TargetOf(0x410, () => data[..12]));
        Assert.Throws<IOException>(() => WindowsLink.TargetOf(0x410, () => []));
        // Without the attribute it is none.
        Assert.Equal("", WindowsLink.TargetOf(0x10, () => data));
    }

    /// <summary>A file of a cloud folder is a file as long as its content is here.</summary>
    [Theory]
    [InlineData(0x420, 0x9000001A, true)]
    [InlineData(0x420, 0x9000601A, true)]
    [InlineData(0x420, 0x80000013, true)]
    [InlineData(0x400420, 0x9000601A, false)]
    [InlineData(0x40420, 0x9000601A, false)]
    [InlineData(0x1420, 0x9000601A, false)]
    [InlineData(0x400020, 0, false)]
    [InlineData(0x420, 0x9000001C, false)]
    [InlineData(0x420, 0xA000001D, false)]
    public void A_file_without_its_content_is_not_on_this_computer(
        uint attributes,
        uint tag,
        bool isHere
    )
    {
        var isRead = false;
        string Look() => WindowsLink.TargetOf(attributes, () =>
            {
                isRead = true;
                return Stored(tag, 16, "mock", "mock");
            });

        if (isHere)
        {
            Assert.Equal("", Look());
        }
        else
        {
            Assert.Throws<IOException>(Look);
        }
        // Not even what is stored beside a missing content is read.
        Assert.Equal(attributes is 0x420, isRead);
    }

    [Fact]
    public void A_real_path_in_each_form_is_on_this_computer()
    {
        SkipUnlessWindows();
        var os = OsTraits.Current;

        Assert.All(
            [
                _folder.Path,
                @"\\?\" + _folder.Path,
                @"\??\" + _folder.Path,
                _folder.File("none", "a"),
            ],
            path => Assert.False(os.IsOnNetwork(path), path)
        );
    }

    [Fact]
    public async Task A_real_volume_without_a_letter_is_on_this_computer()
    {
        SkipUnlessWindows();
        var root = Path.GetPathRoot(_folder.Path)!;
        // Shows the name of the volume, and changes nothing.
        var name = (await ChildTest.OutputAsync("mountvol.exe", [root, "/L"])).Trim();
        Assert.StartsWith(@"\\?\Volume{", name, StringComparison.Ordinal);

        Assert.False(OsTraits.Current.IsOnNetwork(name + _folder.Path[root.Length..]));
    }

    /// <summary>Junctions need no right that an account can lack.</summary>
    [Fact]
    public async Task A_real_junction_is_followed_on_this_computer()
    {
        SkipUnlessWindows();
        Directory.CreateDirectory(_folder.File("folder", "deep"));
        await JunctionAsync("junction", "folder");
        await JunctionAsync("one", "two");
        await JunctionAsync("two", "one");

        Assert.Equal(
            @"\??\" + _folder.File("folder"),
            WindowsAccess.LinkOf(@"\\?\" + _folder.File("junction"))
        );
        Assert.Equal("", WindowsAccess.LinkOf(@"\\?\" + _folder.File("folder")));
        Assert.Null(WindowsAccess.LinkOf(@"\\?\" + _folder.File("none", "a")));
        Assert.All(
            [
                ["junction"],
                ["junction", "deep"],
                ["junction", "none", "a"],
                ["one", "a"],
            ],
            (string[] parts) =>
                Assert.False(OsTraits.Current.IsOnNetwork(_folder.File(parts)), parts[0])
        );
    }

    /// <summary>The links are only read. Their target has a name that no computer can have.</summary>
    [Fact]
    public async Task A_real_link_to_a_share_is_seen()
    {
        SkipUnlessWindows();
        Directory.CreateDirectory(_folder.File("folder"));
        Links.ToFolder(_folder.File("folder", "share"), Share);
        Links.ToFile(_folder.File("folder", "file.kdbx"), Share + @"\a.kdbx");
        Links.ToFolder(_folder.File("relative"), @"folder\share");
        Links.ToFolder(_folder.File("local"), "folder");
        await JunctionAsync("junction", "folder");

        Assert.All(
            [
                ["folder", "share"],
                ["folder", "share", "none", "a.kdbx"],
                ["folder", "file.kdbx"],
                ["relative", "a.kdbx"],
                ["local", "share", "a.kdbx"],
                ["junction", "share", "a.kdbx"],
            ],
            (string[] parts) =>
                Assert.True(OsTraits.Current.IsOnNetwork(_folder.File(parts)), parts[^1])
        );
        Assert.False(OsTraits.Current.IsOnNetwork(_folder.File("local", "none")));
    }

    /// <summary>
    /// Shows which folder Windows counts a ".." from when a junction comes before the link. Both are allowed
    /// here, as it is documented nowhere; neither may count as on this computer.
    /// </summary>
    [Fact]
    public async Task A_real_link_that_goes_up_behind_a_junction_is_not_judged()
    {
        SkipUnlessWindows();
        foreach (
            var folder in (string[][])
                [
                    ["data", "deep"],
                    ["data", "x"],
                    ["x"],
                ]
        )
        {
            Directory.CreateDirectory(_folder.File(folder));
        }
        File.WriteAllText(_folder.File("data", "x", "file"), "behind the junction");
        File.WriteAllText(_folder.File("x", "file"), "beside the junction");
        Links.ToFolder(_folder.File("data", "deep", "up"), @"..\x");
        await JunctionAsync("j", Path.Combine("data", "deep"));
        var os = OsTraits.Current;

        var reached = os.FileId(_folder.File("j", "up", "file"));

        var (behind, beside) = (
            os.FileId(_folder.File("data", "x", "file")),
            os.FileId(_folder.File("x", "file"))
        );
        Assert.NotEqual(behind, beside);
        Assert.Contains(reached, new[] { behind, beside });
        TestContext.Current.TestOutputHelper!.WriteLine(
            $"Windows counts from the folder {(reached == behind ? "behind" : "with")} the junction."
        );
        Assert.True(os.IsOnNetwork(_folder.File("j", "up", "file")));
        Assert.False(os.IsOnNetwork(_folder.File("data", "deep", "up", "file")));
    }

    private bool Leads(string path)
    {
        try
        {
            return WindowsPath.LeadsToShare(
                path,
                _devices.GetValueOrDefault,
                each =>
                {
                    _asked.Add(each);
                    Assert.StartsWith(@"\\?\", each, StringComparison.Ordinal);
                    return _places.GetValueOrDefault(each[4..]);
                },
                new WindowsTraits().IsFileName
            );
        }
        finally
        {
            Assert.InRange(_asked.Count, 0, 200);
        }
    }

    /// <summary>What a drive stores for a link: numbers, the name for display, then the target.</summary>
    private static byte[] Stored(uint tag, int start, string target, string shown)
    {
        var (first, second) = (Encoding.Unicode.GetBytes(shown), Encoding.Unicode.GetBytes(target));
        byte[] data = [.. new byte[start], .. first, .. second];
        BinaryPrimitives.WriteUInt32LittleEndian(data, tag);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), (ushort)(data.Length - 8));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(8), (ushort)first.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(10), (ushort)second.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(14), (ushort)first.Length);
        return data;
    }

    private async Task JunctionAsync(string name, string target)
    {
        await ChildTest.OutputAsync(
            "cmd.exe",
            ["/d", "/c", "mklink", "/J", _folder.File(name), _folder.File(target)]
        );
        _junctions.Add(_folder.File(name));
    }

    private static void SkipUnlessWindows() =>
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses a drive of Windows.");
}

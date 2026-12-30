using System.Text;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>The place and version of a database in its recovery file.</summary>
public sealed class LocalNoteTests : StoreTest
{
    [Theory]
    [InlineData("mock.kdbx")]
    [InlineData("a b\tc.kdbx")]
    [InlineData("line\nend.kdbx")]
    public async Task Another_process_reads_what_was_written(string name)
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows() && name.Any(char.IsControl),
            "No name on Windows."
        );
        var path = Path.Combine(Home, name);
        File.WriteAllText(path, Old);
        var store = Store();
        var stamp = await StampAsync(store, path);

        var text = store.Describe(Reference(store, path), stamp);
        var recalled = Store().Recall(text);

        Assert.NotNull(recalled);
        Assert.Equal(name, recalled.Value.Database.Name);
        Assert.True(recalled.Value.Stamp.HasSameContent(stamp));
        Is<SaveResult.Saved>(
            await store.SaveAsync(
                recalled.Value.Database,
                new MockContent(New),
                store.Locate(recalled.Value.Database, recalled.Value.Stamp),
                Cancel
            )
        );
    }

    /// <summary>The program and the database are on one drive, which has another letter now.</summary>
    [Fact]
    public async Task A_portable_program_finds_the_database_under_another_drive()
    {
        var first = Folder.File("first");
        var second = Folder.File("second");
        Directory.CreateDirectory(Path.Combine(first, "safe"));
        var path = Path.Combine(first, "safe", "mock.kdbx");
        File.WriteAllText(path, Old);
        var store = Portable(first);
        var text = store.Describe(store.Refer(path, first), await StampAsync(store, path));
        Directory.Move(first, second);

        var recalled = Portable(second).Recall(text);

        Assert.DoesNotContain("first", Encoding.UTF8.GetString(text), StringComparison.Ordinal);
        Assert.NotNull(recalled);
        var place = recalled.Value.Database;
        Is<SaveResult.Saved>(
            await Portable(second)
                .SaveAsync(
                    place,
                    new MockContent(New),
                    Portable(second).Locate(place, recalled.Value.Stamp),
                    Cancel
                )
        );
        Assert.Equal(New, File.ReadAllText(Path.Combine(second, "safe", "mock.kdbx")));
        Assert.Null(
            Portable(second)
                .Recall(
                    Encoding.UTF8.GetBytes(
                        Encoding
                            .UTF8.GetString(text)
                            .Replace("safe/", "../../safe/", StringComparison.Ordinal)
                    )
                )
        );
        // Without a carried drive nobody knows where it is.
        Assert.Null(Store().Recall(text));

        static LocalStore Portable(string root)
        {
            var os = new Drive(OsTraits.Current.RealPath(root));
            return StoreAt(Path.Combine(root, "program", "backups"), os, isPortable: true);
        }
    }

    /// <summary>The file can come from anybody who knows the password.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1\n2\nHASH\nfull\n")]
    [InlineData("1\n2\nHASH\nfull\nrelative/mock.kdbx")]
    [InlineData("1\n2\nHASH\ndrive\nmock.kdbx")]
    [InlineData("1\n2\nHASH\ndrive\na/../../mock.kdbx")]
    [InlineData("1\n2\nHASH\nother\n/mock.kdbx")]
    [InlineData("x\n2\nHASH\nfull\n/mock.kdbx")]
    [InlineData("1\n-2\nHASH\nfull\n/mock.kdbx")]
    [InlineData("1\n9223372036854775807\nHASH\nfull\n/mock.kdbx")]
    [InlineData("1\n2\nshort\nfull\n/mock.kdbx")]
    public void A_text_that_says_something_else_is_none(string text) =>
        Assert.Null(
            Store()
                .Recall(
                    Encoding.UTF8.GetBytes(
                        text.Replace("HASH", new string('a', 64), StringComparison.Ordinal)
                    )
                )
        );

    /// <summary>A path of its own is none on the carried drive, and must not lead away from it.</summary>
    [Fact]
    public void A_full_path_after_the_word_for_the_drive_is_none()
    {
        var os = new Drive(OsTraits.Current.RealPath(Folder.Path));
        var store = StoreAt(Path.Combine(Folder.Path, "program", "backups"), os, isPortable: true);

        Assert.NotNull(Recall("home/mock.kdbx"));
        Assert.Null(Recall(OsTraits.Current.RealPath(FilePath)));

        (DatabaseReference, DatabaseStamp)? Recall(string path) =>
            store.Recall(Encoding.UTF8.GetBytes($"1\n2\n{new string('a', 64)}\ndrive\n{path}"));
    }

    /// <summary>
    /// The text can come from somebody else, and a question to a path of Windows can contact another
    /// computer.
    /// </summary>
    [Fact]
    public void A_place_is_read_without_a_look_at_it()
    {
        var circle = Path.Combine(Home, "circle.kdbx");
        Links.ToFile(circle, circle);
        var os = new Untouched();
        foreach (var path in (string[])[Home, circle, Folder.File("none", "mock.kdbx")])
        {
            var recalled = StoreAt(BackupRoot, os)
                .Recall(Encoding.UTF8.GetBytes($"1\n2\n{new string('a', 64)}\nfull\n{path}"));

            Assert.Equal(Path.GetFileName(path), recalled!.Value.Database.Name);
        }
        Assert.Equal(0, os.Questions);
    }

    /// <summary>Counts the questions for a place.</summary>
    private sealed class Untouched : PassThroughTraits
    {
        internal int Questions { get; private set; }

        public override string? FolderId(string folder)
        {
            Questions++;
            return base.FolderId(folder);
        }

        public override FileStream OpenExisting(string path, FileAccess access, FileShare share)
        {
            Questions++;
            return base.OpenExisting(path, access, share);
        }

        protected override string? RealName(string path)
        {
            Questions++;
            return base.RealName(path);
        }
    }

    /// <summary>A folder in the place of a drive that is mounted under different names.</summary>
    private sealed class Drive(string root) : PassThroughTraits
    {
        public override string DriveOf(string path) =>
            path.StartsWith(root, StringComparison.Ordinal) ? root : base.DriveOf(path);
    }
}

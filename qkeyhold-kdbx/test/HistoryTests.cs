using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The earlier versions of entries.</summary>
public sealed class HistoryTests : EditTest
{
    [Theory]
    [InlineData(3, -1, 3)]
    [InlineData(0, -1, 0)]
    [InlineData(-1, -1, 9)]
    // A version has 5 + 1 and 8 + 100 bytes.
    [InlineData(-1, 114 * 4, 4)]
    [InlineData(-1, (114 * 4) - 1, 3)]
    [InlineData(2, 114 * 4, 2)]
    [InlineData(-1, 0, 0)]
    public void The_history_stays_within_its_limits(int items, long size, int expected)
    {
        Editor.SetHistoryLimits(items, size);
        var entry = Entry("0", ("Password", new string('x', 100), true));
        for (var i = 1; i < 10; i++)
        {
            Mock.Set(Editor, entry, "Title", $"{i}");
        }

        Assert.Equal(
            Enumerable.Range(9 - expected, expected).Select(i => $"{i}"),
            entry.History!.Items.Select(old => MockContent.Field(old, "Title").Text())
        );
    }

    [Fact]
    public void A_file_without_limits_keeps_every_version()
    {
        (Database.Meta.HistoryMaxItems, Database.Meta.HistoryMaxSize) = (null, null);
        var entry = Entry("0");
        for (var i = 1; i <= 20; i++)
        {
            Mock.Set(Editor, entry, "Title", $"{i}");
        }
        Assert.Equal(20, entry.History!.Items.Count);
    }

    [Fact]
    public void A_version_is_restored_and_deleted()
    {
        var entry = Entry("a");
        Later();
        Mock.Set(Editor, entry, "Title", "b");
        var first = entry.History!.Items[0];
        Later();

        Editor.RestoreVersion(entry, first);

        Assert.Equal("a", MockContent.Field(entry, "Title").Text());
        Assert.Equal(Clock.Seconds, entry.Times!.Modified);
        Assert.Equal(
            ["a", "b"],
            entry.History.Items.Select(old => MockContent.Field(old, "Title").Text())
        );
        Editor.DeleteVersion(entry, first);
        Assert.Equal("b", MockContent.Field(Assert.Single(entry.History.Items), "Title").Text());
        Refused(EditError.NotFound, () => Editor.DeleteVersion(entry, first));
        Refused(EditError.NotFound, () => Editor.RestoreVersion(entry, entry));
        // A version cannot be changed itself.
        Refused(EditError.NotFound, () => Editor.Change(entry.History.Items[0], _ => { }));
    }

    /// <summary>
    /// No client writes a history inside a history, but a file can have one, and its versions are
    /// versions like the others.
    /// </summary>
    [Fact]
    public void Versions_inside_a_version_are_written_and_counted()
    {
        const string Data =
            "<CustomData><Item><Key>a</Key><LastModificationTime>8HBy3Q4AAAA=</LastModificationTime></Item></CustomData>";
        var inner = MockFile.Entry(
            $"<QualityCheck>False</QualityCheck>{Data}"
                + "<Binary><Key>f</Key><Value>AQID</Value></Binary>"
        );
        using var database = MockDocument.Open(
            MockFile.Version4(
                MockFile.Wrap(
                    MockFile.Entry(
                        $"<History>{MockFile.Entry($"<History>{inner}{inner}</History>")}</History>"
                    )
                )
            )
        );
        Assert.Empty(database.ReadOnlyReasons);
        Assert.Equal(new DatabaseContents(1, 1, 3, 2), database.Contents);

        var editor = Mock.Editor(database);
        var entry = database.Root.Group.Entries[0];
        Mock.Attach(editor, entry, "g", [1, 2, 3]);
        var nested = entry.History!.Items[0].History!.Items;
        // The content is there already, however deep.
        Assert.Same(nested[0].Attachments[0].Content, entry.Attachments[0].Content);

        using var key = Saved.Key();
        var (result, file) = Saved.Write(database, key);
        Assert.Equal(
            [NewerContent.QualityCheck, NewerContent.CustomDataTimes],
            Assert.IsType<WriteResult.Written>(result).NewerContent
        );
        using var again = MockDocument.Open(file);
        Assert.Empty(ModelComparison.Differences(database, again));
    }

    /// <summary>What a version holds in versions of its own counts with it.</summary>
    [Fact]
    public void Versions_inside_a_version_count_for_the_size()
    {
        var inner = MockFile.Entry($"<Tags>{new string('a', 500)}</Tags>");
        using var database = MockDocument.Open(
            MockFile.Version4(
                MockFile.Wrap(
                    MockFile.Entry(
                        $"<History>{MockFile.Entry($"<History>{inner}</History>")}</History>"
                    )
                )
            )
        );
        var editor = Mock.Editor(database);
        var entry = database.Root.Group.Entries[0];
        editor.SetHistoryLimits(-1, 499);
        Mock.Set(editor, entry, "Title", "a");
        Assert.Null(Assert.Single(entry.History!.Items).History);
    }
}

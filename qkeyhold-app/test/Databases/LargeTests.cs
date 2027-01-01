using System.Diagnostics;
using System.Globalization;
using System.Text;
using QKeyhold.App.Command;
using QKeyhold.App.View;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.App.Tests.Databases;

/// <summary>Large databases, and ones made to be a burden.</summary>
public sealed class LargeTests(ITestOutputHelper output) : DatabaseTest
{
    private const int _entries = 100_000;

    /// <summary>Run it by hand below a load of 12; the bound of 50 ms holds for the UI thread.</summary>
    [Fact(Explicit = true)]
    public void Times_and_memory_of_100_000_entries()
    {
        var path = Write("mock.kdbx", Large());
        for (var round = 0; round < 3; round++)
        {
            Choose(path);
            Measure("choose to first table", Unlock);
            Read();
            Window.Choose(CommandId.CloseTab);
        }
        Open(path);
        var database = Reader.Opened[^1];
        var before = GC.GetTotalMemory(forceFullCollection: true);
        object? list = null;
        Measure("list", () => list = database.List(Cancel));
        output.WriteLine(
            $"list: {(GC.GetTotalMemory(forceFullCollection: true) - before) >> 10} KB"
        );
        GC.KeepAlive(list);
        foreach (var column in Enum.GetValues<EntryColumn>())
        {
            Tab.Calls.Clear();
            Measure($"sort by {column}, to the table", () =>
            {
                Tab.Sort(column);
                Services.Ui.RunUntil(() => Tab.Calls.Count > 0);
            });
        }
        for (var i = 0; i < 3; i++)
        {
            Measure("UI: group", () => Tab.SelectGroup((i % 2) + 1));
            Measure("UI: root group", () => Tab.SelectGroup(0));
            Measure("UI: toggle", () => Tab.ToggleGroup(1));
            Measure("UI: 60 rows", () => Rows(60));
        }
        Measure("details", Read);
        Measure("UI: lock", () => Window.Choose(CommandId.Lock));
        Measure("lock to cleared", () => SpinWait.SpinUntil(() => Reader.IsCleared));
    }

    [Fact]
    public void Each_group_of_100_000_entries_lists_its_own()
    {
        Open(Write("mock.kdbx", Large()));

        Assert.Equal(_entries, Tab.Entries!.Count);
        Assert.Equal(_entries, Tab.Groups![0].Count);
        Tab.SelectGroup(1);
        Assert.Equal(1000, Tab.Entries.Count);
        Assert.StartsWith("Mock ", Tab.Entries[999].Title.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_million_groups_open_and_lock(bool isDeep)
    {
        const int groups = 999_990;
        var depth = isDeep ? 240 : 1;
        var branch =
            string.Concat(Enumerable.Repeat("<Group><IsExpanded>True</IsExpanded>", depth))
            + string.Concat(Enumerable.Repeat("</Group>", depth));
        var text = new StringBuilder(MockFile.Wrap("{0}"))
            .Replace("{0}", string.Concat(Enumerable.Repeat(branch, groups / depth)))
            .ToString();
        Choose(
            Write(
                "mock.kdbx",
                new MockFile { RawDocument = Encoding.UTF8.GetBytes(text), BlockSize = 1 << 20 }
                    .WithFields4()
                    .Build()
            )
        );
        Unlock();
        var count = (groups / depth * depth) + 1;
        Assert.Equal(count, Tab.Groups!.Count);
        Assert.Equal(depth, Tab.Groups[depth].Level);

        Measure("UI: close a group", () => Tab.ToggleGroup(isDeep ? 1 : 0));

        Assert.Equal(isDeep ? count - depth + 1 : 1, Tab.Groups.Count);
        Measure("UI: open it", () => Tab.ToggleGroup(isDeep ? 1 : 0));
        Measure("UI: last group", () => Tab.SelectGroup(count - 1));
        Measure("UI: lock", () => Window.Choose(CommandId.Lock));
        await ClearedAsync();
    }

    [Fact]
    public void Texts_made_to_be_a_burden_are_cut_and_marked()
    {
        var hidden = string.Concat(Enumerable.Repeat("\u202e\u200b", 500_000));
        var name = new string('n', 1_000_000);
        var more =
            $"<Tags>{string.Concat(Enumerable.Repeat("t;", 300_000))}</Tags>"
            + Field("Notes", new string('x', 2_000_000))
            + string.Concat(Enumerable.Range(0, 5000).Select(i => Field($"{i}", "v")))
            + Field(name, "v");
        Open(
            Write(
                "mock.kdbx",
                Entry("a" + hidden, new string('u', 3_000_000), "https://" + name, more)
                    + Group("g" + hidden, "")
            )
        );

        Measure("UI: rows", () => Rows(1));
        Read();

        Assert.Equal("a...", Tab.Entries![0].Title.Text);
        Assert.Equal("g...", Tab.Groups![1].Name.Text);
        var details = Tab.Details!;
        Assert.Equal((200, 200), (details.Tags.Count, details.Fields.Count));
        Assert.Contains("304601", details.More, StringComparison.Ordinal);
        Assert.EndsWith("xxx...", details.Notes.Text, StringComparison.Ordinal);
        Assert.InRange(details.Notes.Text.Length, 1000, 40_000);
    }

    private static byte[] Large()
    {
        var random = new SeededRandom(TestSettings.FuzzSeed);
        var text = new StringBuilder("<KeePassFile><Meta/><Root><Group>").Append(Id());
        for (var i = 0; i < _entries; i++)
        {
            if (i % 1000 == 0)
            {
                text.Append(i == 0 ? "" : "</Group>")
                    .Append(CultureInfo.InvariantCulture, $"<Group>{Id()}<Name>Group {i}</Name>");
            }
            var number = random.Next(1_000_000);
            text.Append(
                Entry(
                    $"Mock {number}",
                    $"user-{number % 977}",
                    $"https://host-{number}.example.invalid/login",
                    Field("Password", $"mock-{number}", isProtected: false)
                        + Field("Notes", "Some words of a usual length.")
                )
            );
        }
        text.Append("</Group></Group></Root></KeePassFile>");
        return new MockFile
        {
            RawDocument = Encoding.UTF8.GetBytes(text.ToString()),
            BlockSize = 1 << 20,
        }
            .WithFields4()
            .Build();
    }

    private void Rows(int count)
    {
        for (var i = 0; i < count; i++)
        {
            _ = Tab.Entries![i];
        }
        _ = Tab.Groups![0];
    }

    private void Read()
    {
        Tab.SelectEntry(0);
        Services.Ui.RunUntil(() => Tab.Details is not null);
    }

    private void Measure(string what, Action action)
    {
        var start = Stopwatch.GetTimestamp();
        action();
        output.WriteLine($"{what}: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms");
    }
}

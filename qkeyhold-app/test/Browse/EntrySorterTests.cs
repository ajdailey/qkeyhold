using System.Globalization;
using QKeyhold.App.Browse;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;

namespace QKeyhold.App.Tests.Browse;

public sealed class EntrySorterTests
{
    private static readonly CultureInfo _english = CultureInfo.GetCultureInfo("en-US");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public void Case_and_accents_come_after_the_letters() =>
        Assert.Equal(
            ["a", "\u00c1b", "abc", "B", "\u00e9", "f"],
            Sorted("f", "B", "abc", "a", "\u00e9", "\u00c1b")
        );

    [Fact]
    public void Equal_and_empty_ones_stay_in_file_order_in_both_directions()
    {
        string?[] titles = ["b", null, "A", "", "a"];

        Assert.Equal([2, 4, 0, 1, 3], Places(titles, new EntryOrder(EntryColumn.Title)));
        Assert.Equal([0, 2, 4, 1, 3], Places(titles, new EntryOrder(EntryColumn.Title, true)));
    }

    [Fact]
    public void Entries_without_any_text_sort() =>
        Assert.Equal([0, 1], Places([null, ""], new EntryOrder(EntryColumn.Title)));

    /// <summary>A ligature that stands for a phrase makes the longest keys there are.</summary>
    [Fact]
    public void Long_texts_sort_by_their_start()
    {
        var phrase = new string('\ufdfa', 5000);
        string[] titles = ["b" + phrase, "a" + phrase, "a" + new string('z', 5000)];

        Assert.Equal([2, 1, 0], Places(titles, new EntryOrder(EntryColumn.Title)));
    }

    /// <summary>As the program compares, over more than one array of keys.</summary>
    [Fact]
    public void Many_entries_sort_as_a_comparison_does()
    {
        var random = new SeededRandom(TestSettings.FuzzSeed);
        var titles = Enumerable
            .Range(0, 60_000)
            .Select(_ => $"Mock {random.Next(1_000_000)} entry")
            .ToArray();

        var places = Places(titles, new EntryOrder(EntryColumn.Title));

        for (var i = 1; i < places.Length; i++)
        {
            var order = _english.CompareInfo.Compare(
                titles[places[i - 1]],
                titles[places[i]],
                CompareOptions.IgnoreCase
            );
            Assert.True(order < 0 || (order == 0 && places[i - 1] < places[i]));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_keys_are_clear_after_the_sort_and_after_a_failure(bool fails)
    {
        var bytes = new List<byte[]>();
        var characters = new List<char[]>();
        SecretBytes.Made.Value = bytes.Add;
        SecretCharacters.Made.Value = characters.Add;
        var entries = Entries("mock-one", "mock-two");
        if (fails)
        {
            entries.Add(Entry(2, new MockText("mock-three") { Fails = true }));
            Assert.Throws<InvalidOperationException>(() => Sort(entries, Cancel));
        }
        else
        {
            Sort(entries, Cancel);
        }

        Assert.Equal((2, 1), (bytes.Count, characters.Count));
        Assert.All(bytes, each => Assert.False(each.AsSpan().ContainsAnyExcept((byte)0)));
        Assert.All(characters, each => Assert.False(each.AsSpan().ContainsAnyExcept('\0')));
    }

    [Fact]
    public void A_cancel_in_the_middle_of_the_comparisons_ends_the_sort()
    {
        var bytes = new List<byte[]>();
        SecretBytes.Made.Value = bytes.Add;
        using var cancel = new CancellationTokenSource();
        var entries = Entries([.. Enumerable.Range(0, 50_000).Select(i => $"{i * 7919 % 50_000}")]);
        // The last text is copied right before the first comparison.
        entries[^1] = Entry(entries.Count - 1, new CancelingText(cancel));

        Assert.Throws<OperationCanceledException>(() => Sort(entries, cancel.Token));

        Assert.All(bytes, each => Assert.False(each.AsSpan().ContainsAnyExcept((byte)0)));
    }

    private static string[] Sorted(params string[] titles) =>
        [.. Places(titles, new EntryOrder(EntryColumn.Title)).Select(place => titles[place])];

    private static int[] Places(string?[] titles, EntryOrder order) =>
        EntrySorter.Sort(Entries(titles), order, _english, Cancel);

    private static int[] Sort(List<EntryItem> entries, CancellationToken cancel) =>
        EntrySorter.Sort(entries, new EntryOrder(EntryColumn.Title), _english, cancel);

    private static List<EntryItem> Entries(params string?[] titles) =>
        [.. titles.Select((title, i) => Entry(i, title is null ? null : new MockText(title)))];

    private static EntryItem Entry(int index, IPrivateText? title) =>
        new()
        {
            Index = index,
            Group = 0,
            Title = title,
        };

    private sealed class CancelingText(CancellationTokenSource cancel) : IPrivateText
    {
        public int Length => 0;

        public int CopyTo(Span<char> target)
        {
            cancel.Cancel();
            return 0;
        }
    }
}

using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// The version that loses is never dropped by the merge while a history is kept at all, and everything that is
/// gone is counted.
/// </summary>
public sealed class MergeLimitTests : MergeTest
{
    private readonly KdbxEntry _entry;
    private readonly KdbxEditor _editor;

    public MergeLimitTests()
    {
        At(0);
        _editor = Mock.Editor(Base, Clock);
        _entry = Mock.Entry(_editor, Base.Root.Group, ("Notes", "0", false));
    }

    /// <summary>A phone changed the entry once, and the computer many times since, or the phone is behind.</summary>
    [Theory]
    [InlineData(5)]
    [InlineData(-5)]
    public void The_loser_stays_when_it_is_the_oldest(int phone)
    {
        _editor.SetHistoryLimits(3, -1);
        var (open, other) = Both();
        Set(other, phone);
        Set(open, 11, 12, 13, 14, 15);

        var item = Assert.Single(Merge(open, other).Items);

        Assert.Equal($"15: {phone} 13 14", Describe(open));
        // The first one, which the computer had dropped before, and one more.
        Assert.Equal((MergeLoser.ToHistory, 2), (item.Loser, item.DroppedVersions));
    }

    /// <summary>
    /// The computer never had the first change of the phone, and its full history looks as if it had dropped it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_version_that_only_the_loser_had_is_counted(bool isTurned)
    {
        _editor.SetHistoryLimits(3, -1);
        var (computer, phone) = Both();
        Set(phone, 5, 6);
        Set(computer, 11, 12, 13, 14);
        var (open, other) = isTurned ? (phone, computer) : (computer, phone);

        var item = Assert.Single(Merge(open, other).Items);

        Assert.Equal("14: 6 12 13", Describe(open));
        // 0, 5 and 11.
        Assert.Equal(3, item.DroppedVersions);
    }

    /// <summary>
    /// A merge put an old version of the phone into the history here. The computer that wins never had it, and
    /// its file is the same as if an edit there had dropped it.
    /// </summary>
    [Fact]
    public void A_version_that_an_earlier_merge_kept_is_counted_when_it_goes()
    {
        _editor.SetHistoryLimits(2, -1);
        var phone = Open();
        Set(phone, 1);
        Set(new Side(Base, _editor), 2, 3, 4);
        var (open, computer) = Both();
        Merge(open, phone);
        Assert.Equal("4: 1 3", Describe(open));
        Set(computer, 5);
        Assert.Equal("5: 3 4", Describe(computer));

        var item = Assert.Single(Merge(open, computer).Items);

        Assert.Equal("5: 3 4", Describe(open));
        Assert.Equal((MergeLoser.InHistory, 1), (item.Loser, item.DroppedVersions));
    }

    /// <summary>
    /// A version larger than the size limit stays when it loses, and is one of many afterwards: with one more
    /// in each round the file would grow without end.
    /// </summary>
    [Theory]
    [InlineData(3)]
    [InlineData(-1)]
    public void Large_versions_do_not_pile_up_over_many_merges(int items)
    {
        _editor.SetHistoryLimits(items, 200);
        var (open, other) = Both();
        for (var round = 1; round <= 6; round++)
        {
            At(10 * round);
            open.Set(_entry, "Notes", new string('x', 300 + round));
            At((10 * round) + 1);
            other.Editor.Change(other.Root, draft => draft.Notes = $"{round}");
            Merge(open, other);
            other = Open(open.Database);

            Assert.InRange(
                open.Entry(_entry).History!.Items.Count(each => ModelCopy.Size(each) > 200),
                0,
                1
            );
        }
    }

    /// <summary>
    /// One device has a history above its limit, as after a merge that kept a version, and nobody edits. The
    /// longer one stays, whichever side has it.
    /// </summary>
    [Theory]
    [InlineData(2, -1)]
    [InlineData(-1, 20)]
    [InlineData(0, -1)]
    public void Devices_that_only_merge_come_to_rest(int items, int size)
    {
        Set(new Side(Base, _editor), 1, 2, 3);
        _editor.SetHistoryLimits(items, size);
        var (one, two) = Both();
        two.Entry(_entry).History!.ItemList.RemoveRange(0, 2);

        Merge(two, Open(one.Database));
        Merge(one, Open(two.Database));

        var expected = items == 0 ? "3: " : "3: 0 1 2";
        Assert.Equal((expected, expected), (Describe(one), Describe(two)));
        Assert.True(Plan(one.Database, two.Database).IsEmpty);
    }

    /// <summary>A limit of 0 drops nothing by itself. A merge that adds no version is no reason to do it either.</summary>
    [Theory]
    [InlineData(false, "2: 0 1")]
    [InlineData(true, "3: 0 1 2")]
    public void A_limit_of_none_does_not_cut_a_history_that_gets_nothing(
        bool isChanged,
        string expected
    )
    {
        Set(new Side(Base, _editor), 1, 2);
        var (open, other) = Both();
        if (isChanged)
        {
            Set(open, 3);
        }
        At(4);
        open.Editor.SetHistoryLimits(0, -1);

        Merge(open, other);

        Assert.Equal(expected, Describe(open));
    }

    /// <summary>A large attachment was added there, and another part changed here later.</summary>
    [Fact]
    public void A_loser_above_the_size_limit_stays_and_costs_no_other_version()
    {
        _editor.SetHistoryLimits(10, 200);
        Mock.Set(_editor, _entry, "Notes", "1");
        var (open, other) = Both();
        At(5);
        Mock.Attach(other.Editor, other.Entry(_entry), "scan", new byte[5000]);
        Set(open, 6);

        var item = Assert.Single(Merge(open, other).Items);

        Assert.Equal("6: 0 1 1", Describe(open));
        Assert.Equal(5000, open.Entry(_entry).History!.Items[2].Attachments[0].Content!.Length);
        Assert.Equal((MergeLoser.ToHistory, 0), (item.Loser, item.DroppedVersions));

        // A second computer merges the result, where that version is one of the history.
        var second = Open();
        Set(second, 6);
        Merge(second, Open(open.Database));
        Assert.Equal("6: 0 1 1", Describe(second));

        // The next change cuts as always.
        Set(open, 7);
        Assert.DoesNotContain(open.Entry(_entry).History!.Items, each =>
            each.Attachments.Count > 0
        );
    }

    /// <summary>Within the size limit the loser takes the place of the oldest.</summary>
    [Fact]
    public void Older_versions_go_first_for_the_size_too()
    {
        _editor.SetHistoryLimits(-1, 3 * ModelCopy.Size(_entry));
        var (open, other) = Both();
        Set(other, 1);
        Set(open, 5, 6, 7);

        var item = Assert.Single(Merge(open, other).Items);

        Assert.Equal("7: 1 5 6", Describe(open));
        Assert.Equal(1, item.DroppedVersions);
    }

    /// <summary>
    /// A large version has no room, and an older one does. If that went too, the next merge with the same file
    /// would bring it back.
    /// </summary>
    [Fact]
    public void An_older_version_with_room_stays_beside_a_large_one_without()
    {
        Set(new Side(Base, _editor), 1, 2);
        var (open, other) = Both();
        At(3);
        Mock.Attach(other.Editor, other.Entry(_entry), "scan", new byte[240]);
        other.Editor.Change(other.Entry(_entry), draft => draft.RemoveAttachment("scan"));
        Set(other, 4);
        Set(open, 5);
        // The large one has 250 bytes, the others 6 each.
        const long limit = 256;
        (open.Database.Meta.HistoryMaxSize, other.Database.Meta.HistoryMaxSize) = (limit, limit);

        // It merges the result with the other version once more.
        var item = Assert.Single(Merge(open, other).Items);

        Assert.Equal("5: 0 1 2 2 4", Describe(open));
        Assert.All(open.Entry(_entry).History!.Items, each => Assert.Empty(each.Attachments));
        Assert.Equal(1, item.DroppedVersions);
    }

    /// <summary>Without a history the plan names it, also when only the other version changes by it.</summary>
    [Theory]
    [InlineData(0, -1)]
    [InlineData(-1, 0)]
    public void Without_a_history_the_loser_is_named_as_lost(int items, int size)
    {
        _editor.SetHistoryLimits(items, size);
        var (open, other) = Both();
        Set(other, 1);
        Set(open, 2);

        var plan = Merge(open, other);

        var item = Assert.Single(plan.Items);
        Assert.Equal((MergeLoser.Lost, MergeSide.Open), (item.Loser, item.Source));
        Assert.True(item.ChangesDatabase);
        Assert.True(plan.ChangesDatabase);
        Assert.Equal("2: ", Describe(open));
    }

    /// <summary>
    /// The edit had dropped the oldest version, and nothing in the files says that it was not a merge. The open
    /// database stays as it is when the edit was made there.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void What_an_edit_dropped_before_counts_too(bool isOpen, bool bySize)
    {
        _editor.SetHistoryLimits(bySize ? -1 : 2, bySize ? 2 * ModelCopy.Size(_entry) : -1);
        Set(new Side(Base, _editor), 1, 2);
        var (open, other) = Both();
        Set(isOpen ? open : other, 5);

        var item = Assert.Single(Merge(open, other).Items);

        Assert.Equal("5: 1 2", Describe(open));
        Assert.Equal((MergeLoser.InHistory, 1), (item.Loser, item.DroppedVersions));
        Assert.Equal(!isOpen, item.ChangesDatabase);
    }

    /// <summary>Nothing is dropped from a history that has all of the other.</summary>
    [Fact]
    public void Only_what_is_gone_counts()
    {
        _editor.SetHistoryLimits(2, -1);
        var (open, other) = Both();
        Set(open, 9);
        open.Entry(_entry).History = null;
        Set(other, 1, 2);
        Set(other, 9);

        var item = Assert.Single(Merge(open, other).Items);

        Assert.Equal("9: 1 2", Describe(open));
        Assert.Equal((MergeParts.History, 0), (item.Parts, item.DroppedVersions));

        var (third, fourth) = Both();
        Set(third, 3);
        Set(fourth, 1, 2, 9);
        item = Assert.Single(Merge(fourth, third).Items);
        Assert.Equal("9: 2 3", Describe(fourth));
        Assert.Equal(2, item.DroppedVersions);
    }

    /// <summary>
    /// A version with a time in the future is never the oldest, so newer ones go before it until it is
    /// deleted.
    /// </summary>
    [Fact]
    public void A_version_with_a_future_time_stays_longest()
    {
        _editor.SetHistoryLimits(2, -1);
        var (open, other) = Both();
        Set(other, 9000);
        Set(open, 1);
        Merge(open, other);
        for (var hour = 2; hour < 8; hour += 2)
        {
            var next = Open(open.Database);
            Set(next, hour);
            Set(open, hour + 1);
            Merge(open, next);
        }

        Assert.Contains("9000", Describe(open), StringComparison.Ordinal);
    }

    /// <summary>The same content set again later is another version, which nothing in the other proves older.</summary>
    [Fact]
    public void An_earlier_content_that_was_set_again_wins_by_its_time()
    {
        Set(new Side(Base, _editor), 1);
        var (open, other) = Both();
        Set(open, 2);
        Set(other, 3);
        Mock.Set(other.Editor, other.Entry(_entry), "Notes", "1");

        Merge(open, other);

        Assert.Equal("1: 0 1 2 3", Describe(open));
    }

    /// <summary>
    /// A client restored an earlier version with its old time, so the present version is also one of the
    /// history of the other. It becomes no version of itself.
    /// </summary>
    [Fact]
    public void A_present_version_is_not_added_to_its_own_history()
    {
        Set(new Side(Base, _editor), 5);
        var (open, other) = Both();
        Set(other, 6);
        // Both histories hold the other's present version, so the time decides.
        open.Entry(_entry).Times!.Modified = Hour(7);
        Add(open, other);
        other.Entry(_entry).History!.ItemList.Clear();
        Add(other, open);

        Merge(open, other);

        Assert.DoesNotContain(open.Entry(_entry).History!.Items, each =>
            each.Times!.Modified == Hour(7)
        );

        void Add(Side to, Side from)
        {
            var version = new KdbxEntry();
            ModelCopy.Copy(from.Entry(_entry), version);
            to.Entry(_entry).History!.ItemList.Add(version);
        }
    }

    /// <summary>A client wrote the present version into the history as well. The result still shows it.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_dropped_copy_of_the_present_version_is_not_gone(int items)
    {
        var (open, other) = Both();
        Set(open, 2);
        Set(other, 1);
        var copy = new KdbxEntry();
        ModelCopy.Copy(open.Entry(_entry), copy);
        open.Entry(_entry).History!.ItemList.Add(copy);
        At(3);
        open.Editor.SetHistoryLimits(items, -1);

        var item = Assert.Single(Merge(open, other).Items);

        Assert.Equal(items == 0 ? "2: " : "2: 1", Describe(open));
        // 0, and 1 without a history.
        Assert.Equal(2 - items, item.DroppedVersions);
    }

    /// <summary>The same content and time as the present version, and a real one that has only one place.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_copy_of_the_present_version_takes_no_place_from_another(bool isTurned)
    {
        Set(new Side(Base, _editor), 1);
        _editor.SetHistoryLimits(1, -1);
        var (real, copied) = Both();
        var copy = new KdbxEntry();
        ModelCopy.Copy(copied.Entry(_entry), copy);
        var history = copied.Entry(_entry).History!.ItemList;
        history.Clear();
        history.Add(copy);
        var (open, other) = isTurned ? (copied, real) : (real, copied);

        Merge(open, other);

        Assert.Equal("1: 0", Describe(open));
    }

    /// <summary>
    /// Only a version of the history shows that this one was made from the other, as the clock was wrong. The
    /// limit would drop that version, and the next merge with the same file would go by the times.
    /// </summary>
    [Fact]
    public void The_version_that_shows_the_order_stays()
    {
        _editor.SetHistoryLimits(2, -1);
        Set(new Side(Base, _editor), 1, 2);
        var (open, other) = Both();
        Set(other, -5);
        Set(open, -5, -6);

        // It merges the result with the other version once more.
        Merge(open, other);

        Assert.Equal("-6: -5 2", Describe(open));
    }

    /// <summary>A program wrote one version twice.</summary>
    [Theory]
    [InlineData(2, 3)]
    [InlineData(3, 2)]
    public void A_joined_history_has_each_version_once(int here, int there)
    {
        Set(new Side(Base, _editor), 1);
        var (open, other) = Both();
        var history = open.Entry(_entry).History!.ItemList;
        var twice = new KdbxEntry();
        ModelCopy.Copy(history[0], twice);
        history.Add(twice);
        Set(open, here);
        Set(other, there);

        Merge(open, other);

        Assert.Equal("3: 0 1 2", Describe(open));
    }

    /// <summary>A longer history of the same version keeps its order, whatever its times say.</summary>
    [Fact]
    public void A_longer_history_keeps_its_order()
    {
        Set(new Side(Base, _editor), 8, 2, 9);
        var (open, other) = Both();
        open.Entry(_entry).History!.ItemList.RemoveRange(0, 2);

        Merge(open, other);

        Assert.Equal("9: 0 8 2", Describe(open));
    }

    private void Set(Side side, params int[] hours)
    {
        foreach (var hour in hours)
        {
            At(hour);
            Assert.True(Mock.Set(side.Editor, side.Entry(_entry), "Notes", $"{hour}"));
        }
    }

    private string Describe(Side side)
    {
        var entry = side.Entry(_entry);
        return $"{Notes(entry)}: {string.Join(" ", (entry.History?.Items ?? []).Select(Notes))}";
    }

    private static string Notes(KdbxEntry entry) =>
        entry.FieldList.Find(field => field.Key == "Notes") is { } field ? field.Value.Text() : "?";
}

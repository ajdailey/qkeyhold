using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The history of an entry after a merge, and what its limits drop.</summary>
public sealed class MergeHistoryTests : MergeTest
{
    private readonly KdbxEntry _entry;
    private readonly KdbxEditor _editor;

    public MergeHistoryTests()
    {
        At(0);
        _editor = Mock.Editor(Base, Clock);
        _entry = Mock.Entry(_editor, Base.Root.Group, ("Notes", "0", false));
    }

    [Fact]
    public void Versions_of_both_stand_by_time_and_each_once()
    {
        Set(1);
        var (open, other) = Both();
        Set(open, 2, 4);
        Set(other, 3, 5);

        var plan = Merge(open, other);

        Assert.Equal("5: 0 1 2 3 4", Describe(open));
        Assert.Equal(MergeLoser.ToHistory, Assert.Single(plan.Items).Loser);
    }

    /// <summary>The plan says how many versions go before it happens.</summary>
    [Theory]
    [InlineData(4, "5: 1 2 3 4", 1, MergeLoser.ToHistory)]
    [InlineData(2, "5: 3 4", 3, MergeLoser.ToHistory)]
    [InlineData(0, "5: ", 5, MergeLoser.Lost)]
    public void The_limit_drops_the_oldest(int most, string expected, int dropped, MergeLoser loser)
    {
        Set(1);
        var (open, other) = Both();
        Set(open, 2, 4);
        Set(other, 3, 5);
        At(6);
        open.Editor.SetHistoryLimits(most, -1);

        var item = Assert.Single(Merge(open, other).Items);

        Assert.Equal(expected, Describe(open));
        Assert.Equal((dropped, loser), (item.DroppedVersions, item.Loser));
    }

    [Fact]
    public void The_size_counts_as_in_an_edit()
    {
        _editor.SetHistoryLimits(-1, ModelCopy.Size(_entry) * 2);
        var (open, other) = Both();
        Set(open, 1);
        Set(other, 2, 3);

        Merge(open, other);

        Assert.Equal("3: 1 2", Describe(open));
    }

    /// <summary>
    /// A history above its limit is cut by a change, and a merge that adds nothing to it is none.
    /// </summary>
    [Fact]
    public void A_history_that_gets_nothing_is_not_cut()
    {
        Set(1);
        Set(2);
        _editor.SetHistoryLimits(1, -1);
        var (open, other) = Both();
        At(4);
        other.Editor.Change(other.Root, draft => draft.Notes = "changed");

        Merge(open, other);

        Assert.Equal("2: 0 1", Describe(open));
    }

    /// <summary>A time has whole seconds, so quick changes have the same one.</summary>
    [Theory]
    [InlineData(true, "4: 0 b a d c 3")]
    [InlineData(false, "4: 0 b a d c 2")]
    public void Versions_of_one_second_keep_their_order(bool isOnlyInLoser, string expected)
    {
        var (open, other) = Both();
        At(1);
        foreach (var text in (string[])["b", "a", "d", "c"])
        {
            open.Set(_entry, "Notes", text);
        }
        if (isOnlyInLoser)
        {
            Set(open, 3);
        }
        else
        {
            other = Open(open.Database);
            Set(open, 2);
        }
        Set(other, 4);

        Merge(open, other);

        Assert.Equal(expected, Describe(open));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Versions_that_one_side_deleted_come_back(bool isDeletedHere)
    {
        Set(1);
        Set(2);
        var (open, other) = Both();
        (isDeletedHere ? open : other).Entry(_entry).History!.ItemList.RemoveAt(0);

        var plan = Merge(open, other);

        Assert.Equal("2: 0 1", Describe(open));
        Assert.Equal(
            isDeletedHere ? "Changed entry Open! (History)" : "Changed entry Open (History)",
            Describe(plan)
        );
    }

    /// <summary>Restoring gives an earlier content a new time.</summary>
    [Fact]
    public void A_restored_version_wins_and_loses_nothing()
    {
        Set(1);
        var (open, other) = Both();
        Set(open, 2);
        At(3);
        open.Editor.RestoreVersion(open.Entry(_entry), open.Entry(_entry).History!.ItemList[0]);

        Merge(other, open);

        Assert.Equal("0: 0 1 2", Describe(other));
    }

    /// <summary>The same change on both computers, as after a password that was changed in a hurry.</summary>
    [Fact]
    public void The_same_content_with_another_time_is_no_version()
    {
        var (open, other) = Both();
        At(1);
        open.Set(_entry, "Notes", "same");
        At(2);
        other.Set(_entry, "Notes", "same");

        Assert.Equal("Changed entry Other! (Time)", Describe(Merge(open, other)));

        Assert.Equal("same: 0", Describe(open));
    }

    [Fact]
    public void A_version_with_versions_inside_stays_as_it_is()
    {
        Set(1);
        var (open, other) = Both();
        var inner = new KdbxEntry { Id = _entry.Id };
        var version = other.Entry(_entry).History!.ItemList[0];
        version.History = new KdbxList<KdbxEntry>();
        version.History.ItemList.Add(inner);

        Merge(open, other);

        Assert.Contains(open.Entry(_entry).History!.Items, each => each.History?.Items.Count == 1);
    }

    /// <summary>No known client writes one beside the versions.</summary>
    [Theory]
    [InlineData(true, false, MergeLoser.ToHistory)]
    [InlineData(false, true, MergeLoser.ToHistory)]
    [InlineData(true, true, MergeLoser.Lost)]
    public void Unknown_content_beside_the_versions_stays_or_is_named(
        bool isHere,
        bool isThere,
        MergeLoser loser
    )
    {
        Set(new Side(Base, _editor), 1);
        var (open, other) = Both();
        Add(open, isHere, "here");
        Add(other, isThere, "there");
        Set(open, 2);
        Set(other, 3);

        var item = Assert.Single(Merge(open, other).Items);

        var element = Assert.Single(open.Entry(_entry).History!.UnknownElements);
        Assert.Equal(isThere ? "there" : "here", element.Attributes[0].Value);
        Assert.True(item.Parts.HasFlag(MergeParts.OtherData));
        Assert.Equal((loser, true), (item.Loser, item.ChangesDatabase));

        void Add(Side side, bool has, string value)
        {
            if (has)
            {
                side.Entry(_entry)
                    .History!.AddUnknown(
                        new UnknownElement(0, "Mock", [new AttributeText("a", value)], [])
                    );
            }
        }
    }

    /// <summary>Nothing else differs, so only this can say that the open database changes.</summary>
    [Fact]
    public void Unknown_content_beside_the_versions_alone_is_a_change()
    {
        Set(new Side(Base, _editor), 1);
        var (open, other) = Both();
        other.Entry(_entry).History!.AddUnknown(new UnknownElement(0, "Mock", [], []));

        var item = Assert.Single(Merge(open, other).Items);

        Assert.Equal((MergeParts.OtherData, true), (item.Parts, item.ChangesDatabase));
    }

    private void Set(int hour)
    {
        At(hour);
        Mock.Set(_editor, _entry, "Notes", $"{hour}");
    }

    private void Set(Side side, params int[] hours)
    {
        foreach (var hour in hours)
        {
            At(hour);
            side.Set(_entry, "Notes", $"{hour}");
        }
    }

    private string Describe(Side side)
    {
        var entry = side.Entry(_entry);
        return $"{Notes(entry)}: {string.Join(" ", (entry.History?.Items ?? []).Select(Notes))}";
    }

    private static string Notes(KdbxEntry entry) => MockContent.Field(entry, "Notes").Text();
}

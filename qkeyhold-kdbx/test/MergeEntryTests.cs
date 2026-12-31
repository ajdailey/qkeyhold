using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The rules for the content of an entry that both versions have, or that one deleted.</summary>
public sealed class MergeEntryTests : MergeTest
{
    private readonly KdbxEntry _entry;

    public MergeEntryTests()
    {
        At(0);
        _entry = Mock.Entry(
            Mock.Editor(Base, Clock),
            Base.Root.Group,
            ("Title", "Mock", false),
            ("Password", "base", true),
            ("Notes", "base", false)
        );
    }

    /// <summary>What was done here and there at an hour, and what the result has.</summary>
    [Theory]
    [InlineData("-", 0, "-", 0, "base/base <>", "")]
    [InlineData("password", 1, "-", 0, "open/base <base/base>", "Changed entry Open (Password)")]
    [InlineData("-", 0, "password", 1, "other/base <base/base>", "Changed entry Other! (Password)")]
    [InlineData(
        "password",
        2,
        "notes",
        1,
        "open/base <base/base, base/other>",
        "Changed entry Open! (Password, Notes)"
    )]
    [InlineData(
        "password",
        1,
        "notes",
        2,
        "base/other <base/base, open/base>",
        "Changed entry Other! (Password, Notes)"
    )]
    [InlineData("delete", 1, "-", 0, null, "Deleted entry Open")]
    [InlineData("-", 0, "delete", 1, null, "Deleted entry Other!")]
    [InlineData("delete", 1, "delete", 2, null, "DeletionNotes Other!")]
    [InlineData("delete", 2, "delete", 1, null, "DeletionNotes Open")]
    [InlineData("delete", 1, "delete", 1, null, "")]
    [InlineData("delete", 2, "password", 1, null, "Deleted entry Open")]
    [InlineData("delete", 1, "password", 2, "other/base <base/base>", "Added entry Other!")]
    [InlineData("delete", 1, "password", 1, "other/base <base/base>", "Added entry Other!")]
    [InlineData("password", 1, "delete", 2, null, "Deleted entry Other!")]
    [InlineData("password", 2, "delete", 1, "open/base <base/base>", "Added entry Open")]
    [InlineData("password", 1, "delete", 1, "open/base <base/base>", "Added entry Open")]
    public void The_version_changed_last_wins_as_a_whole(
        string here,
        int hour,
        string there,
        int otherHour,
        string? expected,
        string items
    )
    {
        var (open, other) = Both();
        Do(open, here, hour, "open");
        Do(other, there, otherHour, "other");

        var plan = Merge(open, other);

        Assert.Equal(expected, open.Find(_entry) is { } entry ? Describe(entry) : null);
        Assert.Equal(items, Describe(plan));
        // Only a deletion leaves a note.
        Assert.Equal(expected is null, open.Database.Root.DeletedObjects?.Items.Count == 1);
    }

    /// <summary>Which one wins depends on the two contents alone.</summary>
    [Fact]
    public void Of_two_changes_in_the_same_second_neither_is_lost()
    {
        var (open, other) = Both();
        Do(open, "password", 1, "open");
        Do(other, "password", 1, "other");

        var plan = Merge(open, other);

        var item = Assert.Single(plan.Items);
        Assert.Equal(MergeLoser.ToHistory, item.Loser);
        var (winner, loser) = item.Source == MergeSide.Open ? ("open", "other") : ("other", "open");
        Assert.Equal($"{winner}/base <base/base, {loser}/base>", Describe(open.Entry(_entry)));
    }

    /// <summary>The user changed the entry here after a computer whose clock is years ahead.</summary>
    [Fact]
    public void A_version_made_from_the_other_wins_whatever_its_clock_said()
    {
        At(100_000);
        Mock.Set(Mock.Editor(Base, Clock), _entry, "Password", "future");
        var (open, other) = Both();
        Do(open, "password", 5, "open");

        var plan = Merge(open, other);

        Assert.StartsWith("open/base", Describe(open.Entry(_entry)), StringComparison.Ordinal);
        Assert.Equal(MergeLoser.InHistory, Assert.Single(plan.Items).Loser);
    }

    [Fact]
    public void A_time_in_the_future_wins_against_a_change_that_does_not_know_it()
    {
        var (open, other) = Both();
        Do(open, "password", 5, "open");
        Do(other, "password", 100_000, "other");

        Assert.Equal(MergeLoser.ToHistory, Assert.Single(Merge(open, other).Items).Loser);

        Assert.Equal("other/base <base/base, open/base>", Describe(open.Entry(_entry)));
    }

    [Theory]
    [InlineData(true, false, "other/base <open/base>")]
    [InlineData(false, true, "open/base <other/base>")]
    public void A_version_without_a_time_is_the_older_one(
        bool openHasNone,
        bool otherHasNone,
        string expected
    )
    {
        var (open, other) = Both();
        Do(open, "password", 1, "open");
        Do(other, "password", 1, "other");
        Prepare(open, openHasNone);
        Prepare(other, otherHasNone);

        Merge(open, other);

        Assert.Equal(expected, Describe(open.Entry(_entry)));

        void Prepare(Side side, bool hasNone)
        {
            var entry = side.Entry(_entry);
            entry.History = null;
            entry.Times!.Modified = hasNone ? null : entry.Times.Modified;
        }
    }

    /// <summary>Nobody can tell what came last, so it stays.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_deletion_without_a_time_to_compare_loses(bool noteHasNone)
    {
        var (open, other) = Both();
        Do(open, "delete", 1, "");
        if (noteHasNone)
        {
            open.Database.Root.DeletedObjects!.ItemList[0].DeletionTime = null;
        }
        else
        {
            (other.Entry(_entry).Times!.Modified, other.Entry(_entry).Times!.LocationChanged) = (
                null,
                null
            );
        }

        Merge(open, other);

        Assert.NotNull(open.Find(_entry));
    }

    /// <summary>KDBX 3.1 can store a part of a second, which a save as KDBX 4 cuts off.</summary>
    [Fact]
    public void A_part_of_a_second_is_no_difference()
    {
        var (open, other) = Both();
        var times = open.Entry(_entry).Times!;
        times.Modified = times.Modified!.Value.AddMilliseconds(400);

        Assert.True(Plan(open.Database, other.Database).IsEmpty);
    }

    [Fact]
    public void Everything_of_an_entry_comes_along()
    {
        var full = Keep(MockDocument.Open(FullDocument.File("<Mock a=\"1\">text<Inner/></Mock>")));
        var id = full.Root.Group.EntryList[0].Id!.Value;
        var open = Open(full);
        open.Root.EntryList.Clear();
        open.Database.Root.DeletedObjects!.ItemList.Clear();
        open.Database.Meta.CustomIcons = null;
        var other = Open(full);
        using var expected = Saved.Reopened(full);

        Merge(open, other);

        using var saved = Saved.Reopened(open.Database);
        Assert.Empty(
            ModelComparison.Differences(
                expected,
                saved,
                expected.Root.Group.EntryList[0],
                saved.Root.Group.EntryList.Single(entry => entry.Id == id)
            )
        );
        Assert.Empty(
            ModelComparison.Differences(
                expected,
                saved,
                expected.Meta.CustomIcons!,
                saved.Meta.CustomIcons!
            )
        );
    }

    /// <summary>A file of the other version would hold a large attachment twice otherwise.</summary>
    [Fact]
    public void An_attachment_that_both_have_is_stored_once()
    {
        At(1);
        Mock.Attach(Mock.Editor(Base, Clock), _entry, "a.bin", [1, 2, 3]);
        var (open, other) = Both();
        // The version here stays in the history, with the attachment of the open database.
        Do(open, "notes", 1, "open");
        Do(other, "password", 2, "other");
        Mock.Attach(other.Editor, other.Entry(_entry), "b.bin", [4]);

        Merge(open, other);

        var entry = open.Entry(_entry);
        Assert.Equal(["a.bin", "b.bin"], entry.Attachments.Select(each => each.Name));
        Assert.Single(
            open.Database.Root.Group.AllVersions()
                .SelectMany(version => version.Attachments)
                .Where(attachment => attachment.Name == "a.bin")
                .Select(attachment => attachment.Content)
                .Distinct()
        );
        Assert.All(entry.Attachments.Skip(1), each => Assert.Null(each.Reference));
    }

    /// <summary>Another program drops what it does not know, and changes no time.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Unknown_content_that_another_program_dropped_stays(bool openHasIt)
    {
        var (open, other) = Both();
        var has = (openHasIt ? open : other).Entry(_entry);
        has.AddUnknown(new UnknownElement(0, "Mock", [], []));

        var plan = Merge(open, other);

        Assert.Single(open.Entry(_entry).UnknownElements);
        Assert.Empty(open.Entry(_entry).History?.Items ?? []);
        Assert.Equal(
            openHasIt ? "Changed entry Open (OtherData)" : "Changed entry Other! (OtherData)",
            Describe(plan)
        );
    }

    /// <summary>The time of the last access and the count of uses are no change.</summary>
    [Fact]
    public void Use_alone_is_no_difference()
    {
        var (open, other) = Both();
        var times = other.Entry(_entry).Times!;
        (times.Accessed, times.UsageCount) = (Hour(9), 7);

        Assert.True(Plan(open.Database, other.Database).IsEmpty);

        Do(open, "notes", 1, "open");
        Merge(open, other);

        Assert.Equal(
            (Hour(9), 7UL),
            (open.Entry(_entry).Times!.Accessed, open.Entry(_entry).Times!.UsageCount)
        );
    }

    /// <summary>The names in the plan are those of each version, and no value.</summary>
    [Fact]
    public void The_plan_names_titles_and_groups_of_both()
    {
        var (open, other) = Both();
        Do(open, "password", 1, "open");
        other.Set(_entry, "Title", "Renamed");

        using var plan = Plan(open.Database, other.Database);

        var item = Assert.Single(plan.Items);
        Assert.Equal((_entry.Id, false), (item.Id, item.IsGroup));
        Assert.Equal((Hour(1), Hour(1)), (item.OpenTime, item.OtherTime));
        using var title = item.ReadTitle(MergeSide.Open);
        using var renamed = item.ReadTitle(MergeSide.Other);
        Assert.Equal(("Mock", "Renamed"), (title!.Span.ToString(), renamed!.Span.ToString()));
        Assert.Equal(["Root"], item.NewPlace);
        Assert.Equal("(Changed)", item.ToString());
    }

    [Fact]
    public void A_protected_title_is_not_shown()
    {
        At(1);
        Mock.Set(Mock.Editor(Base, Clock), _entry, "Title", "hidden", isProtected: true);
        var (open, other) = Both();
        Do(open, "password", 2, "open");

        using var plan = Plan(open.Database, other.Database);

        Assert.Null(Assert.Single(plan.Items).ReadTitle(MergeSide.Open));
    }

    private void Do(Side side, string action, int hour, string value)
    {
        At(hour);
        switch (action)
        {
            case "password":
                side.Set(_entry, "Password", value);
                break;
            case "notes":
                side.Set(_entry, "Notes", value);
                break;
            case "delete":
                side.Editor.Delete(side.Entry(_entry));
                break;
        }
    }

    private static string Describe(KdbxEntry entry) =>
        $"{Values(entry)} <{string.Join(", ", (entry.History?.Items ?? []).Select(Values))}>";

    private static string Values(KdbxEntry entry) =>
        $"{MockContent.Field(entry, "Password").Text()}/{MockContent.Field(entry, "Notes").Text()}";
}

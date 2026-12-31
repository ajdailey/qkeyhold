using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The rules for groups, settings, icons and what other programs store.</summary>
public sealed class MergeSettingTests : MergeTest
{
    private readonly KdbxEditor _editor;
    private readonly KdbxGroup _group;

    public MergeSettingTests()
    {
        At(0);
        _editor = Mock.Editor(Base, Clock);
        _group = _editor.AddGroup(Base.Root.Group, "Group");
    }

    /// <summary>A group has no history, so the plan says that the other properties are gone.</summary>
    [Theory]
    [InlineData(1, 0, "Here/-", "Changed group Open! (Title)")]
    [InlineData(0, 1, "Group/There", "Changed group Other! (Notes)")]
    [InlineData(2, 1, "Here/-", "Changed group Open! (Title, Notes)")]
    [InlineData(1, 2, "Group/There", "Changed group Other! (Title, Notes)")]
    public void The_properties_of_a_group_are_taken_as_a_whole(
        int here,
        int there,
        string expected,
        string items
    )
    {
        var (open, other) = Both();
        Change(open, here, draft => draft.Name = "Here");
        Change(other, there, draft => draft.Notes = "There");

        var plan = Merge(open, other);

        var group = open.Group(_group);
        Assert.Equal(expected, $"{group.Name}/{group.Notes ?? "-"}");
        Assert.Equal(items, Describe(plan));
        Assert.Equal(MergeLoser.Lost, Assert.Single(plan.Items).Loser);
    }

    [Fact]
    public void Of_two_groups_changed_in_the_same_second_both_ways_take_the_same()
    {
        var (open, other) = Both();
        Change(open, 1, draft => draft.Name = "Here");
        Change(other, 1, draft => draft.Name = "There");

        Merge(open, other);

        Assert.Contains(open.Group(_group).Name, (string[])["Here", "There"]);
    }

    /// <summary>An item has no note of its deletion, so one that is missing in a version comes back.</summary>
    [Fact]
    public void Custom_data_is_merged_item_by_item()
    {
        // KDBX 4.0 has no time for an item.
        Base.MarkSaved(Base.Header with { Minor = 1 });
        SetData(_editor, "both", "base");
        SetData(_editor, "removed", "base");
        var (open, other) = Both();
        At(1);
        SetData(open.Editor, "here", "1");
        open.Editor.Change(draft => draft.RemoveCustomData("removed"));
        At(2);
        SetData(other.Editor, "both", "2");
        Change(other, 3, draft =>
        {
            using var value = new SecretText("group");
            draft.SetCustomData("there", value);
        });

        var plan = Merge(open, other);

        Assert.Equal(
            ["both=2", "here=1", "removed=base"],
            open.Database.Meta.CustomData!.Items.Select(item => $"{item.Key}={item.Value.Text()}")
                .Order(StringComparer.Ordinal)
        );
        Assert.Equal("there", Assert.Single(open.Group(_group).CustomData!.Items).Key);
        Assert.Equal(
            "Changed group Other! (OtherData), CustomData Other!, CustomData Open, CustomData Other!",
            Describe(plan)
        );
        Assert.Equal([true, false, false], plan.Settings.Select(setting => setting.IsLost));
    }

    /// <summary>Without a time nobody can tell, and both ways to merge take the same.</summary>
    [Fact]
    public void Custom_data_without_a_time_is_named_when_it_goes()
    {
        SetData(_editor, "both", "base");
        var (open, other) = Both();
        SetData(open.Editor, "both", "1");
        SetData(other.Editor, "both", "2");

        Assert.True(Assert.Single(Merge(open, other).Settings).IsLost);

        Assert.Contains(open.Database.Meta.CustomData!.Items[0].Value.Text(), (string[])["1", "2"]);
    }

    [Theory]
    [InlineData(1, 2, "There")]
    [InlineData(2, 1, "Here")]
    [InlineData(1, 1, "There")]
    public void The_name_of_the_database_counts_by_its_time(int here, int there, string expected)
    {
        var (open, other) = Both();
        At(here);
        open.Editor.Change(draft => draft.Name = "Here");
        At(there);
        other.Editor.Change(draft => draft.Name = "There");

        var setting = Assert.Single(Merge(open, other).Settings);

        Assert.Equal(expected, open.Database.Meta.DatabaseName);
        Assert.Equal(
            ("Here", "There", true),
            (setting.OpenValue, setting.OtherValue, setting.IsLost)
        );
    }

    /// <summary>With equal times, the limits that keep more.</summary>
    [Theory]
    [InlineData(1, 2, 3)]
    [InlineData(2, 1, 20)]
    [InlineData(1, 1, 20)]
    public void The_limits_of_the_newer_settings_count(int here, int there, int expected)
    {
        var (open, other) = Both();
        At(here);
        open.Editor.SetHistoryLimits(20, -1);
        At(there);
        other.Editor.SetHistoryLimits(3, -1);

        Assert.Equal(
            MergeSettingKind.HistoryLimits,
            Assert.Single(Merge(open, other).Settings).Kind
        );

        Assert.Equal(
            (expected, -1L),
            (open.Database.Meta.HistoryMaxItems, open.Database.Meta.HistoryMaxSize)
        );
    }

    /// <summary>Each setting without a time of its own goes with the newer settings, and is named.</summary>
    [Fact]
    public void Every_other_setting_goes_with_the_newer_settings()
    {
        var (open, other) = Both();
        var (own, meta) = (open.Database.Meta, other.Database.Meta);
        meta.SettingsChanged = Hour(5);
        meta.Color = "#112233";
        meta.MaintenanceHistoryDays = 9;
        (meta.MasterKeyChangeRec, meta.MasterKeyChangeForce) = (8, 7);
        meta.MasterKeyChangeForceOnce = true;
        meta.MemoryProtection = new KdbxMemoryProtection { Title = true, Password = true };
        meta.EntryTemplatesGroup = _group.Id;
        meta.EntryTemplatesGroupChanged = Hour(5);

        var plan = Merge(open, other);

        own = open.Database.Meta;
        Assert.Equal(
            ("#112233", 9U, 8L, 7L),
            (
                own.Color,
                own.MaintenanceHistoryDays,
                own.MasterKeyChangeRec,
                own.MasterKeyChangeForce
            )
        );
        Assert.Equal(
            (true, true, _group.Id),
            (own.MasterKeyChangeForceOnce, own.MemoryProtection!.Title, own.EntryTemplatesGroup)
        );
        Assert.Equal(
            "Color Other!, MaintenanceDays Other!, KeyChangeAdvice Other!, MemoryProtection Other!, "
                + "TemplatesGroup Other!",
            Describe(plan)
        );
    }

    /// <summary>The key of the open database stays, and the plan says that the other one is newer.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(5, true)]
    public void A_newer_key_is_named_and_not_taken(int hour, bool isNamed)
    {
        Base.Meta.MasterKeyChanged = Hour(2);
        var (open, other) = Both();
        other.Database.Meta.MasterKeyChanged = Hour(hour);

        var plan = Merge(open, other, isSymmetric: false);

        Assert.Equal(isNamed ? Hour(5) : null, plan.OtherKeyChanged);
        Assert.Equal(Hour(2), open.Database.Meta.MasterKeyChanged);
    }

    [Fact]
    public void Icons_of_both_stay_and_a_changed_image_goes_by_its_time()
    {
        var shared = AddIcon(_editor, 1);
        Base.Meta.CustomIcons!.ItemList[0].LastModificationTime = Hour(0);
        var (open, other) = Both();
        var here = AddIcon(open.Editor, 7);
        var there = AddIcon(other.Editor, 7);
        var icon = other.Database.Meta.CustomIcons!.ItemList[0];
        using (var bytes = new SecretBytes([2]))
        {
            other.Editor.Change(draft => draft.RemoveIcon(shared));
            icon.Data = other.Database.Meta.CustomIcons!.ItemList[0].Data;
        }
        other.Database.Root.DeletedObjects = null;
        icon.LastModificationTime = Hour(3);
        other.Database.Meta.CustomIcons.ItemList.Insert(0, icon);

        var plan = Merge(open, other);

        // The same image under two UUIDs stays twice.
        Assert.Equal(
            [$"{shared} 07", $"{here} 07", $"{there} 07"],
            open.Database.Meta.CustomIcons!.Items.Select(each =>
                $"{each.Id} {Convert.ToHexString(each.Data!.Bytes())}"
            )
        );
        Assert.Equal("CustomIcon Other!, CustomIcon Open, CustomIcon Other!", Describe(plan));
    }

    /// <summary>Two values each, because without the time the content would decide.</summary>
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void The_newer_image_of_an_icon_wins(byte here, byte there)
    {
        Base.MarkSaved(Base.Header with { Minor = 1 });
        AddIcon(_editor, 9);
        var (open, other) = Both();
        Set(open, 1, here);
        Set(other, 2, there);

        Merge(open, other);

        Assert.Equal([there], open.Database.Meta.CustomIcons!.Items[0].Data!.Bytes());

        static void Set(Side side, int hour, byte image)
        {
            using var buffer = new SecretBuffer();
            buffer.GetSpan()[0] = image;
            buffer.Advance(1);
            var icon = side.Database.Meta.CustomIcons!.ItemList[0];
            icon.Data = side.Database.Pool.Take(buffer, isProtected: false);
            icon.LastModificationTime = Hour(hour);
        }
    }

    /// <summary>KDBX 4.0 has no time for an item, so the one of the group that was changed last wins.</summary>
    [Theory]
    [InlineData("1", "2")]
    [InlineData("2", "1")]
    public void Custom_data_without_a_time_goes_with_its_group(string here, string there)
    {
        var (open, other) = Both();
        Set(open, 1, here);
        Set(other, 2, there);

        Merge(open, other);

        Assert.Equal(there, Assert.Single(open.Group(_group).CustomData!.Items).Value.Text());

        void Set(Side side, int hour, string text) => Change(side, hour, draft =>
            {
                using var value = new SecretText(text);
                draft.SetCustomData("mock", value);
            });
    }

    /// <summary>With nothing else to tell, both ways to merge take the same item.</summary>
    [Theory]
    [InlineData("1", "2")]
    [InlineData("2", "1")]
    public void Custom_data_of_two_groups_with_the_same_time_is_the_same_both_ways(
        string here,
        string there
    )
    {
        var (open, other) = Both();
        foreach (var (side, text) in new[] { (open, here), (other, there) })
        {
            using var value = new SecretText(text);
            side.Editor.Change(side.Group(_group), draft => draft.SetCustomData("mock", value));
            side.Group(_group).CustomData!.ItemList[0].LastModificationTime = null;
        }

        // It compares the two results.
        Assert.Equal(MergeLoser.Lost, Assert.Single(Merge(open, other).Items).Loser);
    }

    /// <summary>
    /// A removed icon goes from every entry without a change of its time. Without the note of the deletion
    /// each of them would look changed in both versions.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_deleted_icon_stays_away(bool isDeletedHere)
    {
        var icon = AddIcon(_editor, 1);
        var entry = Mock.Entry(_editor, _group, ("Title", "Mock", false));
        _editor.Change(entry, draft => draft.CustomIcon = icon);
        var (open, other) = Both();
        At(1);
        (isDeletedHere ? open : other).Editor.Change(draft => draft.RemoveIcon(icon));

        var plan = Merge(open, other);

        Assert.Empty(open.Database.Meta.CustomIcons!.Items);
        Assert.Null(open.Entry(entry).CustomIcon);
        var setting = Assert.Single(plan.Settings);
        Assert.Equal((true, true), (setting.IsDeleted, setting.ChangesDatabase));
        Assert.Empty(plan.Items);
    }

    [Fact]
    public void A_deleted_icon_that_was_given_to_an_entry_later_comes_back()
    {
        var icon = AddIcon(_editor, 1);
        var entry = Mock.Entry(_editor, _group, ("Title", "Mock", false));
        var (open, other) = Both();
        At(1);
        open.Editor.Change(draft => draft.RemoveIcon(icon));
        At(2);
        other.Editor.Change(other.Entry(entry), draft => draft.CustomIcon = icon);

        Merge(open, other);

        Assert.Equal(icon, open.Entry(entry).CustomIcon);
        Assert.Equal(icon, Assert.Single(open.Database.Meta.CustomIcons!.Items).Id);
        Assert.Empty(open.Database.Root.DeletedObjects?.Items ?? []);
    }

    /// <summary>The entry that had it later was deleted, so nothing of the result shows it.</summary>
    [Fact]
    public void A_deleted_icon_does_not_come_back_for_something_that_goes_too()
    {
        var icon = AddIcon(_editor, 1);
        var entry = Mock.Entry(_editor, _group, ("Title", "Mock", false));
        var (open, other) = Both();
        At(1);
        open.Editor.Change(draft => draft.RemoveIcon(icon));
        At(2);
        other.Editor.Change(other.Entry(entry), draft => draft.CustomIcon = icon);
        At(3);
        open.Editor.Delete(open.Entry(entry));

        Merge(open, other);

        Assert.Empty(open.Database.Meta.CustomIcons!.Items);
    }

    /// <summary>
    /// Takes a full document and an empty one, so a property of the settings that the merge forgets would be
    /// missing in the result.
    /// </summary>
    [Fact]
    public void Every_property_of_the_settings_comes_from_the_other_version()
    {
        var full = Keep(
            MockDocument.Open(
                FullDocument.File("<Mock a=\"1\">text<Inner/></Mock>").Plus(77, [1, 2])
            )
        );
        var other = Open(full);
        var open = Open(full);
        foreach (
            var property in ModelComparison
                .Properties(typeof(KdbxMeta))
                .Where(each => each.CanWrite)
        )
        {
            property.SetValue(open.Database.Meta, null);
        }
        open.Database.Meta.SetUnknown(null);

        Merge(open, other, isSymmetric: false);

        using var expected = Saved.Reopened(full);
        Assert.Equal(
            [
                // The key of the open database stays, and which groups the user saw last.
                "KdbxMeta.LastSelectedGroup",
                "KdbxMeta.LastTopVisibleGroup",
                "KdbxMeta.MasterKeyChanged",
            ],
            ModelComparison
                .Differences(expected, open.Database, expected.Meta, open.Database.Meta)
                .Select(place => place[(place.LastIndexOf('/') + 1)..])
                .Order(StringComparer.Ordinal)
        );
    }

    /// <summary>What stands around the groups: both headers and unknown elements.</summary>
    [Fact]
    public void Data_that_only_one_version_has_stays()
    {
        const string Here = "<Mock>here</Mock>";
        const string There = "<Else>there</Else>";
        var open = Side(File(Here).Plus(77, [1]).Plus(78, [1]).Plus(12, Public("a", "both")));
        var other = Side(File(There).Plus(77, [2]).Plus(79, [3]).Plus(12, Public("b", "both")));
        other.Database.Meta.SettingsChanged = Hour(50_000);

        var plan = Merge(open, other);

        var database = open.Database;
        Assert.Equal(["Mock", "Else"], database.Meta.UnknownElements.Select(each => each.Name));
        Assert.Equal(["Mock", "Else"], database.UnknownElements.Select(each => each.Name));
        Assert.Equal(["Mock", "Else"], database.Root.UnknownElements.Select(each => each.Name));
        Assert.Equal(["Mock", "Else"], open.Root.UnknownElements.Select(each => each.Name));
        Assert.Equal(
            [(78, 1), (77, 2), (79, 3)],
            database.FileHeader.UnknownFields.Select(each =>
                ((int)each.Id, (int)each.Value.Span[0])
            )
        );
        Assert.Equal(
            ["both", "a", "b"],
            database.FileHeader.PublicCustomData!.Items.Select(each => each.Name)
        );
        Assert.Contains(plan.Settings, setting =>
            setting is { Kind: MergeSettingKind.UnknownContent, IsLost: true }
        );

        static byte[] Public(string own, string both) =>
            MockFile.Dictionary((0x18, both, [1]), (0x18, own, [2]));

        static MockFile File(string unknown) =>
            MockFile.Version4(
                MockFile
                    .Wrap(unknown, unknown, unknown)
                    .Replace("</KeePassFile>", $"{unknown}</KeePassFile>", StringComparison.Ordinal)
            );

        Side Side(MockFile file)
        {
            var database = Keep(MockDocument.Open(file));
            return new(database, Mock.Editor(database, Clock));
        }
    }

    private void Change(Side side, int hour, Action<GroupDraft> change)
    {
        if (hour > 0)
        {
            At(hour);
            side.Editor.Change(side.Group(_group), change);
        }
    }

    private static void SetData(KdbxEditor editor, string name, string text) =>
        editor.Change(draft =>
        {
            using var value = new SecretText(text);
            draft.SetCustomData(name, value);
        });

    private static Guid AddIcon(KdbxEditor editor, byte image)
    {
        var id = Guid.Empty;
        editor.Change(draft =>
        {
            using var bytes = new SecretBytes([image]);
            id = draft.AddIcon(bytes);
        });
        return id;
    }
}

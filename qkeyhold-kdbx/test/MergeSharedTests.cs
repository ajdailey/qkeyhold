using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Merging;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// What the plan says of the encryption, the recycle bin, the limits, unknown content and notes, and what
/// becomes of the value that loses.
/// </summary>
public sealed class MergeSharedTests : MergeTest
{
    private readonly KdbxEditor _editor;
    private readonly KdbxGroup _group;

    public MergeSharedTests()
    {
        At(0);
        _editor = Mock.Editor(Base, Clock);
        _group = _editor.AddGroup(Base.Root.Group, "Group");
    }

    public static TheoryData<string> Encryptions => ["cipher", "compression", "cost"];

    /// <summary>The user made it stronger on the other computer, and nothing else differs.</summary>
    [Theory]
    [MemberData(nameof(Encryptions))]
    public void Another_encryption_is_named_and_goes_with_the_key(string what)
    {
        var (open, other) = Both();
        var header = other.Database.Header;
        var changed = what switch
        {
            "cipher" => header with { Cipher = DatabaseCipher.ChaCha20 },
            "compression" => header with { IsCompressed = !header.IsCompressed },
            _ => header with { KeyDerivation = header.KeyDerivation with { Passes = 9 } },
        };
        other.Database.MarkSaved(changed);
        (open.Database.Meta.MasterKeyChanged, other.Database.Meta.MasterKeyChanged) = (
            Hour(1),
            Hour(2)
        );
        using var plan = Plan(open.Database, other.Database);

        var setting = Assert.Single(plan.Settings);
        Assert.Equal((MergeSettingKind.Encryption, true), (setting.Kind, setting.IsLost));
        Assert.Equal((header, changed), setting.Headers);
        Assert.False(plan.IsEmpty);
        Assert.Equal(
            MergeOutcome.Applied,
            plan.Apply(MergeSide.Open, isEdit: false, () => { }, Cancel)
        );
        Assert.Equal((header, Hour(1)), (open.Database.Header, open.Database.KeyChanged));

        using var again = Plan(open.Database, other.Database);
        Assert.Equal(
            MergeOutcome.Applied,
            again.Apply(MergeSide.Other, isEdit: false, () => { }, Cancel)
        );
        Assert.Equal((changed, Hour(2)), (open.Database.Header, open.Database.KeyChanged));
    }

    /// <summary>The file has another key, so there is something to save although the content is the same.</summary>
    [Theory]
    [InlineData(MergeSide.Open, false, 0)]
    [InlineData(MergeSide.Open, true, 1)]
    [InlineData(MergeSide.Other, false, 1)]
    public void An_empty_plan_is_an_edit_when_a_key_changes(MergeSide key, bool isEdit, int edits)
    {
        var (open, other) = Both();
        using var plan = Plan(open.Database, other.Database);
        Assert.True(plan.IsEmpty);
        var revision = open.Database.Revision;

        Assert.Equal(MergeOutcome.Applied, plan.Apply(key, isEdit, () => { }, Cancel));

        Assert.Equal(revision + edits, open.Database.Revision);
    }

    /// <summary>A newer version can make any group the bin, and nobody would see it by its number.</summary>
    [Fact]
    public void The_plan_names_the_groups_and_limits_that_settings_change()
    {
        _editor.Recycle(Mock.Entry(_editor, Base.Root.Group), "Bin");
        var (open, other) = Both();
        var meta = other.Database.Meta;
        (meta.RecycleBin, meta.RecycleBinChanged) = (_group.Id, Hour(1));
        (meta.EntryTemplatesGroup, meta.EntryTemplatesGroupChanged) = (_group.Id, Hour(1));
        At(1);
        other.Editor.SetHistoryLimits(0, -1);

        var settings = Merge(open, other).Settings.ToDictionary(setting => setting.Kind);

        var bin = settings[MergeSettingKind.RecycleBin];
        Assert.Equal(("Bin", "Group", "Group"), (bin.OpenValue, bin.OtherValue, bin.NewValue));
        var templates = settings[MergeSettingKind.TemplatesGroup];
        Assert.Equal((null, "Group"), (templates.OpenValue, templates.NewValue));
        Assert.Equal(
            (new HistoryLimits(10, 1000), new HistoryLimits(0, null), new HistoryLimits(0, null)),
            settings[MergeSettingKind.HistoryLimits].Limits
        );
    }

    /// <summary>The group that the newer setting names is gone, so that of the older one is used.</summary>
    [Fact]
    public void A_setting_falls_back_to_a_group_that_is_there()
    {
        var second = _editor.AddGroup(Base.Root.Group, "Second");
        var meta = Base.Meta;
        (meta.RecycleBin, meta.EntryTemplatesGroup) = (_group.Id, _group.Id);
        var (open, other) = Both();
        meta = other.Database.Meta;
        (meta.RecycleBin, meta.RecycleBinChanged) = (second.Id, Hour(1));
        (meta.EntryTemplatesGroup, meta.EntryTemplatesGroupChanged) = (second.Id, Hour(1));
        // A deletion here that is newer than everything done to the group there.
        At(2);
        open.Editor.Delete(open.Group(second));
        other.Root.GroupList.RemoveAll(group => group.Id == second.Id);

        Merge(open, other);

        Assert.Equal(
            (_group.Id, _group.Id),
            (open.Database.Meta.RecycleBin, open.Database.Meta.EntryTemplatesGroup)
        );
    }

    /// <summary>With equal times a bin that is there wins, then one that is used.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Of_two_equally_new_bins_the_one_that_is_used_wins(bool isOpen)
    {
        var second = _editor.AddGroup(Base.Root.Group, "Second");
        var (open, other) = Both();
        var (used, unused) = isOpen ? (open, other) : (other, open);
        (used.Database.Meta.RecycleBin, unused.Database.Meta.RecycleBin) = (_group.Id, second.Id);
        unused.Database.Meta.RecycleBinEnabled = false;

        Merge(open, other);

        Assert.Equal(
            (_group.Id, true),
            (open.Database.Meta.RecycleBin, open.Database.Meta.RecycleBinEnabled != false)
        );

        (open, other) = Both();
        (used, unused) = isOpen ? (open, other) : (other, open);
        used.Database.Meta.RecycleBin = _group.Id;
        used.Database.Meta.RecycleBinEnabled = false;
        unused.Database.Meta.RecycleBin = Guid.Empty;
        Merge(open, other);
        Assert.Equal(_group.Id, open.Database.Meta.RecycleBin);
        Assert.False(open.Database.Meta.RecycleBinEnabled);
    }

    /// <summary>Both versions switched one mark on, in the same second.</summary>
    [Fact]
    public void Equally_new_settings_protect_what_either_protects()
    {
        var (open, other) = Both();
        open.Database.Meta.MemoryProtection = new KdbxMemoryProtection { Url = true };
        other.Database.Meta.MemoryProtection = new KdbxMemoryProtection
        {
            Title = true,
            UserName = true,
            Notes = true,
        };

        Merge(open, other);

        var protection = open.Database.Meta.MemoryProtection!;
        Assert.Equal((true, true, true), (protection.Title, protection.UserName, protection.Notes));
        Assert.Equal((true, true), (protection.Password, protection.Url));
    }

    /// <summary>An element that only one version has stays, whichever is newer.</summary>
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    [InlineData(1, 1)]
    public void An_unknown_element_of_one_version_stays(int here, int there)
    {
        var (open, other) = Both();
        Prepare(open, here, "Here", "both", "here");
        Prepare(other, there, "There", "both", "there");

        var plan = Merge(open, other, isSymmetric: here != there);

        foreach (
            var node in (KdbxNode[])
                [open.Database.Meta, open.Group(_group), open.Database.Root.DeletedObjects!]
        )
        {
            Assert.Equal(
                ["Here", "There", "both"],
                node.UnknownElements.Select(each => each.Name).Order(StringComparer.Ordinal)
            );
            if (here != there)
            {
                Assert.Equal(
                    here > there ? "here" : "there",
                    node.UnknownElements.Single(each => each.Name == "both").Attributes[0].Value
                );
            }
        }
        Assert.Contains(plan.Settings, setting =>
            setting
                is { Kind: MergeSettingKind.UnknownContent, IsLost: true, ChangesDatabase: true }
        );
        Assert.Contains(plan.Items, item => item is { IsGroup: true, Loser: MergeLoser.Lost });

        void Prepare(Side side, int hour, string own, string both, string value)
        {
            side.Database.Meta.SettingsChanged = Hour(hour);
            side.Group(_group).Times!.Modified = Hour(hour);
            side.Database.Root.DeletedObjects = new();
            foreach (
                var node in (KdbxNode[])
                    [side.Database.Meta, side.Group(_group), side.Database.Root.DeletedObjects]
            )
            {
                node.AddUnknown(new UnknownElement(0, own, [], []));
                node.AddUnknown(new UnknownElement(1, both, [new AttributeText("a", value)], []));
            }
        }
    }

    /// <summary>
    /// An icon that only a deleted entry needs goes. The merge finds that at its end, starts again, and must
    /// find everything as before.
    /// </summary>
    [Fact]
    public void A_mark_is_named_when_an_icon_goes_too()
    {
        var icon = SetIcon(_editor, 9);
        var entry = Mock.Entry(_editor, _group, ("Password", "mock", false));
        var gone = Mock.Entry(_editor, _group, ("Title", "Mock", false));
        var (open, other) = Both();
        At(1);
        open.Editor.Change(draft => draft.RemoveIcon(icon));
        At(2);
        other.Editor.Change(other.Entry(gone), draft => draft.CustomIcon = icon);
        At(3);
        open.Editor.Delete(open.Entry(gone));
        var field = other.Entry(entry).FieldList[0];
        field.Value = field.Value!.Protected();

        var item = Assert.Single(Merge(open, other).Items, each => each.Id == entry.Id);

        Assert.Equal((MergeParts.Protection, true), (item.Parts, item.ChangesDatabase));
        Assert.True(open.Entry(entry).FieldList[0].Value!.IsProtected);
    }

    /// <summary>The value of the other version is gone, though the open database stays as it is.</summary>
    [Fact]
    public void A_lost_value_is_a_change_that_the_list_shows()
    {
        SetData(_editor);
        var (open, other) = Both();
        At(2);
        Change(open, "here");
        At(1);
        Change(other, "there");

        var setting = Assert.Single(Merge(open, other).Settings);

        Assert.Equal((MergeSide.Open, true), (setting.Source, setting.IsLost));
        Assert.True(setting.ChangesDatabase);

        static void Change(Side side, string text) =>
            side.Editor.Change(draft =>
            {
                using var value = new SecretText(text);
                draft.SetCustomData("mock", value);
            });
    }

    /// <summary>There is nothing to protect, and clients write the marks of empty fields as they like.</summary>
    [Fact]
    public void A_mark_of_an_empty_field_is_no_difference()
    {
        var (open, other) = Both();
        foreach (var (side, isProtected) in new[] { (open, false), (other, true) })
        {
            using var none = new SecretBuffer();
            var entry = new KdbxEntry { Id = new Guid(1, 0, 0, new byte[8]), Times = new() };
            var value = side.Database.Pool.Take(none, isProtected);
            entry.FieldList.Add(new KdbxField { Key = "Password", Value = value });
            side.Root.EntryList.Add(entry);
        }

        Assert.True(Merge(open, other).IsEmpty);
    }

    [Fact]
    public void Unknown_content_of_an_item_of_data_stays()
    {
        SetData(_editor);
        var (open, other) = Both();
        other.Database.Meta.CustomData!.ItemList[0].AddUnknown(new(0, "Mock", [], []));

        var setting = Assert.Single(Merge(open, other).Settings);

        Assert.Equal((MergeSettingKind.CustomData, "mock"), (setting.Kind, setting.ItemName));
        Assert.Single(open.Database.Meta.CustomData!.Items[0].UnknownElements);
    }

    /// <summary>The value of the other version, in both directions the same.</summary>
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void Two_images_of_the_same_second_are_the_same_both_ways(byte here, byte there)
    {
        SetIcon(_editor, 9);
        var (open, other) = Both();
        open.Database.Meta.CustomIcons!.ItemList[0].Data = Value(open.Database, [here]);
        other.Database.Meta.CustomIcons!.ItemList[0].Data = Value(other.Database, [there]);

        Assert.True(Assert.Single(Merge(open, other).Settings).IsLost);
    }

    /// <summary>A group shows the icon since its deletion, and once nothing does, no group names it.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(0, false)]
    public void A_group_keeps_a_deleted_icon_like_an_entry(int changed, bool stays)
    {
        var icon = SetIcon(_editor, 9);
        _editor.Change(_group, draft => draft.CustomIcon = icon);
        _group.Times!.Modified = Hour(0);
        var (open, other) = Both();
        At(1);
        open.Editor.Change(draft => draft.RemoveIcon(icon));
        other.Group(_group).Times!.Modified = Hour(changed);

        Merge(open, other);

        Assert.Equal(stays ? 1 : 0, open.Database.Meta.CustomIcons!.Items.Count);
        Assert.Equal(stays ? icon : null, open.Group(_group).CustomIcon);
    }

    /// <summary>A note that is there twice counts with its later time, and one without a UUID stays.</summary>
    [Fact]
    public void Notes_of_deletions_count_by_their_latest_time()
    {
        var entry = Mock.Entry(_editor, _group, ("Title", "Mock", false));
        var (open, other) = Both();
        var notes = (other.Database.Root.DeletedObjects = new()).ItemList;
        other.Group(_group).EntryList.Clear();
        notes.Add(new KdbxDeletedObject { Id = entry.Id, DeletionTime = Hour(5) });
        notes.Add(new KdbxDeletedObject { Id = entry.Id, DeletionTime = Hour(1) });
        (open.Database.Root.DeletedObjects = new()).ItemList.Add(
            new KdbxDeletedObject { DeletionTime = Hour(1) }
        );
        At(3);
        open.Set(entry, "Notes", "changed");

        Merge(open, other, isSymmetric: false);

        Assert.Null(open.Find(entry));
        Assert.Equal(
            [null, entry.Id],
            open.Database.Root.DeletedObjects!.Items.Select(note => note.Id)
        );
        Assert.Equal(Hour(5), open.Database.Root.DeletedObjects.Items[1].DeletionTime);
    }

    /// <summary>The list has a limit, and the oldest notes go, as in an edit.</summary>
    [Fact]
    public void The_most_notes_stay_with_the_latest_deletions()
    {
        var (open, other) = Both();
        for (var i = 0; i < 12; i++)
        {
            var side = i % 2 == 0 ? open : other;
            (side.Database.Root.DeletedObjects ??= new()).ItemList.Add(
                new KdbxDeletedObject
                {
                    Id = new Guid(i + 1, 0, 0, new byte[8]),
                    DeletionTime = Hour(i),
                }
            );
        }
        var result = new KdbxMerger(new KdbxLimits { Objects = 8 }).Plan(
            open.Database,
            other.Database,
            Cancel
        );
        using var plan = Assert.IsType<MergePlanResult.Planned>(result).Plan;

        Assert.Equal(MergeOutcome.Applied, plan.Apply(() => { }, Cancel));

        Assert.Equal(
            Enumerable.Range(4, 8).Select(i => (DateTime?)Hour(i)),
            open.Database.Root.DeletedObjects!.Items.Select(note => note.DeletionTime).Order()
        );
    }

    /// <summary>A UUID can be that of a deleted entry and of a group that lives: the note has to stay.</summary>
    [Fact]
    public void A_note_stays_when_only_the_other_item_with_its_uuid_lives()
    {
        var entry = Mock.Entry(_editor, _group, ("Title", "Mock", false));
        _editor.AddGroup(Base.Root.Group, "Same").Id = entry.Id;
        var (open, other) = Both();
        At(1);
        open.Editor.Delete(open.Entry(entry));

        Merge(open, other);

        Assert.Null(open.Find(entry));
        Assert.Equal(entry.Id, Assert.Single(open.Database.Root.DeletedObjects!.Items).Id);
    }

    private static void SetData(KdbxEditor editor) =>
        editor.Change(draft =>
        {
            using var value = new SecretText("mock");
            draft.SetCustomData("mock", value);
        });

    private static Guid SetIcon(KdbxEditor editor, byte image)
    {
        var id = Guid.Empty;
        editor.Change(draft =>
        {
            using var bytes = new SecretBytes([image]);
            id = draft.AddIcon(bytes);
        });
        return id;
    }

    private static SecretValue Value(KdbxDatabase database, byte[] bytes)
    {
        using var buffer = new SecretBuffer();
        bytes.CopyTo(buffer.GetSpan(bytes.Length));
        buffer.Advance(bytes.Length);
        return database.Pool.Take(buffer, isProtected: false);
    }
}

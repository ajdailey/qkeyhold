using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// Each part of an entry and of a group is compared: the plan names it, and a content that loses is kept or
/// named as lost.
/// </summary>
public sealed class MergeContentTests : MergeTest
{
    private readonly KdbxEntry _entry;
    private readonly KdbxGroup _group;

    public MergeContentTests()
    {
        At(0);
        var editor = Mock.Editor(Base, Clock);
        _group = editor.AddGroup(Base.Root.Group, "Group");
        _entry = Mock.Entry(
            editor,
            _group,
            ("Title", "Mock", false),
            ("Password", "mock", true),
            ("Own", "mock", true)
        );
        var type = _entry.AutoType = new KdbxAutoType { Enabled = true, Obfuscation = 0 };
        type.WindowList.Add(new KdbxAutoTypeWindow { Window = "a", Sequence = "b" });
        _entry.ForegroundColor = "#00ff00";
        _entry.Times!.Expiry = Hour(1);
        _group.Times!.Expiry = Hour(1);
    }

    public static TheoryData<string, MergeParts> EntryParts =>
        new()
        {
            { "Title", MergeParts.Title },
            { "UserName", MergeParts.UserName },
            { "Password", MergeParts.Password },
            { "URL", MergeParts.Url },
            { "Notes", MergeParts.Notes },
            { "Own", MergeParts.OtherFields },
            { "name of a field", MergeParts.OtherFields },
            { "attachment", MergeParts.Attachments },
            { "icon", MergeParts.Appearance },
            { "foreground", MergeParts.Appearance },
            { "background", MergeParts.Appearance },
            { "tags", MergeParts.Tags },
            { "expires", MergeParts.Expiry },
            { "override", MergeParts.Behavior },
            { "quality", MergeParts.Behavior },
            { "auto-type", MergeParts.Behavior },
            { "obfuscation", MergeParts.Behavior },
            { "sequence", MergeParts.Behavior },
            { "window", MergeParts.Behavior },
            { "window sequence", MergeParts.Behavior },
            { "data", MergeParts.OtherData },
            { "unknown", MergeParts.OtherData },
        };

    /// <summary>The older content goes into the history, whichever part it is.</summary>
    [Theory]
    [MemberData(nameof(EntryParts))]
    public void Every_part_of_an_entry_is_compared(string part, MergeParts expected)
    {
        var (open, other) = Both();
        Change(other.Database, other.Entry(_entry), part);
        other.Entry(_entry).Times!.Modified = Hour(2);

        var item = Assert.Single(Merge(open, other).Items);

        Assert.Equal((expected, MergeSide.Other), (item.Parts, item.Source));
        // Another program drops what it does not know, so the version without it is none of its own.
        Assert.Equal(part == "unknown" ? MergeLoser.None : MergeLoser.ToHistory, item.Loser);
    }

    public static TheoryData<string, MergeParts> GroupParts =>
        new()
        {
            { "name", MergeParts.Title },
            { "notes", MergeParts.Notes },
            { "icon", MergeParts.Appearance },
            { "tags", MergeParts.Tags },
            { "expires", MergeParts.Expiry },
            { "sequence", MergeParts.Behavior },
            { "auto-type", MergeParts.Behavior },
            { "searching", MergeParts.Behavior },
            { "data", MergeParts.OtherData },
            { "unknown", MergeParts.OtherData },
            { "unknown in the times", MergeParts.OtherData },
        };

    /// <summary>A group has no history. What only one version has beside the rest is not lost.</summary>
    [Theory]
    [MemberData(nameof(GroupParts))]
    public void Every_part_of_a_group_is_compared(string part, MergeParts expected)
    {
        var (open, other) = Both();
        Change(other.Group(_group), other.Database, part);
        other.Group(_group).Times!.Modified = Hour(2);

        var item = Assert.Single(Merge(open, other).Items);

        Assert.Equal((expected, MergeSide.Other), (item.Parts, item.Source));
        Assert.Equal(
            expected == MergeParts.OtherData ? MergeLoser.None : MergeLoser.Lost,
            item.Loser
        );
        Assert.True(item.ChangesDatabase);
    }

    /// <summary>Clients write these in forms of their own.</summary>
    [Fact]
    public void Another_form_of_the_same_content_is_no_difference()
    {
        var (open, other) = Both();
        var entry = other.Entry(_entry);
        entry.ForegroundColor = "#00FF00";
        (entry.BackgroundColor, entry.OverrideUrl, entry.QualityCheck) = ("", "", true);
        // A time that is switched off.
        (entry.Times!.Expires, entry.Times.Expiry) = (false, Hour(9));
        entry.FieldList.Reverse();
        entry.FieldList.Add(new KdbxField { Key = "URL", Value = Value(other.Database, "") });

        Assert.True(Plan(open.Database, other.Database).IsEmpty);
    }

    [Fact]
    public void Only_another_time_of_a_group_is_named_as_that()
    {
        var (open, other) = Both();
        other.Group(_group).Times!.Modified = Hour(2);

        var item = Assert.Single(Merge(open, other).Items);

        Assert.Equal((MergeParts.Time, MergeLoser.None), (item.Parts, item.Loser));
        Assert.Equal(Hour(2), open.Group(_group).Times!.Modified);
    }

    /// <summary>Two versions that only differ in the time of a version inside them.</summary>
    [Fact]
    public void The_time_of_a_nested_version_counts()
    {
        var (open, other) = Both();
        Nest(open, 1);
        Nest(other, 2);

        Merge(open, other);

        Assert.Equal(2, open.Entry(_entry).History!.Items.Count);

        void Nest(Side side, int hour)
        {
            var inner = new KdbxEntry
            {
                Id = _entry.Id,
                Times = new KdbxTimes { Modified = Hour(hour) },
            };
            var version = new KdbxEntry { Id = _entry.Id, History = new() };
            version.History.ItemList.Add(inner);
            (side.Entry(_entry).History = new()).ItemList.Add(version);
        }
    }

    /// <summary>With the same content the mark stays, whichever version has it and whatever the times say.</summary>
    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    public void A_mark_for_protection_stays_with_the_same_content(bool openHasIt, int hour)
    {
        var (open, other) = Both();
        var without = openHasIt ? other : open;
        Unprotect(without);
        other.Entry(_entry).Times!.Modified = Hour(hour);

        var item = Assert.Single(Merge(open, other).Items);

        Assert.True(MockContent.Field(open.Entry(_entry), "Password").IsProtected);
        Assert.Equal(MergeParts.Protection | (hour == 0 ? 0 : MergeParts.Time), item.Parts);
        Assert.Equal(!openHasIt || hour == 1, item.ChangesDatabase);
        Assert.Equal("mock", MockContent.Field(open.Entry(_entry), "Password").Text());
    }

    /// <summary>Another content is taken as a whole, and the plan says that its marks are others.</summary>
    [Fact]
    public void A_mark_that_goes_with_another_content_is_named()
    {
        var (open, other) = Both();
        Unprotect(other);
        At(1);
        other.Set(_entry, "Notes", "changed");

        var item = Assert.Single(Merge(open, other).Items);

        Assert.Equal(MergeParts.Notes | MergeParts.Protection, item.Parts);
        Assert.False(MockContent.Field(open.Entry(_entry), "Password").IsProtected);
    }

    private void Unprotect(Side side)
    {
        foreach (var version in side.Entry(_entry).WithVersions())
        {
            version.FieldList.Single(field => field.Key == "Password").Value = Value(
                side.Database,
                "mock"
            );
        }
    }

    private static void Change(KdbxDatabase database, KdbxEntry entry, string part)
    {
        switch (part)
        {
            case "name of a field":
                entry.FieldList.Single(field => field.Key == "Own").Key = "Other";
                break;
            case "attachment":
                entry.AttachmentList.Add(
                    new KdbxAttachment { Name = "a", Content = Value(database, "a") }
                );
                break;
            case "icon":
                entry.Icon = 7;
                break;
            case "foreground":
                entry.ForegroundColor = "#FF0000";
                break;
            case "background":
                entry.BackgroundColor = "#FF0000";
                break;
            case "tags":
                entry.Tags = "a";
                break;
            case "expires":
                entry.Times!.Expires = true;
                break;
            case "override":
                entry.OverrideUrl = "mock://";
                break;
            case "quality":
                entry.QualityCheck = false;
                break;
            case "auto-type":
                entry.AutoType!.Enabled = false;
                break;
            case "obfuscation":
                entry.AutoType!.Obfuscation = 1;
                break;
            case "sequence":
                entry.AutoType!.DefaultSequence = "a";
                break;
            case "window":
                entry.AutoType!.WindowList[0].Window = "c";
                break;
            case "window sequence":
                entry.AutoType!.WindowList[0].Sequence = "c";
                break;
            case "data":
                (entry.CustomData = new()).ItemList.Add(Item(database));
                break;
            case "unknown":
                entry.AutoType!.AddUnknown(new UnknownElement(0, "Mock", [], []));
                break;
            default:
                entry.FieldList.RemoveAll(field => field.Key == part);
                entry.FieldList.Add(
                    new KdbxField
                    {
                        Key = part,
                        Value = Value(database, "new", part is "Password" or "Own"),
                    }
                );
                break;
        }
    }

    private static void Change(KdbxGroup group, KdbxDatabase database, string part)
    {
        switch (part)
        {
            case "name":
                group.Name = "New";
                break;
            case "notes":
                group.Notes = "New";
                break;
            case "icon":
                group.Icon = 7;
                break;
            case "tags":
                group.Tags = "a";
                break;
            case "expires":
                group.Times!.Expires = true;
                break;
            case "sequence":
                group.DefaultAutoTypeSequence = "a";
                break;
            case "auto-type":
                group.EnableAutoType = KdbxInherited.No;
                break;
            case "searching":
                group.EnableSearching = KdbxInherited.No;
                break;
            case "data":
                (group.CustomData = new()).ItemList.Add(Item(database));
                break;
            case "unknown":
                group.AddUnknown(new UnknownElement(0, "Mock", [], []));
                break;
            default:
                group.Times!.AddUnknown(new UnknownElement(0, "Mock", [], []));
                break;
        }
    }

    private static KdbxCustomData Item(KdbxDatabase database) =>
        new() { Key = "a", Value = Value(database, "a") };

    private static SecretValue Value(KdbxDatabase database, string text, bool isProtected = false)
    {
        using var buffer = new SecretBuffer();
        var bytes = System.Text.Encoding.UTF8.GetBytes(text);
        bytes.CopyTo(buffer.GetSpan(bytes.Length + 1));
        buffer.Advance(bytes.Length);
        return database.Pool.Take(buffer, isProtected);
    }
}

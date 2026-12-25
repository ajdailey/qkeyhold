using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>What every fixture of the matrix holds.</summary>
internal static class MockContent
{
    private static readonly DateTime _day = new(2024, 2, 29, 12, 34, 56, DateTimeKind.Utc);

    private static readonly Guid _icon = Id(9, 1);

    /// <summary>Compares a database with the content its client was told to write.</summary>
    /// <param name="database">The database.</param>
    /// <param name="isKeePassXc">True when KeePassXC saved it after KeePass.</param>
    /// <param name="is4">False when the content was in KDBX 3.1 once, or null to go by the file.</param>
    internal static void Check(KdbxDatabase database, bool isKeePassXc, bool? is4 = null)
    {
        var has4 = is4 ?? database.Header.Major == 4;
        Assert.Empty(database.ReadOnlyReasons);
        Assert.Empty(database.UnknownElements);
        Assert.Equal(
            isKeePassXc ? new DatabaseContents(7, 5, 2 + 2, 4) : new DatabaseContents(6, 4, 2, 3),
            database.Contents
        );
        var is41 = database.Header is { Major: 4, Minor: 1 };
        CheckMeta(database, is41);
        CheckGroups(database.Root.Group, is41, has4, isKeePassXc);
        CheckEntry(database.Root.Group.Entries[0], has4, isKeePassXc);
        CheckSmallEntries(database.Root.Group, is41);
        var deleted = Assert.Single(database.Root.DeletedObjects!.Items);
        Assert.Equal((Id(7, 1), _day), (deleted.Id, deleted.DeletionTime));
    }

    private static void CheckMeta(KdbxDatabase database, bool is41)
    {
        var meta = database.Meta;
        Assert.Equal("Mock database \u00e9\u4e2d", meta.DatabaseName);
        Assert.Equal("Line one\nLine two", meta.DatabaseDescription);
        Assert.Equal("mock-default", meta.DefaultUserName);
        Assert.Equal(100U, meta.MaintenanceHistoryDays);
        Assert.Equal("#1122EE", meta.Color, ignoreCase: true);
        Assert.Equal((7, 1000000L), (meta.HistoryMaxItems, meta.HistoryMaxSize));
        Assert.Equal((-1L, -1L), (meta.MasterKeyChangeRec, meta.MasterKeyChangeForce));
        Assert.Equal((true, Id(1, 5)), (meta.RecycleBinEnabled, meta.RecycleBin));
        Assert.Equal(_day, meta.RecycleBinChanged);
        Assert.Equal(Id(1, 1), meta.LastSelectedGroup);
        Assert.Equal(DateTimeKind.Utc, meta.DatabaseNameChanged!.Value.Kind);
        Assert.InRange(meta.DatabaseNameChanged.Value.Year, 2026, 2030);
        Assert.Equal((false, true), (meta.MemoryProtection!.Title, meta.MemoryProtection.Password));
        var icon = Assert.Single(meta.CustomIcons!.Items);
        Assert.Equal(_icon, icon.Id);
        Assert.Equal((byte[])[0x89, (byte)'P', (byte)'N', (byte)'G'], icon.Data!.Bytes()[..4]);
        Assert.Equal(is41 ? "Mock icon" : null, icon.Name);
        Assert.Equal(is41 ? _day : null, icon.LastModificationTime);
        if (is41)
        {
            var item = Assert.Single(meta.CustomData!.Items, item => item.Key == "Mock_Item");
            Assert.Equal("database value", item.Value.Text());
            Assert.NotNull(item.LastModificationTime);
        }
    }

    private static void CheckGroups(KdbxGroup root, bool is41, bool is4, bool isKeePassXc)
    {
        Assert.Equal((Id(1, 0), "Mock root"), (root.Id, root.Name));
        Assert.Equal(
            (string[])["Nested", "Empty", "Bin", .. isKeePassXc ? (string[])["XC-Group"] : []],
            root.Groups.Select(group => group.Name)
        );
        var nested = root.Groups[0];
        Assert.Equal((Id(1, 1), "Group notes"), (nested.Id, nested.Notes));
        Assert.Equal(_icon, nested.CustomIcon);
        Assert.Equal("{PASSWORD}", nested.DefaultAutoTypeSequence);
        Assert.Equal(
            (KdbxInherited.No, KdbxInherited.Inherit),
            (nested.EnableAutoType, nested.EnableSearching)
        );
        Assert.Equal(is41 ? "group-tag" : "", nested.Tags ?? "");
        if (is4)
        {
            var item = Assert.Single(nested.CustomData!.Items, item => item.Key == "Mock_Group");
            Assert.Equal("group value", item.Value.Text());
        }
        Assert.Empty(root.Groups[1].Entries);
        Assert.Equal(KdbxInherited.No, root.Groups[2].EnableSearching);
        Assert.Equal("Deepest", Assert.Single(Assert.Single(nested.Groups).Groups).Name);
        if (isKeePassXc)
        {
            CheckKeePassXc(Assert.Single(root.Groups[3].Entries));
        }
    }

    private static void CheckKeePassXc(KdbxEntry entry)
    {
        Assert.Equal("XC-Entry", Field(entry, "Title").Text());
        Assert.Equal("mock-xc-2", Field(entry, "UserName").Text());
        Assert.Equal("mock-xc-password", Field(entry, "Password").Text());
        Assert.True(Field(entry, "Password").IsProtected);
        Assert.Equal(
            ["mock-xc", "mock-xc-2"],
            entry.History!.Items.Select(old => Field(old, "UserName").Text())
        );
        var attachment = Assert.Single(entry.Attachments);
        Assert.Equal(("xc.txt", "mock"), (attachment.Name, attachment.Content.Text()));
    }

    private static void CheckEntry(KdbxEntry entry, bool is4, bool isKeePassXc)
    {
        Assert.Equal(Id(2, 1), entry.Id);
        (string Key, string Value, bool Hidden)[] fields =
        [
            ("Blanks", "  two  ", false),
            ("Empty", "", false),
            ("Empty hidden", "", true),
            ("Hidden", "hidden value", true),
            ("Hidden lines", "a\r\nb\rc\n", true),
            ("Invisible", "a\u200bb\u202ec\u2764\ufe0f", false),
            ("Invisible hidden", "a\u200bb\u202ec\u2764\ufe0f", true),
            ("Notes", "First line\nSecond\tline", false),
            ("Only blanks", "   ", false),
            ("Password", "mock-p\u00e4ss-\u5bc6\u7801-\U0001F600", true),
            ("Plain", "plain \"value\" 'x'", false),
            ("Title", "Everything", false),
            ("URL", "https://example.invalid/?a=1&b=<2>", false),
            ("UserName", "mock-user", false),
        ];
        Assert.Equal(
            fields.Select(field => (field.Key, field.Value)),
            entry
                .Fields.Select(field => (field.Key!, field.Value.Text()))
                .OrderBy(field => field.Item1, StringComparer.Ordinal)
        );
        Assert.All(fields, field =>
            Assert.Equal(field.Hidden, Field(entry, field.Key).IsProtected)
        );
        Assert.Equal(["one", "two"], entry.Tags!.Split(';', ','));
        Assert.Equal(isKeePassXc ? 0 : 1, entry.Icon);
        Assert.Equal(_icon, entry.CustomIcon);
        Assert.Equal(("#FF0000", "#00FF80"), (entry.ForegroundColor, entry.BackgroundColor));
        Assert.Equal("cmd://mock", entry.OverrideUrl);
        var times = entry.Times!;
        Assert.Equal(
            (_day, _day, true, 3UL),
            (times.Created, times.Expiry, times.Expires, times.UsageCount)
        );
        CheckAttachments(entry);
        CheckAutoType(entry.AutoType!);
        Assert.Equal(
            ["mock-old-1", "mock-old-2"],
            entry.History!.Items.Select(old => Field(old, "Password").Text())
        );
        if (is4)
        {
            var item = Assert.Single(entry.CustomData!.Items, item => item.Key == "Mock_Entry");
            Assert.Equal("entry value", item.Value.Text());
        }
    }

    private static void CheckAttachments(KdbxEntry entry)
    {
        var attachments = entry.Attachments.ToDictionary(each => each.Name!, each => each.Content!);
        Assert.Equal(
            ["a.txt", "hidden.bin", "same.txt"],
            attachments.Keys.Order(StringComparer.Ordinal)
        );
        Assert.Equal("mock attachment", attachments["a.txt"].Text());
        Assert.Same(attachments["a.txt"], attachments["same.txt"]);
        Assert.Equal(
            Enumerable.Range(0, 3000).Select(i => (byte)((i * 7) + (i / 256))),
            attachments["hidden.bin"].Bytes()
        );
    }

    private static void CheckAutoType(KdbxAutoType autoType)
    {
        Assert.Equal(
            (true, 1, "{USERNAME}{ENTER}"),
            (autoType.Enabled, autoType.Obfuscation, autoType.DefaultSequence)
        );
        Assert.Equal(
            [("Mock window*", "{PASSWORD}"), ("Other", "")],
            autoType.Windows.Select(window => (window.Window!, window.Sequence!))
        );
    }

    private static void CheckSmallEntries(KdbxGroup root, bool is41)
    {
        var deep = Assert.Single(root.Groups[0].Groups[0].Groups[0].Entries);
        Assert.Equal("mock-deep", Field(deep, "Password").Text());
        Assert.Equal(is41 ? false : null, deep.QualityCheck);
        Assert.Equal(is41 ? Id(1, 1) : null, deep.PreviousParentGroup);
        Assert.Equal(
            "mock-deleted",
            Field(Assert.Single(root.Groups[2].Entries), "Password").Text()
        );
        var blank = root.Entries[1];
        Assert.Equal(("", ""), (Field(blank, "Title").Text(), Field(blank, "Password").Text()));
    }

    /// <summary>A field that must be there once.</summary>
    internal static SecretValue Field(KdbxEntry entry, string key) =>
        Assert.Single(entry.Fields, field => field.Key == key).Value!;

    private static Guid Id(byte kind, byte number)
    {
        var bytes = new byte[16];
        (bytes[0], bytes[15]) = (kind, number);
        return new Guid(bytes, bigEndian: true);
    }
}

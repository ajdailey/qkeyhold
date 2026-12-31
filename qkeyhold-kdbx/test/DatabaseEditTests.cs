using System.Runtime.InteropServices;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The settings and shared data of a database.</summary>
public sealed class DatabaseEditTests : EditTest
{
    [Fact]
    public void A_new_key_is_noted()
    {
        Later();
        Editor.NoteKeyChange();
        Assert.Equal(Clock.Seconds, Database.Meta.MasterKeyChanged);
    }

    [Fact]
    public void The_name_and_the_description_are_changed()
    {
        var created = Database.Meta.SettingsChanged;

        Assert.True(Editor.Change(draft => draft.Name = "new"));
        var changed = Clock.Seconds;
        Later();
        Assert.False(Editor.Change(draft => (draft.Name, draft.Description) = ("new", null)));
        Assert.True(Editor.Change(draft => draft.Description = "text"));

        var meta = Database.Meta;
        Assert.Equal(("new", "text"), (meta.DatabaseName, meta.DatabaseDescription));
        Assert.Equal(
            (changed, Clock.Seconds, created),
            (meta.DatabaseNameChanged, meta.DatabaseDescriptionChanged, meta.SettingsChanged)
        );
        Refused(EditError.InvalidText, () => Editor.Change(draft => draft.Name = "\0"));
        Assert.Equal("new", meta.DatabaseName);
    }

    /// <summary>A database of version 4.0 stays one: times and names of these need 4.1.</summary>
    [Fact]
    public void Custom_data_is_set_and_removed_without_a_newer_version()
    {
        var entry = Entry("a");
        Editor.Change(draft => Set(draft, "Mock", "1"));
        Editor.Change(Root, draft => Set(draft, "Mock", "2"));
        Editor.Change(entry, draft => Set(draft, "Mock", "3"));

        Assert.False(Editor.Change(draft => Set(draft, "Mock", "1")));
        Assert.Equal(["1"], Values(Database.Meta.CustomData));
        Assert.Equal(["2"], Values(Root.CustomData));
        Assert.Equal(["3"], Values(entry.CustomData));
        Assert.Null(Assert.Single(entry.History!.Items).CustomData);
        Refused(EditError.InvalidText, () => Editor.Change(draft => Set(draft, "", "1")));
        Refused(EditError.InvalidText, () => Editor.Change(draft => Set(draft, "a", "\0")));
        Refused(EditError.NotFound, () => Editor.Change(draft => draft.RemoveCustomData("a")));

        using var key = Saved.Key();
        var written = Assert.IsType<WriteResult.Written>(Saved.Write(Database, key).Result);
        Assert.Equal((0, 0), (written.Header.Minor, written.NewerContent.Count));

        Editor.Change(entry, draft => draft.RemoveCustomData("Mock"));
        Assert.Empty(entry.CustomData!.Items);
        Assert.Equal(["3"], Values(entry.History.Items[1].CustomData));
    }

    /// <summary>An item that has a time gets the new one, and a protected item stays protected.</summary>
    [Fact]
    public void Custom_data_keeps_its_form()
    {
        using var database = MockDocument.Open(FullDocument.File());
        var editor = Mock.Editor(database, Clock);

        editor.Change(draft =>
        {
            Set(draft, "Hidden", "\0");
            Set(draft, "Mock", "new");
            Set(draft, "Added", "new");
        });

        var items = database.Meta.CustomData!.Items;
        Assert.Equal(["Mock", "Hidden", "Added"], items.Select(item => item.Key));
        Assert.Equal([false, true, false], items.Select(item => item.Value!.IsProtected));
        // The file has version 4.1 already.
        Assert.All(items, item => Assert.Equal(Clock.Seconds, item.LastModificationTime));
        using var again = Saved.Reopened(database);
        Assert.Empty(ModelComparison.Differences(database, again));
    }

    /// <summary>
    /// UUIDs whose hash codes in .NET are equal, as somebody can choose them, take no more comparisons than others.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Many_icons_are_removed_in_one_pass(bool isChosen)
    {
        const int count = 2000;
        Guid[] ids = [.. Enumerable.Range(0, count).Select(Id)];
        Editor.Change(draft => Add(draft, [1]));
        var icons = Database.Meta.CustomIcons!.ItemList;
        var data = icons[0].Data;
        icons.Clear();
        icons.AddRange(ids.Select(id => new KdbxIcon { Id = id, Data = data }));
        Root.EntryList.AddRange(
            ids.Select(id => new KdbxEntry { Id = Guid.NewGuid(), CustomIcon = id })
        );

        Editor.Change(draft => Array.ForEach(ids, draft.RemoveIcon));

        Assert.All(Root.Entries, entry => Assert.Null(entry.CustomIcon));
        Assert.Empty(Database.Meta.CustomIcons.Items);
        // For each icon two in the draft, one for what shows it, and few more. None says that a list is searched.
        Assert.InRange(Editor.Ids.Comparisons, count * 3, count * 7 / 2);

        Guid Id(int number) =>
            isChosen
                ? new Guid(MemoryMarshal.AsBytes<int>([number, number, 1, 2]))
                : Guid.NewGuid();
    }

    /// <summary>A file has a UUID twice. The first one goes, and then the second.</summary>
    [Fact]
    public void Icons_with_one_uuid_are_removed_one_by_one()
    {
        var id = Guid.NewGuid();
        Editor.Change(draft =>
        {
            Add(draft, [1]);
            Add(draft, [2]);
            Add(draft, [3]);
        });
        var icons = Database.Meta.CustomIcons!.ItemList;
        (icons[0].Id, icons[2].Id) = (id, id);

        Editor.Change(draft => draft.RemoveIcon(id));
        Assert.Equal(
            [2, 3],
            Database.Meta.CustomIcons!.Items.Select(icon => icon.Data!.Bytes()[0])
        );

        Editor.Change(draft =>
        {
            draft.RemoveIcon(id);
            Refused(EditError.NotFound, () => draft.RemoveIcon(id));
            var added = Add(draft, [4]);
            draft.RenameIcon(added, "new");
            draft.RemoveIcon(added);
        });
        Assert.Equal(2, Assert.Single(Database.Meta.CustomIcons.Items).Data!.Bytes()[0]);
    }

    /// <summary>The list is full, and one that is removed makes room for one that is added.</summary>
    [Fact]
    public void A_removed_icon_makes_room_in_the_same_edit()
    {
        Editor.Change(draft =>
        {
            Add(draft, [1]);
            Add(draft, [2]);
        });
        using var full = MockDocument.Open(Saved.File(Database), new KdbxLimits { Objects = 2 });
        var editor = Mock.Editor(full, Clock);
        Refused(EditError.TooLarge, () => editor.Change(draft => Add(draft, [3])));

        editor.Change(draft =>
        {
            draft.RemoveIcon(full.Meta.CustomIcons!.Items[0].Id!.Value);
            Add(draft, [3]);
        });

        Assert.Equal([2, 3], full.Meta.CustomIcons!.Items.Select(icon => icon.Data!.Bytes()[0]));
    }

    [Fact]
    public void Icons_are_added_used_and_removed()
    {
        // The database has no list of icons yet.
        Refused(EditError.NotFound, () => Editor.Change(draft => draft.RemoveIcon(Guid.NewGuid())));
        var entry = Entry("a");
        Guid icon = default;
        Guid named = default;
        Editor.Change(draft =>
        {
            icon = Add(draft, [1, 2, 3]);
            named = Add(draft, [4], "name");
        });
        Editor.Change(entry, draft => draft.CustomIcon = icon);
        Editor.Change(entry, draft => draft.CustomIcon = named);
        Editor.Change(Root, draft => draft.CustomIcon = icon);
        Editor.Change(draft => draft.RenameIcon(icon, "other"));
        Assert.False(Editor.Change(draft => draft.RenameIcon(icon, "other")));

        var icons = Database.Meta.CustomIcons!.Items;
        Assert.Equal(["other", "name"], icons.Select(each => each.Name));
        Assert.Equal((byte[])[1, 2, 3], icons[0].Data!.Bytes());
        Later();

        Editor.Change(draft => draft.RemoveIcon(icon));

        // From every place, versions included, because it would name nothing.
        Assert.Null(Root.CustomIcon);
        Assert.Equal(named, entry.CustomIcon);
        Assert.All(entry.History!.Items, version => Assert.Null(version.CustomIcon));
        Assert.Equal(named, Assert.Single(Database.Meta.CustomIcons.Items).Id);
        var deleted = Assert.Single(Database.Root.DeletedObjects!.Items);
        Assert.Equal((icon, Clock.Seconds), (deleted.Id, deleted.DeletionTime));
        Refused(EditError.NotFound, () => Editor.Change(draft => draft.RemoveIcon(icon)));
        Refused(EditError.NotFound, () => Editor.Change(draft => draft.RenameIcon(icon, "a")));
        Refused(EditError.InvalidValue, () => Editor.Change(draft => Add(draft, [])));
        Refused(EditError.NotFound, () => Editor.Change(entry, draft => draft.CustomIcon = icon));
    }

    [Fact]
    public void A_change_of_the_database_that_fails_changes_nothing()
    {
        Guid icon = default;
        Editor.Change(draft =>
        {
            icon = Add(draft, [1]);
            Set(draft, "Mock", "1");
        });
        Editor.Change(Root, draft => draft.CustomIcon = icon);
        using var before = Saved.Reopened(Database);
        DatabaseDraft? kept = null;

        Assert.Throws<FormatException>(() =>
            Editor.Change(draft =>
            {
                kept = draft;
                draft.Name = "new";
                Set(draft, "Mock", "2");
                Set(draft, "Other", "2");
                Add(draft, [2]);
                draft.RenameIcon(icon, "new");
                draft.RemoveIcon(icon);
                throw new FormatException();
            })
        );

        Assert.Empty(ModelComparison.Differences(before, Database));
        Assert.Throws<InvalidOperationException>(() => kept!.Name = "late");
        Assert.Throws<InvalidOperationException>(() => Set(kept!, "Mock", "late"));
        Assert.Throws<InvalidOperationException>(() => Add(kept!, [3]));
        Assert.Throws<InvalidOperationException>(() => kept!.RemoveIcon(icon));
    }

    private static string[] Values(KdbxList<KdbxCustomData>? data) =>
        [.. data!.Items.Select(item => item.Value.Text())];

    private static void Set(Draft draft, string name, string value)
    {
        using var text = new SecretText(value);
        draft.SetCustomData(name, text);
    }

    private static Guid Add(DatabaseDraft draft, byte[] image, string? name = null)
    {
        using var bytes = new SecretBytes(image);
        return draft.AddIcon(bytes, name);
    }
}

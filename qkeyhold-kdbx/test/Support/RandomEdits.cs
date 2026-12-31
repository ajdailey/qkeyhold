using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>Random edits of a database, as a user could make them.</summary>
/// <param name="random">Gives the same edits for the same seed.</param>
/// <param name="hasAll">
/// Without it no icon is made or removed, no group moved, nothing thrown away, and no content comes twice.
/// </param>
internal sealed class RandomEdits(SeededRandom random, bool hasAll)
{
    private int _number;

    /// <summary>Makes one edit. One that has nothing to work on does nothing.</summary>
    internal void Next(KdbxDatabase database, KdbxEditor editor)
    {
        _number++;
        KdbxGroup[] groups = [.. database.Root.Group.WithGroups()];
        KdbxEntry[] entries = [.. groups.SelectMany(group => group.Entries)];
        var group = random.GetItems(groups, 1)[0];
        var target = random.GetItems(groups, 1)[0];
        var entry = entries.Length == 0 ? null : random.GetItems(entries, 1)[0];
        try
        {
            if (entry is null || random.Next(5) == 0)
            {
                Add(editor, group);
            }
            else if (random.Next(2) == 0)
            {
                Change(database, editor, entry);
            }
            else
            {
                Arrange(database, editor, entry, group, target);
            }
        }
        catch (EditException)
        {
            // The root group, or a group into itself.
        }
        Name(database, [.. groups], [.. entries]);
    }

    /// <summary>Gives new items a UUID that the seed repeats.</summary>
    private void Name(KdbxDatabase database, HashSet<KdbxGroup> groups, HashSet<KdbxEntry> entries)
    {
        foreach (var group in database.Root.Group.WithGroups())
        {
            if (!groups.Contains(group))
            {
                var isBin = group.Id == database.Meta.RecycleBin;
                group.Id = new Guid(random.Bytes(16));
                database.Meta.RecycleBin = isBin ? group.Id : database.Meta.RecycleBin;
            }
            foreach (var entry in group.Entries.Where(entry => !entries.Contains(entry)))
            {
                entry.Id = new Guid(random.Bytes(16));
            }
        }
    }

    private void Add(KdbxEditor editor, KdbxGroup group)
    {
        if (random.Next(3) == 0)
        {
            editor.AddGroup(group, $"Group {_number} {random.Next(1000)}");
            return;
        }
        Mock.Entry(
            editor,
            group,
            ("Title", $"Entry {random.Next(1000)}", false),
            ("Password", $"{random.Next()}", true)
        );
    }

    private void Change(KdbxDatabase database, KdbxEditor editor, KdbxEntry entry)
    {
        switch (random.Next(hasAll ? 8 : 6))
        {
            case 0:
                Mock.Attach(
                    editor,
                    entry,
                    $"{random.Next(3)}.bin",
                    random.Bytes(random.Next(8, 40))
                );
                break;
            case 1:
                editor.Change(entry, draft => draft.Tags = $"a;{random.Next()}");
                break;
            case 2 when hasAll && entry.History?.Items is { Count: > 0 } versions:
                editor.RestoreVersion(entry, versions[random.Next(versions.Count)]);
                break;
            case 3:
                using (var value = new SecretText($"{random.Next()}"))
                {
                    editor.Change(entry, draft => draft.SetCustomData("mock", value));
                }
                break;
            case 6:
                editor.Change(draft =>
                {
                    using var image = new SecretBytes([(byte)random.Next(5)]);
                    draft.AddIcon(image);
                });
                database.Meta.CustomIcons!.ItemList[^1].Id = new Guid(random.Bytes(16));
                break;
            case 7 when database.Meta.CustomIcons?.Items is { Count: > 0 } icons:
                var icon = icons[random.Next(icons.Count)].Id!.Value;
                if (random.Next(4) == 0)
                {
                    editor.Change(draft => draft.RemoveIcon(icon));
                }
                else
                {
                    editor.Change(entry, draft => draft.CustomIcon = icon);
                }
                break;
            default:
                Mock.Set(
                    editor,
                    entry,
                    random.GetItems(["Password", "Notes", "Own"], 1)[0],
                    $"{random.Next()}"
                );
                break;
        }
    }

    private void Arrange(
        KdbxDatabase database,
        KdbxEditor editor,
        KdbxEntry entry,
        KdbxGroup group,
        KdbxGroup target
    )
    {
        switch (random.Next(12))
        {
            case 0 or 1 or 2:
                editor.Move(entry, target);
                break;
            case 3 or 4 when hasAll:
                editor.Move(group, target);
                break;
            case 5 when hasAll:
                editor.Recycle(entry, "Bin");
                break;
            case 6 when hasAll:
                editor.Recycle(group, "Bin");
                break;
            case 7:
                editor.Delete(entry);
                break;
            case 8:
                editor.Delete(group);
                break;
            case 9:
                editor.Change(group, draft => draft.Notes = $"{random.Next()}");
                break;
            case 10:
                editor.Change(draft => draft.Name = $"{random.Next()}");
                break;
            default:
                using (var value = new SecretText($"{random.Next()}"))
                {
                    var name = $"item {random.Next(3)}";
                    if (random.Next(2) == 0)
                    {
                        editor.Change(draft => draft.SetCustomData(name, value));
                    }
                    else
                    {
                        editor.Change(group, draft => draft.SetCustomData(name, value));
                    }
                }
                break;
        }
    }
}

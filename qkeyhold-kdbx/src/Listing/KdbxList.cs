using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Listing;

/// <summary>The list of a <see cref="KdbxDatabase"/>. Its texts are the values of the database itself.</summary>
/// <param name="database">The database.</param>
/// <param name="groups">The groups.</param>
/// <param name="entries">The entries.</param>
/// <param name="sources">The entries of the database, in the same order.</param>
/// <param name="bin">The recycle bin, or null.</param>
internal sealed class KdbxList(
    KdbxDatabase database,
    GroupItem[] groups,
    EntryItem[] entries,
    KdbxEntry[] sources,
    GroupItem? bin
) : DatabaseList
{
    public override long Revision { get; } = database.Revision;

    public override IReadOnlyList<GroupItem> Groups => groups;

    public override IReadOnlyList<EntryItem> Entries => entries;

    public override GroupItem? Bin => bin;

    public override EntryDetails? Describe(EntryItem entry, CancellationToken cancel) =>
        database.Browse(() => Describe(entry, sources[entry.Index], cancel), Revision);

    public override SecretText? ReadField(FieldItem field) =>
        database.Browse(
            () =>
                sources[field.Entry].FieldList[field.Index].Value is { } value
                    ? value.ToText()
                    : new SecretText([]),
            Revision
        );

    private static EntryDetails Describe(EntryItem item, KdbxEntry entry, CancellationToken cancel)
    {
        KdbxField? notes = null;
        var standard = new Dictionary<string, FieldItem>(StringComparer.Ordinal);
        var fields = new List<FieldItem>();
        // Of two standard fields with one name the first counts, and the other is one of the rest.
        for (var i = 0; i < entry.FieldList.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var field = entry.FieldList[i];
            if (ListBuilder.IsStandard(field.Key) && !standard.ContainsKey(field.Key!))
            {
                standard.Add(field.Key!, Item(item, field, i));
                notes = field.Key == ListBuilder.NotesField ? field : notes;
            }
            else
            {
                fields.Add(Item(item, field, i));
            }
        }
        return new EntryDetails
        {
            Entry = item,
            Notes = ListBuilder.Open(notes?.Value),
            HidesNotes = notes?.Value is { IsProtected: true },
            PasswordField = standard.GetValueOrDefault(ListBuilder.PasswordField),
            UserNameField = standard.GetValueOrDefault(ListBuilder.UserNameField),
            AddressField = standard.GetValueOrDefault(ListBuilder.AddressField),
            NotesField = standard.GetValueOrDefault(ListBuilder.NotesField),
            Fields = fields,
            Attachments =
            [
                .. entry.AttachmentList.Select(attachment => new AttachmentItem
                {
                    Name = attachment.Name ?? "",
                    Size = attachment.Content?.Length,
                }),
            ],
        };
    }

    private static FieldItem Item(EntryItem entry, KdbxField field, int index) =>
        new()
        {
            Entry = entry.Index,
            Index = index,
            Name = field.Key ?? "",
            IsProtected = field.Value?.IsProtected == true,
        };
}

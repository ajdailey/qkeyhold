using QKeyhold.Core.Security;

namespace QKeyhold.Core.Databases;

/// <summary>
/// The groups and entries of an open database at one <see cref="IOpenDatabase.Revision"/>, to browse them.
/// It holds no password, no value of a protected field but the title, and no copy of a title, user name, address or
/// note. Nothing changes it, and any thread may read it.
/// </summary>
public abstract class DatabaseList
{
    /// <summary>The revision of the database it shows.</summary>
    public abstract long Revision { get; }

    /// <summary>
    /// Each group before those in it, the root group first. An index in here is the place in this list.
    /// </summary>
    public abstract IReadOnlyList<GroupItem> Groups { get; }

    /// <summary>
    /// The entries in the order of the groups, so those of a group and of everything in it are neighbors.
    /// </summary>
    public abstract IReadOnlyList<EntryItem> Entries { get; }

    /// <summary>The recycle bin, or null.</summary>
    public abstract GroupItem? Bin { get; }

    /// <summary>
    /// Whether a group lists an entry: its own and those of its subgroups. What is in the recycle bin is
    /// listed by the bin and the groups in it only.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="entry">The index of the entry.</param>
    public bool Lists(GroupItem group, int entry) =>
        entry >= group.FirstEntry
        && entry < group.EndEntry
        && (
            Bin is not { } bin
            || entry < bin.FirstEntry
            || entry >= bin.EndEntry
            || group.Index >= bin.Index
        );

    /// <summary>Reads what the list leaves out of an entry. No value is among it.</summary>
    /// <param name="entry">An entry of this list.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>Null while an edit runs and after one: list the database again.</returns>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    public abstract EntryDetails? Describe(EntryItem entry, CancellationToken cancel);

    /// <summary>Reads the value of a password or another field for one action.</summary>
    /// <param name="field">A field of this list.</param>
    /// <returns>
    /// The receiver disposes it. Null while an edit runs and after one: list the database again.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    public abstract SecretText? ReadField(FieldItem field);
}

/// <summary>A group in a <see cref="DatabaseList"/>.</summary>
public sealed class GroupItem
{
    /// <summary>Its place in the list.</summary>
    public required int Index { get; init; }

    /// <summary>Its UUID, or null when the file has none. A damaged file can use one twice.</summary>
    public Guid? Id { get; init; }

    /// <summary>The place of the group it is in, or -1 for the root group.</summary>
    public required int Parent { get; init; }

    /// <summary>The number of groups it is in.</summary>
    public required int Level { get; init; }

    /// <summary>The place behind the last group in it.</summary>
    public required int End { get; init; }

    /// <summary>The place of its first entry, or of the first one that follows.</summary>
    public required int FirstEntry { get; init; }

    /// <summary>The place behind the last entry of it and of everything in it, the bin included.</summary>
    public required int EndEntry { get; init; }

    /// <summary>The number of entries it lists, see <see cref="DatabaseList.Lists"/>.</summary>
    public required int Count { get; init; }

    /// <summary>The name, untrusted and private.</summary>
    public required string Name { get; init; }

    /// <summary>The number of its standard icon, unchecked, or null.</summary>
    public int? Icon { get; init; }

    /// <summary>Its own icon, which counts before <see cref="Icon"/>, or null.</summary>
    public Guid? OwnIcon { get; init; }

    /// <summary>When it expires, in UTC, or null for never.</summary>
    public DateTime? Expiry { get; init; }

    /// <summary>Whether it is the recycle bin.</summary>
    public bool IsBin { get; init; }

    /// <summary>Whether the file asks to show it open.</summary>
    public bool IsExpanded { get; init; }

    /// <summary>Never the name.</summary>
    public override string ToString() => "(group)";
}

/// <summary>An entry in a <see cref="DatabaseList"/>.</summary>
public sealed class EntryItem
{
    /// <summary>Its place in the list.</summary>
    public required int Index { get; init; }

    /// <summary>Its UUID, or null when the file has none. A damaged file can use one twice.</summary>
    public Guid? Id { get; init; }

    /// <summary>The place of its group.</summary>
    public required int Group { get; init; }

    /// <summary>The title, untrusted, or null. It is there also when the file marks it as protected.</summary>
    public IPrivateText? Title { get; init; }

    /// <summary>The user name, untrusted, or null.</summary>
    public IPrivateText? UserName { get; init; }

    /// <summary>The address, untrusted, or null.</summary>
    public IPrivateText? Address { get; init; }

    /// <summary>Which of the two before are null because the file asks to hide them.</summary>
    public HiddenParts Hidden { get; init; }

    /// <summary>When it changed last, in UTC, or null.</summary>
    public DateTime? Changed { get; init; }

    /// <summary>When it expires, in UTC, or null for never.</summary>
    public DateTime? Expiry { get; init; }

    /// <summary>The tags as written, separated by semicolon or comma, or null.</summary>
    public string? Tags { get; init; }

    /// <summary>The number of its standard icon, unchecked, or null.</summary>
    public int? Icon { get; init; }

    /// <summary>Its own icon, which counts before <see cref="Icon"/>, or null.</summary>
    public Guid? OwnIcon { get; init; }

    /// <summary>The number of attachments.</summary>
    public int Attachments { get; init; }

    /// <summary>Never the tags.</summary>
    public override string ToString() => "(entry)";
}

/// <summary>Fields of an entry in the list that the file marks as protected. A title is shown all the same.</summary>
[Flags]
public enum HiddenParts
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>The user name.</summary>
    UserName = 1,

    /// <summary>The address.</summary>
    Address = 2,
}

/// <summary>What <see cref="DatabaseList.Describe"/> tells of an entry.</summary>
public sealed class EntryDetails
{
    /// <summary>The entry.</summary>
    public required EntryItem Entry { get; init; }

    /// <summary>The notes, untrusted, or null.</summary>
    public IPrivateText? Notes { get; init; }

    /// <summary>Whether the notes are null because the file asks to hide them.</summary>
    public bool HidesNotes { get; init; }

    /// <summary>The field with the password, or null when the entry has none.</summary>
    public FieldItem? PasswordField { get; init; }

    /// <summary>The field with the user name, or null when the entry has none.</summary>
    public FieldItem? UserNameField { get; init; }

    /// <summary>The field with the address, or null when the entry has none.</summary>
    public FieldItem? AddressField { get; init; }

    /// <summary>The field with the notes, or null when the entry has none.</summary>
    public FieldItem? NotesField { get; init; }

    /// <summary>The fields besides the standard ones, in the order of the file.</summary>
    public required IReadOnlyList<FieldItem> Fields { get; init; }

    /// <summary>The attachments in the order of the file.</summary>
    public required IReadOnlyList<AttachmentItem> Attachments { get; init; }

    /// <summary>Never the names.</summary>
    public override string ToString() => "(entry)";
}

/// <summary>A field of an entry, without its value.</summary>
public sealed class FieldItem
{
    /// <summary>The place of the entry in the list.</summary>
    public required int Entry { get; init; }

    /// <summary>The place among all fields of the entry.</summary>
    public required int Index { get; init; }

    /// <summary>The name, untrusted and private.</summary>
    public required string Name { get; init; }

    /// <summary>Whether the file asks to hide the value.</summary>
    public required bool IsProtected { get; init; }

    /// <summary>Never the name.</summary>
    public override string ToString() => "(field)";
}

/// <summary>An attachment of an entry, without its content.</summary>
public sealed class AttachmentItem
{
    /// <summary>The file name, untrusted and private.</summary>
    public required string Name { get; init; }

    /// <summary>The number of bytes, or null when the content is missing.</summary>
    public required long? Size { get; init; }

    /// <summary>Never the name.</summary>
    public override string ToString() => "(attachment)";
}

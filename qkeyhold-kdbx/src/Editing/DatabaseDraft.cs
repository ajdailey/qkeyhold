using QKeyhold.Core.Security;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>
/// The new shared data of a database while <see cref="KdbxEditor.Change(Action{DatabaseDraft})"/> runs.
/// The database changes after the function has returned, and stays as it was when it throws.
/// </summary>
public sealed class DatabaseDraft : Draft
{
    private readonly KdbxMeta _meta;
    private readonly List<Guid> _removed = [];

    internal DatabaseDraft(KdbxDatabase database, KdbxMeta meta, DateTime now)
        : base(database, now) => _meta = meta;

    /// <summary>The name of the database.</summary>
    public string? Name
    {
        get => Meta.DatabaseName;
        set => Meta.DatabaseName = Text(value, Meta.DatabaseName);
    }

    /// <summary>The description of the database.</summary>
    public string? Description
    {
        get => Meta.DatabaseDescription;
        set => Meta.DatabaseDescription = Text(value, Meta.DatabaseDescription);
    }

    /// <summary>The icons that were removed.</summary>
    internal IReadOnlyList<Guid> Removed => _removed;

    private protected override KdbxList<KdbxCustomData>? CustomData
    {
        get => Meta.CustomData;
        set => Meta.CustomData = value;
    }

    private KdbxMeta Meta => Open(_meta);

    /// <summary>Adds a custom icon behind the others.</summary>
    /// <param name="image">
    /// The file of the image, PNG for the other programs; the caller keeps and disposes it.
    /// </param>
    /// <param name="name">The name, or null. Any needs KDBX 4.1.</param>
    /// <returns>Its identity, for the draft of an entry or a group in a later edit.</returns>
    public Guid AddIcon(SecretBytes image, string? name = null)
    {
        if (image.Length == 0)
        {
            throw new EditException(EditError.InvalidValue);
        }
        if (Meta.CustomIcons is null)
        {
            Meta.CustomIcons = new KdbxList<KdbxIcon>();
            Database.Pool.Budget.Retain(ModelSize.Of(Meta.CustomIcons));
        }
        using var bytes = new SecretBuffer();
        image.Span.CopyTo(bytes.GetSpan(image.Length));
        bytes.Advance(image.Length);
        var icon = new KdbxIcon
        {
            Id = DatabaseFactory.NewId(),
            Data = Database.Pool.Take(bytes, isProtected: false),
            Name = Text(name, null),
            LastModificationTime = Time(null),
        };
        Database.Pool.Budget.Retain(ModelSize.Of(icon));
        Database.Pool.Budget.CheckObjects(Meta.CustomIcons.ItemList.Count + 1);
        Meta.CustomIcons.ItemList.Add(icon);
        IsChanged = true;
        return icon.Id.Value;
    }

    /// <summary>Gives a custom icon another name.</summary>
    /// <param name="id">The icon.</param>
    /// <param name="name">The name, or null. Any needs KDBX 4.1.</param>
    public void RenameIcon(Guid id, string? name)
    {
        var icon = Icon(id);
        if (icon.Name != name)
        {
            icon.Name = Text(name, icon.Name);
            icon.LastModificationTime = Time(icon.LastModificationTime);
        }
    }

    /// <summary>
    /// Removes a custom icon for good. Entries, their versions and groups that have it show their
    /// standard icon.
    /// </summary>
    /// <param name="id">The icon.</param>
    public void RemoveIcon(Guid id)
    {
        var icon = Icon(id);
        Meta.CustomIcons!.ItemList.Remove(icon);
        _removed.Add(id);
        IsChanged = true;
    }

    /// <summary>Gives new shared data the times of the old, or of now for a text that is another one.</summary>
    internal static void Date(KdbxMeta meta, KdbxMeta changed, DateTime now)
    {
        changed.DatabaseNameChanged =
            meta.DatabaseName == changed.DatabaseName ? meta.DatabaseNameChanged : now;
        changed.DatabaseDescriptionChanged =
            meta.DatabaseDescription == changed.DatabaseDescription
                ? meta.DatabaseDescriptionChanged
                : now;
    }

    /// <summary>Puts new shared data in place of the old.</summary>
    internal static void Replace(KdbxMeta meta, KdbxMeta changed)
    {
        meta.DatabaseName = changed.DatabaseName;
        meta.DatabaseNameChanged = changed.DatabaseNameChanged;
        meta.DatabaseDescription = changed.DatabaseDescription;
        meta.DatabaseDescriptionChanged = changed.DatabaseDescriptionChanged;
        meta.CustomData = changed.CustomData;
        meta.CustomIcons = changed.CustomIcons;
    }

    private KdbxIcon Icon(Guid id) => Find(Meta.CustomIcons?.ItemList ?? [], each => each.Id == id);
}

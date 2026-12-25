using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>
/// The new properties of a group while <see cref="KdbxEditor.Change(KdbxGroup, Action{GroupDraft})"/>
/// runs. The group changes after the function has returned, and stays as it was when it throws.
/// </summary>
public sealed class GroupDraft : ItemDraft
{
    private readonly KdbxGroup _group;

    internal GroupDraft(KdbxDatabase database, KdbxGroup group, DateTime now)
        : base(database, now) => _group = group;

    /// <summary>The name.</summary>
    public string? Name
    {
        get => Group.Name;
        set => Group.Name = Text(value, Group.Name);
    }

    /// <summary>The notes.</summary>
    public string? Notes
    {
        get => Group.Notes;
        set => Group.Notes = Text(value, Group.Notes);
    }

    /// <summary>The number of a standard icon.</summary>
    public int? Icon
    {
        get => Group.Icon;
        set => Group.Icon = IconNumber(value, Group.Icon);
    }

    /// <summary>A custom icon of the database, or null.</summary>
    public Guid? CustomIcon
    {
        get => Group.CustomIcon;
        set => Group.CustomIcon = IconId(value, Group.CustomIcon);
    }

    /// <summary>The tags, separated by semicolons. Any needs KDBX 4.1.</summary>
    public string? Tags
    {
        get => Group.Tags;
        set => Group.Tags = Text(value, Group.Tags);
    }

    /// <summary>Whether the tree shows the group open.</summary>
    public bool? IsExpanded
    {
        get => Group.IsExpanded;
        set => Group.IsExpanded = Other(value, Group.IsExpanded);
    }

    /// <summary>The auto-type sequence of entries without their own.</summary>
    public string? DefaultAutoTypeSequence
    {
        get => Group.DefaultAutoTypeSequence;
        set => Group.DefaultAutoTypeSequence = Text(value, Group.DefaultAutoTypeSequence);
    }

    /// <summary>Whether auto-type is on.</summary>
    public KdbxInherited? EnableAutoType
    {
        get => Group.EnableAutoType;
        set => Group.EnableAutoType = Choice(value, Group.EnableAutoType);
    }

    /// <summary>Whether a search looks here.</summary>
    public KdbxInherited? EnableSearching
    {
        get => Group.EnableSearching;
        set => Group.EnableSearching = Choice(value, Group.EnableSearching);
    }

    private protected override KdbxTimes Times => Group.Times ??= new KdbxTimes();

    private protected override KdbxList<KdbxCustomData>? CustomData
    {
        get => Group.CustomData;
        set => Group.CustomData = value;
    }

    private KdbxGroup Group => Open(_group);

    /// <summary>Checks that a choice is one of the format and notes whether it is another one.</summary>
    private KdbxInherited? Choice(KdbxInherited? value, KdbxInherited? old) =>
        value is { } choice && !Enum.IsDefined(choice)
            ? throw new EditException(EditError.InvalidValue)
            : Other(value, old);
}

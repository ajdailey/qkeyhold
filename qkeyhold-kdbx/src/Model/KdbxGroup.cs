namespace QKeyhold.Kdbx.Model;

/// <summary>A group. A property is null when the file does not have it.</summary>
public sealed class KdbxGroup : KdbxNode
{
    /// <summary>The identity of the group.</summary>
    public Guid? Id { get; set; }

    /// <summary>The name.</summary>
    public string? Name { get; set; }

    /// <summary>The notes.</summary>
    public string? Notes { get; set; }

    /// <summary>The number of a standard icon.</summary>
    public int? Icon { get; set; }

    /// <summary>A custom icon, which counts before <see cref="Icon"/>.</summary>
    public Guid? CustomIcon { get; set; }

    /// <summary>The times.</summary>
    public KdbxTimes? Times { get; set; }

    /// <summary>Whether the tree shows the group open.</summary>
    public bool? IsExpanded { get; set; }

    /// <summary>The auto-type sequence of entries without their own.</summary>
    public string? DefaultAutoTypeSequence { get; set; }

    /// <summary>Whether auto-type is on.</summary>
    public KdbxInherited? EnableAutoType { get; set; }

    /// <summary>Whether a search looks here.</summary>
    public KdbxInherited? EnableSearching { get; set; }

    /// <summary>The entry at the top of the view.</summary>
    public Guid? LastTopVisibleEntry { get; set; }

    /// <summary>The group this one was in before.</summary>
    public Guid? PreviousParentGroup { get; set; }

    /// <summary>The tags as written: KeePass separates them by semicolon, KeePassXC by comma.</summary>
    public string? Tags { get; set; }

    /// <summary>Data of other programs.</summary>
    public KdbxList<KdbxCustomData>? CustomData { get; set; }

    /// <summary>The entries in the order of the file.</summary>
    public IList<KdbxEntry> Entries { get; } = [];

    /// <summary>The groups in the order of the file.</summary>
    public IList<KdbxGroup> Groups { get; } = [];
}

/// <summary>A setting a group can leave to its parent.</summary>
public enum KdbxInherited
{
    /// <summary>As the parent.</summary>
    Inherit,

    /// <summary>On.</summary>
    Yes,

    /// <summary>Off.</summary>
    No,
}

/// <summary>The times of a group or an entry, in UTC.</summary>
public sealed class KdbxTimes : KdbxNode
{
    /// <summary>When it was created.</summary>
    public DateTime? Created { get; set; }

    /// <summary>When it changed last.</summary>
    public DateTime? Modified { get; set; }

    /// <summary>When it was used last.</summary>
    public DateTime? Accessed { get; set; }

    /// <summary>When it expires, if <see cref="Expires"/> is true.</summary>
    public DateTime? Expiry { get; set; }

    /// <summary>Whether it expires.</summary>
    public bool? Expires { get; set; }

    /// <summary>How often it was used.</summary>
    public ulong? UsageCount { get; set; }

    /// <summary>When it was moved.</summary>
    public DateTime? LocationChanged { get; set; }
}

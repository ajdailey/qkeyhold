namespace QKeyhold.Kdbx.Model;

/// <summary>A group. A property is null when the file does not have it.</summary>
public sealed class KdbxGroup : KdbxNode
{
    /// <summary>The identity of the group.</summary>
    public Guid? Id { get; internal set; }

    /// <summary>The name.</summary>
    public string? Name { get; internal set; }

    /// <summary>The notes.</summary>
    public string? Notes { get; internal set; }

    /// <summary>The number of a standard icon.</summary>
    public int? Icon { get; internal set; }

    /// <summary>A custom icon, which counts before <see cref="Icon"/>.</summary>
    public Guid? CustomIcon { get; internal set; }

    /// <summary>The times.</summary>
    public KdbxTimes? Times { get; internal set; }

    /// <summary>Whether the tree shows the group open.</summary>
    public bool? IsExpanded { get; internal set; }

    /// <summary>The auto-type sequence of entries without their own.</summary>
    public string? DefaultAutoTypeSequence { get; internal set; }

    /// <summary>Whether auto-type is on.</summary>
    public KdbxInherited? EnableAutoType { get; internal set; }

    /// <summary>Whether a search looks here.</summary>
    public KdbxInherited? EnableSearching { get; internal set; }

    /// <summary>The entry at the top of the view.</summary>
    public Guid? LastTopVisibleEntry { get; internal set; }

    /// <summary>The group this one was in before.</summary>
    public Guid? PreviousParentGroup { get; internal set; }

    /// <summary>The tags as written: KeePass separates them by semicolon, KeePassXC by comma.</summary>
    public string? Tags { get; internal set; }

    /// <summary>Data of other programs.</summary>
    public KdbxList<KdbxCustomData>? CustomData { get; internal set; }

    /// <summary>The entries in the order of the file.</summary>
    public IReadOnlyList<KdbxEntry> Entries => EntryList;

    internal List<KdbxEntry> EntryList { get; } = [];

    /// <summary>The groups in the order of the file.</summary>
    public IReadOnlyList<KdbxGroup> Groups => GroupList;

    internal List<KdbxGroup> GroupList { get; } = [];

    /// <summary>
    /// Every entry in this group and below it with all its versions. Whatever has to see all content of a
    /// database goes through here.
    /// </summary>
    internal IEnumerable<KdbxEntry> AllVersions() =>
        WithGroups().SelectMany(group => group.EntryList).SelectMany(entry => entry.WithVersions());

    /// <summary>This group and every group below it, each before its own.</summary>
    internal IEnumerable<KdbxGroup> WithGroups()
    {
        // Not recursive: a chain of iterators would pass each group on once for each level.
        var open = new Stack<KdbxGroup>([this]);
        while (open.TryPop(out var group))
        {
            yield return group;
            for (var i = group.GroupList.Count - 1; i >= 0; i--)
            {
                open.Push(group.GroupList[i]);
            }
        }
    }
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
    public DateTime? Created { get; internal set; }

    /// <summary>When it changed last.</summary>
    public DateTime? Modified { get; internal set; }

    /// <summary>When it was used last.</summary>
    public DateTime? Accessed { get; internal set; }

    /// <summary>When it expires, if <see cref="Expires"/> is true.</summary>
    public DateTime? Expiry { get; internal set; }

    /// <summary>Whether it expires.</summary>
    public bool? Expires { get; internal set; }

    /// <summary>How often it was used.</summary>
    public ulong? UsageCount { get; internal set; }

    /// <summary>When it was moved.</summary>
    public DateTime? LocationChanged { get; internal set; }
}

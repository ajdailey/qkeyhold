namespace QKeyhold.Kdbx.Model;

/// <summary>
/// The settings and shared data of a database. A property is null when the file does not have it.
/// </summary>
public sealed class KdbxMeta : KdbxNode
{
    /// <summary>The program that wrote the file.</summary>
    public string? Generator { get; set; }

    /// <summary>When a setting changed last.</summary>
    public DateTime? SettingsChanged { get; set; }

    /// <summary>The name of the database.</summary>
    public string? DatabaseName { get; set; }

    /// <summary>When the name changed.</summary>
    public DateTime? DatabaseNameChanged { get; set; }

    /// <summary>The description of the database.</summary>
    public string? DatabaseDescription { get; set; }

    /// <summary>When the description changed.</summary>
    public DateTime? DatabaseDescriptionChanged { get; set; }

    /// <summary>The user name of new entries.</summary>
    public string? DefaultUserName { get; set; }

    /// <summary>When that user name changed.</summary>
    public DateTime? DefaultUserNameChanged { get; set; }

    /// <summary>The days after which maintenance deletes history.</summary>
    public uint? MaintenanceHistoryDays { get; set; }

    /// <summary>The color of the database as <c>#RRGGBB</c>, or empty.</summary>
    public string? Color { get; set; }

    /// <summary>When the master key changed.</summary>
    public DateTime? MasterKeyChanged { get; set; }

    /// <summary>The days until a new master key is recommended; -1 is never.</summary>
    public long? MasterKeyChangeRec { get; set; }

    /// <summary>The days until a new master key is enforced; -1 is never.</summary>
    public long? MasterKeyChangeForce { get; set; }

    /// <summary>Whether a new master key is enforced at the next opening.</summary>
    public bool? MasterKeyChangeForceOnce { get; set; }

    /// <summary>Which standard fields are protected.</summary>
    public KdbxMemoryProtection? MemoryProtection { get; set; }

    /// <summary>The custom icons.</summary>
    public KdbxList<KdbxIcon>? CustomIcons { get; set; }

    /// <summary>Whether deleted entries go to the recycle bin.</summary>
    public bool? RecycleBinEnabled { get; set; }

    /// <summary>The group that is the recycle bin; zeros when there is none.</summary>
    public Guid? RecycleBin { get; set; }

    /// <summary>When the recycle bin changed.</summary>
    public DateTime? RecycleBinChanged { get; set; }

    /// <summary>The group with templates; zeros when there is none.</summary>
    public Guid? EntryTemplatesGroup { get; set; }

    /// <summary>When that group changed.</summary>
    public DateTime? EntryTemplatesGroupChanged { get; set; }

    /// <summary>The most history entries of an entry; -1 is no limit.</summary>
    public int? HistoryMaxItems { get; set; }

    /// <summary>The most bytes of the history of an entry; -1 is no limit.</summary>
    public long? HistoryMaxSize { get; set; }

    /// <summary>The group selected last.</summary>
    public Guid? LastSelectedGroup { get; set; }

    /// <summary>The group at the top of the view.</summary>
    public Guid? LastTopVisibleGroup { get; set; }

    /// <summary>Data of other programs.</summary>
    public KdbxList<KdbxCustomData>? CustomData { get; set; }
}

/// <summary>Which standard fields new entries protect.</summary>
public sealed class KdbxMemoryProtection : KdbxNode
{
    /// <summary>Whether titles are protected.</summary>
    public bool? Title { get; set; }

    /// <summary>Whether user names are protected.</summary>
    public bool? UserName { get; set; }

    /// <summary>Whether passwords are protected.</summary>
    public bool? Password { get; set; }

    /// <summary>Whether URLs are protected.</summary>
    public bool? Url { get; set; }

    /// <summary>Whether notes are protected.</summary>
    public bool? Notes { get; set; }
}

/// <summary>An icon stored in the database.</summary>
public sealed class KdbxIcon : KdbxNode
{
    /// <summary>The identity of the icon.</summary>
    public Guid? Id { get; set; }

    /// <summary>The image file, unchecked: a decoder needs limits of its own.</summary>
    public SecretValue? Data { get; set; }

    /// <summary>The name.</summary>
    public string? Name { get; set; }

    /// <summary>When the icon changed.</summary>
    public DateTime? LastModificationTime { get; set; }
}

/// <summary>An item of data that another program stored.</summary>
public sealed class KdbxCustomData : KdbxNode
{
    /// <summary>The name.</summary>
    public string? Key { get; set; }

    /// <summary>The value. It can be a secret of the other program, so it is kept like one.</summary>
    public SecretValue? Value { get; set; }

    /// <summary>When the item changed.</summary>
    public DateTime? LastModificationTime { get; set; }
}

/// <summary>A deleted group, entry or icon, for a merge.</summary>
public sealed class KdbxDeletedObject : KdbxNode
{
    /// <summary>The identity of what was deleted.</summary>
    public Guid? Id { get; set; }

    /// <summary>When it was deleted.</summary>
    public DateTime? DeletionTime { get; set; }
}

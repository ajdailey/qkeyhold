namespace QKeyhold.Core.Databases;

/// <summary>What a <see cref="MergeSetting"/> is about.</summary>
public enum MergeSettingKind
{
    /// <summary>The name of the database.</summary>
    Name,

    /// <summary>Its description.</summary>
    Description,

    /// <summary>The user name of new entries.</summary>
    DefaultUserName,

    /// <summary>The color of the database.</summary>
    Color,

    /// <summary>How many versions the history of an entry keeps, and how large it may be.</summary>
    HistoryLimits,

    /// <summary>After how many days maintenance deletes history.</summary>
    MaintenanceDays,

    /// <summary>When a new master key is recommended or enforced.</summary>
    KeyChangeAdvice,

    /// <summary>Which standard fields new entries protect.</summary>
    MemoryProtection,

    /// <summary>Whether there is a recycle bin, and which group it is.</summary>
    RecycleBin,

    /// <summary>Which group has the templates.</summary>
    TemplatesGroup,

    /// <summary>A custom icon.</summary>
    CustomIcon,

    /// <summary>An item that another program stored with the database.</summary>
    CustomData,

    /// <summary>Data that another program stored outside of the encryption.</summary>
    PublicData,

    /// <summary>
    /// The notes of what was deleted, for things that neither version has any more. A later merge needs them.
    /// </summary>
    DeletionNotes,

    /// <summary>
    /// Cipher, compression or key derivation. The result has those of the version whose key it has, which the
    /// user chooses with the merge: <see cref="MergeSetting.Source"/> is that of the open database.
    /// </summary>
    Encryption,

    /// <summary>Something this program does not know.</summary>
    UnknownContent,
}

/// <summary>Something of the database itself that is not the same in both versions.</summary>
/// <remarks>Its texts are private and untrusted: clean them with <c>HostText</c> to show them.</remarks>
public sealed class MergeSetting
{
    /// <summary>What it is about.</summary>
    public required MergeSettingKind Kind { get; init; }

    /// <summary>The version whose value the result has.</summary>
    public required MergeSide Source { get; init; }

    /// <summary>Whether the open database changes, or a value of the other version is gone for good.</summary>
    public required bool ChangesDatabase { get; init; }

    /// <summary>Whether the other value is gone after the merge.</summary>
    public required bool IsLost { get; init; }

    /// <summary>Whether the result has the thing no more, as with an icon that one version deleted.</summary>
    public bool IsDeleted { get; init; }

    /// <summary>The name of an icon or an item of data, or null.</summary>
    public string? ItemName { get; init; }

    /// <summary>
    /// The value in the open database for a name, a description, a user name or a color, and the name of the
    /// group for the recycle bin and the templates, else null.
    /// </summary>
    public string? OpenValue { get; init; }

    /// <summary>The same for the other version.</summary>
    public string? OtherValue { get; init; }

    /// <summary>The same for the result.</summary>
    public string? NewValue { get; init; }

    /// <summary>Both values and that of the result for the limits of the history, else null.</summary>
    public (HistoryLimits Open, HistoryLimits Other, HistoryLimits New)? Limits { get; init; }

    /// <summary>What both headers say when the encryption differs, else null.</summary>
    public (DatabaseHeader Open, DatabaseHeader Other)? Headers { get; init; }

    /// <summary>Never a value.</summary>
    public override string ToString() => $"({Kind})";
}

/// <summary>How much history an entry keeps.</summary>
/// <param name="Versions">The most versions; null for no limit.</param>
/// <param name="Bytes">The most bytes of them; null for no limit.</param>
public sealed record HistoryLimits(int? Versions, long? Bytes);

using QKeyhold.Core.Security;

namespace QKeyhold.Core.Databases;

/// <summary>One of the two versions of a merge.</summary>
public enum MergeSide
{
    /// <summary>The open database.</summary>
    Open,

    /// <summary>The other version.</summary>
    Other,
}

/// <summary>What differs between the two versions of a group or an entry.</summary>
public enum MergeKind
{
    /// <summary>Only one version has it, and the result does.</summary>
    Added,

    /// <summary>Its content differs.</summary>
    Changed,

    /// <summary>It is in another group.</summary>
    Moved,

    /// <summary>
    /// It is in the same group in both, and was moved there at another time or from another group. The result has
    /// the later move, which later merges need. The user has nothing to decide about it.
    /// </summary>
    MovedAgain,

    /// <summary>One version has it, and it is not in the result.</summary>
    Deleted,

    /// <summary>The groups and entries in it have another order. That of the open database stays.</summary>
    Reordered,
}

/// <summary>What happens to the content that the result does not show.</summary>
public enum MergeLoser
{
    /// <summary>There is none.</summary>
    None,

    /// <summary>It was in the history before: the version that wins was made from it.</summary>
    InHistory,

    /// <summary>It goes into the history: both versions were changed.</summary>
    ToHistory,

    /// <summary>
    /// It is gone, or a part of it that no history holds: a group has none, and that of an entry can be off.
    /// </summary>
    Lost,
}

/// <summary>The parts of a group or an entry that differ.</summary>
[Flags]
public enum MergeParts
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>The title of an entry or the name of a group.</summary>
    Title = 1,

    /// <summary>The user name.</summary>
    UserName = 1 << 1,

    /// <summary>The password.</summary>
    Password = 1 << 2,

    /// <summary>The URL.</summary>
    Url = 1 << 3,

    /// <summary>The notes.</summary>
    Notes = 1 << 4,

    /// <summary>Fields with other names.</summary>
    OtherFields = 1 << 5,

    /// <summary>The attachments.</summary>
    Attachments = 1 << 6,

    /// <summary>The icon or the colors.</summary>
    Appearance = 1 << 7,

    /// <summary>The tags.</summary>
    Tags = 1 << 8,

    /// <summary>Whether and when it expires.</summary>
    Expiry = 1 << 9,

    /// <summary>The auto-type settings, or whether a search looks in a group.</summary>
    Behavior = 1 << 10,

    /// <summary>The data of other programs, and what this program does not know.</summary>
    OtherData = 1 << 11,

    /// <summary>The earlier versions.</summary>
    History = 1 << 12,

    /// <summary>Only the time of the change: both have the same content.</summary>
    Time = 1 << 13,

    /// <summary>
    /// Which fields are marked as protected. With the same content a mark that one version has stays;
    /// otherwise the marks are those of the version that wins.
    /// </summary>
    Protection = 1 << 14,
}

/// <summary>
/// A group or an entry that is not the same in both versions. One that was changed and moved has two items.
/// </summary>
/// <remarks>
/// Titles and names of groups are private and untrusted: clean them with <c>HostText</c> to show them, or one
/// can look like another line of the list.
/// </remarks>
/// <param name="readTitle">Reads the title of one version, or gives null.</param>
/// <param name="findPlace">Gives the groups around it in one version, or in the result for null.</param>
public sealed class MergeItem(
    Func<MergeSide, SecretText?> readTitle,
    Func<MergeSide?, IReadOnlyList<string>?> findPlace
)
{
    /// <summary>What differs.</summary>
    public required MergeKind Kind { get; init; }

    /// <summary>Whether it is a group.</summary>
    public required bool IsGroup { get; init; }

    /// <summary>Its UUID, which can be that of a group and of an entry.</summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// The version whose content, place or deletion the result has; for <see cref="MergeKind.Added"/> the
    /// one that has the item.
    /// </summary>
    public required MergeSide Source { get; init; }

    /// <summary>
    /// Whether the open database changes, or a content of the other version is <see cref="MergeLoser.Lost"/>.
    /// Otherwise only the other version does not have it yet, or has <see cref="DroppedVersions"/> alone.
    /// </summary>
    public required bool ChangesDatabase { get; init; }

    /// <summary>What differs in it, for <see cref="MergeKind.Changed"/>.</summary>
    public MergeParts Parts { get; init; }

    /// <summary>What becomes of the other content, for <see cref="MergeKind.Changed"/>.</summary>
    public MergeLoser Loser { get; init; }

    /// <summary>
    /// How many versions one of the two has and the result does not, because of the limits of the history. One
    /// that is <see cref="MergeLoser.Lost"/> by them is included. So are those that the version which wins had
    /// dropped before with an edit: the files do not tell them from ones it never had.
    /// </summary>
    public int DroppedVersions { get; init; }

    /// <summary>
    /// When the item changed, moved or was deleted in the open database, in UTC, or null when that is not
    /// known.
    /// </summary>
    public DateTime? OpenTime { get; init; }

    /// <summary>The same for the other version.</summary>
    public DateTime? OtherTime { get; init; }

    /// <summary>
    /// The names of the groups it is in in the open database, from the root on, or null when it is not there.
    /// </summary>
    public IReadOnlyList<string>? OpenPlace => findPlace(MergeSide.Open);

    /// <summary>The same for the other version.</summary>
    public IReadOnlyList<string>? OtherPlace => findPlace(MergeSide.Other);

    /// <summary>The same for the result, or null when it is deleted.</summary>
    public IReadOnlyList<string>? NewPlace => findPlace(null);

    /// <summary>
    /// Copies the title of an entry or the name of a group in one version. The caller disposes it.
    /// </summary>
    /// <param name="side">The version.</param>
    /// <returns>Null when that version does not have the item or its title, or the title is protected.</returns>
    /// <exception cref="ObjectDisposedException">The database of that version was disposed.</exception>
    public SecretText? ReadTitle(MergeSide side) => readTitle(side);

    /// <summary>Never a name.</summary>
    public override string ToString() => $"({Kind})";
}

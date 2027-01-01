namespace QKeyhold.App.View;

/// <summary>
/// Rows that are made when a view asks for them. Ask for those on the screen only: each call reads the
/// database and makes new strings. After a lock there are none, and an index gives an empty row.
/// </summary>
/// <typeparam name="T">The kind of row.</typeparam>
public interface IRows<out T>
{
    /// <summary>The number of rows.</summary>
    int Count { get; }

    /// <summary>Makes a row. Call on the UI thread.</summary>
    /// <param name="index">Its place, from 0.</param>
    T this[int index] { get; }
}

/// <summary>A group in the tree. The rows are flat: a group that is closed has none for its subgroups.</summary>
/// <param name="Name">The name.</param>
/// <param name="Level">The number of groups it is in, up to some hundreds: limit the indent.</param>
/// <param name="Deepest">The highest level of all rows, by which a narrow tree shortens the indent.</param>
/// <param name="Count">The number of entries it lists.</param>
/// <param name="Icon">The number of its standard icon.</param>
/// <param name="HasGroups">Whether it has subgroups.</param>
/// <param name="IsExpanded">Whether the rows below show them.</param>
/// <param name="IsBin">Whether it is the recycle bin.</param>
/// <param name="IsExpired">Whether its time has passed.</param>
public sealed record GroupRow(
    ShownText Name,
    int Level,
    int Deepest,
    int Count,
    int Icon,
    bool HasGroups,
    bool IsExpanded,
    bool IsBin,
    bool IsExpired
)
{
    /// <summary>The row after a lock.</summary>
    public static GroupRow Empty { get; } =
        new(ShownText.Empty, 0, 0, 0, StandardIcon.Folder, false, false, false, false);

    /// <summary>Never the name.</summary>
    public override string ToString() => "(group)";
}

/// <summary>An entry in the table.</summary>
/// <param name="Title">The title.</param>
/// <param name="UserName">The user name.</param>
/// <param name="Address">The computer of the address for a web page, else the address.</param>
/// <param name="Changed">The day of the last change, or empty.</param>
/// <param name="Icon">The number of its standard icon.</param>
/// <param name="IsExpired">Whether its time has passed.</param>
public sealed record EntryRow(
    ShownText Title,
    ShownText UserName,
    ShownText Address,
    string Changed,
    int Icon,
    bool IsExpired
)
{
    /// <summary>The row after a lock.</summary>
    public static EntryRow Empty { get; } =
        new(ShownText.Empty, ShownText.Empty, ShownText.Empty, "", StandardIcon.Key, false);

    /// <summary>Never the texts.</summary>
    public override string ToString() => "(entry)";
}

/// <summary>The numbers of the standard icons, which KeePass gave them.</summary>
public static class StandardIcon
{
    /// <summary>The icon of an entry without one.</summary>
    public const int Key = 0;

    /// <summary>The icon of a group without one.</summary>
    public const int Folder = 48;

    /// <summary>The number of icons.</summary>
    public const int Count = 69;

    /// <summary>Returns a number that has an icon; a file can hold any.</summary>
    /// <param name="number">What the file has, or null.</param>
    /// <param name="fallback">What counts in place of another one.</param>
    public static int Choose(int? number, int fallback) =>
        number is >= 0 and < Count ? number.Value : fallback;
}

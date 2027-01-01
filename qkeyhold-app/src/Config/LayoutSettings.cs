namespace QKeyhold.App.Config;

/// <summary>Where the details of an entry are.</summary>
public enum DetailsPlace
{
    /// <summary>Right of the entries.</summary>
    Right,

    /// <summary>Below the entries.</summary>
    Below,
}

/// <summary>
/// The layout of an open database, in units of the toolkit. The table gives the title what the other
/// columns leave.
/// </summary>
/// <param name="Details"><c>layout.details</c>: where the details are.</param>
/// <param name="GroupsWidth"><c>layout.groups-width</c>: the width of the tree.</param>
/// <param name="DetailsWidth"><c>layout.details-width</c>: the width of details on the right.</param>
/// <param name="DetailsHeight"><c>layout.details-height</c>: the height of details below.</param>
/// <param name="UserNameWidth"><c>layout.user-name-width</c>: the width of the column.</param>
/// <param name="AddressWidth"><c>layout.address-width</c>: the width of the column.</param>
/// <param name="ChangedWidth"><c>layout.changed-width</c>: the width of the column.</param>
public sealed record LayoutSettings(
    DetailsPlace Details = DetailsPlace.Right,
    int GroupsWidth = 216,
    int DetailsWidth = 344,
    int DetailsHeight = 264,
    int UserNameWidth = 116,
    int AddressWidth = 191,
    int ChangedWidth = 95
)
{
    /// <summary>The smallest size of a part.</summary>
    public const int Smallest = 40;

    /// <summary>The largest size of a part.</summary>
    public const int Largest = 4000;

    /// <summary>Returns the layout with every size between the two limits.</summary>
    public LayoutSettings Bounded() =>
        this with
        {
            GroupsWidth = Bound(GroupsWidth),
            DetailsWidth = Bound(DetailsWidth),
            DetailsHeight = Bound(DetailsHeight),
            UserNameWidth = Bound(UserNameWidth),
            AddressWidth = Bound(AddressWidth),
            ChangedWidth = Bound(ChangedWidth),
        };

    private static int Bound(int size) => Math.Clamp(size, Smallest, Largest);
}

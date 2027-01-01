using QKeyhold.App.Config;

namespace QKeyhold.Ui.Databases;

/// <summary>The widths of the columns as they show. Address and changed are 0 while they are hidden.</summary>
/// <param name="Title">What the others leave.</param>
/// <param name="UserName">The user name.</param>
/// <param name="Address">The address.</param>
/// <param name="Changed">The day of the last change.</param>
internal readonly record struct ColumnWidths(
    double Title,
    double UserName,
    double Address,
    double Changed
)
{
    /// <summary>The smallest part of the table that the title gets.</summary>
    private const double _titlePart = 0.35;

    /// <summary>Fits the widths of the settings into a table.</summary>
    /// <param name="total">The width of the table.</param>
    /// <param name="layout">The settings.</param>
    /// <param name="isNarrow">Whether address and changed are hidden.</param>
    internal static ColumnWidths Fit(double total, LayoutSettings layout, bool isNarrow)
    {
        var (user, address, changed) = (
            (double)layout.UserNameWidth,
            isNarrow ? 0.0 : layout.AddressWidth,
            isNarrow ? 0.0 : layout.ChangedWidth
        );
        var room = total * (1 - _titlePart);
        if (user + address + changed > room)
        {
            // A day that is cut says nothing, so the texts give way first.
            changed = Math.Min(changed, room);
            var part = user + address == 0 ? 0 : (room - changed) / (user + address);
            (user, address) = (user * part, address * part);
        }
        return new ColumnWidths(total - user - address - changed, user, address, changed);
    }

    /// <summary>Where a column starts.</summary>
    /// <param name="column">0 for the title to 3 for the day, and 4 for the end.</param>
    internal double Start(int column) =>
        (column > 0 ? Title : 0)
        + (column > 1 ? UserName : 0)
        + (column > 2 ? Address : 0)
        + (column > 3 ? Changed : 0);

    /// <summary>The width of a column.</summary>
    /// <param name="column">From 0 to 3.</param>
    internal double Width(int column) => Start(column + 1) - Start(column);
}

using QKeyhold.App.Config;

namespace QKeyhold.Ui.Databases;

/// <summary>The sizes of groups and details as they show. The entries get the rest.</summary>
/// <param name="Groups">The width of the groups.</param>
/// <param name="Details">The width of the details on the right, or their height below.</param>
internal readonly record struct PaneSizes(double Groups, double Details)
{
    /// <summary>Below this width, groups and details are not shown beside the form of a locked database.</summary>
    internal const double Narrow = 1000;

    /// <summary>The largest part of the window for all but the entries.</summary>
    private const double _most = 0.55;

    /// <summary>Fits the sizes of the settings into a window.</summary>
    /// <param name="width">The width of the tab.</param>
    /// <param name="height">Its height.</param>
    /// <param name="layout">The settings.</param>
    internal static PaneSizes Fit(double width, double height, LayoutSettings layout)
    {
        if (layout.Details == DetailsPlace.Below)
        {
            return new PaneSizes(
                Math.Min(layout.GroupsWidth, Math.Floor(width * _most)),
                Math.Min(layout.DetailsHeight, Math.Floor(height * _most))
            );
        }
        var both = layout.GroupsWidth + layout.DetailsWidth;
        var part = Math.Min(1, width * _most / both);
        return new PaneSizes(
            Math.Floor(layout.GroupsWidth * part),
            Math.Floor(layout.DetailsWidth * part)
        );
    }
}

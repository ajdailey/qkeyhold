using Avalonia.Media;

namespace QKeyhold.Ui.Icons;

/// <summary>Small signs of the window itself, drawn like <see cref="StandardIcons"/>.</summary>
internal static class Signs
{
    /// <summary>Closes a tab or a message.</summary>
    internal static readonly Geometry Cross = Geometry.Parse("M6 6l12 12 M18 6l-12 12");

    /// <summary>A group whose subgroups show.</summary>
    internal static readonly Geometry Open = Geometry.Parse("M6 9l6 6l6 -6");

    /// <summary>A group whose subgroups do not show.</summary>
    internal static readonly Geometry Closed = Geometry.Parse("M9 6l6 6l-6 6");

    /// <summary>A column with its first value on top.</summary>
    internal static readonly Geometry Up = Geometry.Parse("M6 15l6 -6l6 6");

    /// <summary>A locked database.</summary>
    internal static readonly Geometry Lock = Geometry.Parse(
        "M6 11h12v10h-12z M8 11v-4a4 4 0 0 1 8 0v4"
    );

    /// <summary>An attachment.</summary>
    internal static readonly Geometry Clip = Geometry.Parse(
        "M15 7l-6.5 6.5a1.5 1.5 0 0 0 3 3l6.5 -6.5a3 3 0 0 0 -6 -6l-6.5 6.5a4.5 4.5 0 0 0 9 9l6.5 -6.5"
    );

    /// <summary>A text with characters nobody can see.</summary>
    internal static readonly Geometry Hidden = Geometry.Parse(
        "M12 4l9 16h-18z M12 10v4 M12 17v.01"
    );

    /// <summary>What has expired, where the word has no room.</summary>
    internal static readonly Geometry Expired = Geometry.Parse(
        "M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0 -18 M12 7v5l3 2"
    );

    /// <summary>A search.</summary>
    internal static readonly Geometry Search = Geometry.Parse(
        "M10 4a6 6 0 1 0 0 12a6 6 0 1 0 0 -12 M14.5 14.5l5.5 5.5"
    );
}

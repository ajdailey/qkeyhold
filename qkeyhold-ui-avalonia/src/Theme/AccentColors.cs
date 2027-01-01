using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace QKeyhold.Ui.Theme;

/// <summary>
/// Makes links, and texts on the accent color of the desktop, readable: the desktop can have any color, and the
/// theme of the toolkit takes it as it is. What the theme does with it is replaced here, in one place, by the
/// names of its resources.
/// </summary>
internal static class AccentColors
{
    /// <summary>The background of a selected row of a list or tree.</summary>
    internal const string SelectedRow = "SelectedRowBrush";

    /// <summary>The accent color for a text or a line on the background of a window.</summary>
    internal const string OnWindow = "AccentTextBrush";

    /// <summary>What shows the accent color on the background of a window or a field.</summary>
    private static readonly string[] _texts =
    [
        OnWindow,
        "HyperlinkButtonForeground",
        "HyperlinkButtonForegroundPointerOver",
        "HyperlinkButtonForegroundPressed",
        "HyperlinkButtonForegroundVisited",
        "HyperlinkButtonForegroundVisitedPointerOver",
        "HyperlinkButtonForegroundVisitedPressed",
        "TextControlButtonForegroundPointerOver",
        "TextControlBorderBrushFocused",
        "TabItemHeaderSelectedPipeFill",
    ];

    /// <summary>
    /// White stays on an accent color that is nearly dark enough, as the usual blue of Windows, and the color gets
    /// a little darker.
    /// </summary>
    private const double _nearly = 4;

    /// <summary>What has the accent color as its background: text, background, and the step from the color.</summary>
    private static readonly (string Text, string Ground, int Step)[] _onAccent =
    [
        ("AccentButtonForeground", "AccentButtonBackground", 0),
        ("AccentButtonForegroundPointerOver", "AccentButtonBackgroundPointerOver", 1),
        ("AccentButtonForegroundPressed", "AccentButtonBackgroundPressed", 2),
        ("TextControlButtonForegroundPressed", "TextControlButtonBackgroundPressed", 0),
        ("CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckBackgroundFillChecked", 0),
        (
            "CheckBoxCheckGlyphForegroundCheckedPointerOver",
            "CheckBoxCheckBackgroundFillCheckedPointerOver",
            1
        ),
        (
            "CheckBoxCheckGlyphForegroundCheckedPressed",
            "CheckBoxCheckBackgroundFillCheckedPressed",
            2
        ),
    ];

    private const string _low = "SystemControlHighlightListAccentLowBrush";

    /// <summary>Backgrounds with texts that have the colors of any other text, and the brush of the theme for them.</summary>
    private static readonly (string Ground, string Brush)[] _grounds =
    [
        ("TextControlSelectionHighlightColor", "SystemControlHighlightAccentBrush"),
        ("ComboBoxItemBackgroundSelected", _low),
        (
            "ComboBoxItemBackgroundSelectedPointerOver",
            "SystemControlHighlightListAccentMediumBrush"
        ),
        ("ComboBoxItemBackgroundSelectedPressed", "SystemControlHighlightListAccentHighBrush"),
        ("ComboBoxBackgroundUnfocused", _low),
    ];

    /// <summary>Follows the accent color of the desktop from now on.</summary>
    /// <param name="application">The application, once its theme is loaded.</param>
    internal static void Follow(Application application)
    {
        if (application.PlatformSettings is { } settings)
        {
            settings.ColorValuesChanged += (_, colors) => Apply(application, colors.AccentColor1);
            Apply(application, settings.GetColorValues().AccentColor1);
        }
    }

    /// <summary>Takes an accent color into both themes.</summary>
    /// <param name="application">The application.</param>
    /// <param name="accent">The color.</param>
    internal static void Apply(Application application, Color accent)
    {
        accent = Color.FromRgb(accent.R, accent.G, accent.B);
        var theme = application.Styles.OfType<FluentTheme>().Single();
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            // Here the shades come from the same color as the texts on them.
            theme.Palettes[variant] = new ColorPaletteResources { Accent = accent };
            application.Resources.ThemeDictionaries[variant] = Create(Find<Color>, key =>
                Find<ISolidColorBrush>(key).Opacity
            );

            T Find<T>(string key) =>
                application.TryGetResource(key, variant, out var value) && value is T found
                    ? found
                    : throw new InvalidOperationException($"The theme has no {key}");
        }
    }

    private static ResourceDictionary Create(
        Func<string, Color> color,
        Func<string, double> opacity
    )
    {
        var accent = color("SystemAccentColor");
        var (window, pane) = (color("SystemRegionColor"), color("SystemChromeMediumLowColor"));
        var (high, medium) = (color("SystemBaseHighColor"), color("SystemBaseMediumColor"));
        var error = color("SystemErrorTextColor");
        var brushes = new ResourceDictionary();
        var text = Contrast.Readable(accent, window, pane);
        foreach (var key in _texts)
        {
            brushes[key] = new SolidColorBrush(text);
        }
        var isWhite = Contrast.Between(Colors.White, accent) >= _nearly;
        // Away from the text, so that a step under the mouse makes it clearer and not worse.
        var (on, shades) = isWhite ? (Colors.White, "Dark") : (Colors.Black, "Light");
        foreach (var (key, ground, step) in _onAccent)
        {
            var shade = step == 0 ? accent : color($"SystemAccentColor{shades}{step}");
            brushes[key] = new SolidColorBrush(on);
            brushes[ground] = new SolidColorBrush(
                Contrast.Ground(shade, isWhite ? Colors.Black : Colors.White, on)
            );
        }
        foreach (var (key, brush) in _grounds)
        {
            brushes[key] = new SolidColorBrush(
                Contrast.Ground(Contrast.Over(accent, pane, opacity(brush)), window, high)
            );
        }
        brushes[SelectedRow] = new SolidColorBrush(
            Contrast.Ground(Contrast.Over(accent, pane, opacity(_low)), window, high, medium, error)
        );
        return brushes;
    }
}

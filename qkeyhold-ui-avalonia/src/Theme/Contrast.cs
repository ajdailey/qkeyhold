using Avalonia.Media;

namespace QKeyhold.Ui.Theme;

/// <summary>The contrast between two colors, and colors that are changed until a text can be read.</summary>
internal static class Contrast
{
    /// <summary>The least contrast of a text on its background: WCAG AA for a text of the usual size.</summary>
    internal const double Text = 4.5;

    /// <summary>The number of steps from a color to another one.</summary>
    private const int _steps = 20;

    /// <summary>Returns the WCAG contrast ratio, from 1 to 21. Both colors are opaque.</summary>
    /// <param name="one">A color.</param>
    /// <param name="other">Another color.</param>
    internal static double Between(Color one, Color other)
    {
        var (a, b) = (Luminance(one), Luminance(other));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>Returns what shows of a color that lets a background through.</summary>
    /// <param name="color">The color.</param>
    /// <param name="ground">The background, opaque.</param>
    /// <param name="opacity">What a brush has beside the color.</param>
    internal static Color Over(Color color, Color ground, double opacity = 1) =>
        Mix(ground, Color.FromRgb(color.R, color.G, color.B), color.A / 255.0 * opacity);

    /// <summary>
    /// Moves the color of a text toward white or black, whichever is clearer, until it can be read on every
    /// background.
    /// </summary>
    /// <param name="text">The color, opaque.</param>
    /// <param name="grounds">The backgrounds, all light or all dark.</param>
    internal static Color Readable(Color text, params Color[] grounds)
    {
        var end = On(grounds[0]);
        return Step(text, end, color => grounds.All(ground => Between(color, ground) >= Text));
    }

    /// <summary>Moves a background toward another one until every text can be read on it.</summary>
    /// <param name="ground">The background, opaque.</param>
    /// <param name="end">A background on which the texts can be read.</param>
    /// <param name="texts">The colors of the texts. They can let the background through.</param>
    internal static Color Ground(Color ground, Color end, params Color[] texts) =>
        Step(ground, end, color => texts.All(text => Between(Over(text, color), color) >= Text));

    /// <summary>Returns the color of a text on a background: white, or black where white cannot be read.</summary>
    /// <param name="ground">The background.</param>
    internal static Color On(Color ground) =>
        Between(Colors.White, ground) >= Text ? Colors.White : Colors.Black;

    private static Color Step(Color color, Color end, Func<Color, bool> isEnough)
    {
        for (var step = 0; step < _steps; step++)
        {
            var mixed = Mix(color, end, (double)step / _steps);
            if (isEnough(mixed))
            {
                return mixed;
            }
        }
        return end;
    }

    private static Color Mix(Color from, Color to, double part)
    {
        return Color.FromRgb(Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));

        byte Channel(byte one, byte other) => (byte)Math.Round(one + ((other - one) * part));
    }

    private static double Luminance(Color color)
    {
        return (0.2126 * Linear(color.R)) + (0.7152 * Linear(color.G)) + (0.0722 * Linear(color.B));

        static double Linear(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
    }
}

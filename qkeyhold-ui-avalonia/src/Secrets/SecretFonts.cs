using Avalonia.Media;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// The fonts that had a character of a secret text which its own font lacks, and how many searches are left.
/// A search takes up to a millisecond, so a long text of such characters would hold up the UI.
/// </summary>
/// <param name="isRenewed">Whether each change of the text gets new searches, as in a field.</param>
internal sealed class SecretFonts(bool isRenewed)
{
    /// <summary>The most searches for the measurement, and again for the pictures after it.</summary>
    internal const int Most = 20;

    private (int Measure, int Draw) _left = (Most, Most);

    /// <summary>
    /// Whether a font is the last resort of macOS. It has a box for every character, so it would be taken for
    /// each that another font has.
    /// </summary>
    /// <param name="family">The name of its family.</param>
    internal static bool IsLastResort(string family) =>
        family
            .Replace(" ", "", StringComparison.Ordinal)
            .TrimStart('.')
            .StartsWith("LastResort", StringComparison.OrdinalIgnoreCase);

    /// <summary>They are tried before a search.</summary>
    internal List<GlyphTypeface> Found { get; } = [];

    /// <summary>Called before a changed text is measured.</summary>
    internal void Renew()
    {
        if (isRenewed)
        {
            _left = (Most, Most);
        }
    }

    /// <summary>Takes one of the searches that are left.</summary>
    /// <param name="draws">Whether it is for a picture.</param>
    /// <returns>False when there is none.</returns>
    internal bool TryTake(bool draws) => draws ? _left.Draw-- > 0 : _left.Measure-- > 0;
}

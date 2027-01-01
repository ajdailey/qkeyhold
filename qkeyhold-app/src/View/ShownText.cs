namespace QKeyhold.App.View;

/// <summary>
/// A text of a database as a view shows it, clean and cut to a length. The string stays in memory until the
/// garbage collector reuses it, so a view asks for what is on the screen only and keeps nothing else.
/// </summary>
/// <param name="Text">The text.</param>
/// <param name="Marked">
/// The text with a code in the place of each character that cannot be seen, or null when all of them can. A
/// view shows a sign beside the text then, and this one in its tooltip and in the details.
/// </param>
/// <param name="IsHidden">True for <see cref="Hidden"/>: a screen reader says so in place of the dots.</param>
public sealed record ShownText(string Text, string? Marked = null, bool IsHidden = false)
{
    /// <summary>What a stored value shows that is hidden: always eight dots, so its length stays private.</summary>
    public static ShownText Hidden { get; } = new(new string('\u25cf', 8), null, IsHidden: true);

    /// <summary>No text.</summary>
    public static ShownText Empty { get; } = new("");

    /// <summary>Never the text.</summary>
    public override string ToString() => "(text)";
}

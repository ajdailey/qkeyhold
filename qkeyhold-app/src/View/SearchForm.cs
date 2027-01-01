namespace QKeyhold.App.View;

/// <summary>What the user searches for.</summary>
/// <param name="Text">Words, or a regular expression. It is private.</param>
/// <param name="IsPattern">Whether it is a regular expression.</param>
/// <param name="InGroup">Whether only the selected group is searched.</param>
public sealed record SearchForm(string Text, bool IsPattern = false, bool InGroup = false)
{
    /// <summary>The most characters a view takes.</summary>
    public const int LongestText = 500;

    /// <summary>Never the text.</summary>
    public override string ToString() => "(search)";
}

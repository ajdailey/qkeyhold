partial class Patterns
{
    // ruleid: regex-limit
    readonly Regex _word = new(pattern);

    // ok: regex-limit
    readonly Regex _safe = new(pattern, RegexOptions.NonBacktracking);

    // ruleid: regex-limit
    [GeneratedRegex("^([a-z]+)+$", RegexOptions.IgnoreCase)]
    private static partial Regex Slow();

    // ok: regex-limit
    [GeneratedRegex("^([a-z]+)+$", RegexOptions.NonBacktracking)]
    private static partial Regex Fast();

    // ok: regex-limit
    [GeneratedRegex("^([a-z]+)+$", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex Bounded();

    void Hits(string pattern, string text)
    {
        // ruleid: regex-limit
        new Regex(pattern, RegexOptions.IgnoreCase);
        // ruleid: regex-limit
        Regex.IsMatch(text, pattern);
        // ruleid: regex-limit
        Regex.Replace(text, pattern, "");
    }

    void Allowed(string pattern, string text)
    {
        // ok: regex-limit
        new Regex(pattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
        // ok: regex-limit
        Regex.IsMatch(text, pattern, RegexOptions.NonBacktracking);
        // ok: regex-limit
        _safe.Replace(text, "");
    }
}

partial class Patterns
{
    // ruleid: regex-limit
    readonly Regex _word = new(pattern);

    // ok: regex-limit
    readonly Regex _safe = new("^([a-z]+)+$", RegexOptions.NonBacktracking);

    // ok: regex-limit
    readonly Regex _bounded = new(pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));

    // ruleid: regex-limit
    readonly Regex _overruns = new(
        pattern,
        RegexOptions.NonBacktracking,
        TimeSpan.FromMilliseconds(100)
    );

    // ruleid: regex-limit
    [GeneratedRegex("^([a-z]+)+$", RegexOptions.IgnoreCase)]
    private static partial Regex Slow();

    // ok: regex-limit
    [GeneratedRegex("^([a-z]+)+$", RegexOptions.NonBacktracking)]
    private static partial Regex Fast();

    // ok: regex-limit
    [GeneratedRegex("^([a-z]+)+$", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex Bounded();

    // ruleid: regex-limit
    static Regex Compile(string pattern, bool matchCase) =>
        new(
            pattern,
            RegexOptions.NonBacktracking | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase),
            Longest
        );

    // ruleid: regex-limit
    static Regex Unlimited(string pattern) => new(pattern, RegexOptions.IgnoreCase);

    // ok: regex-limit
    static Regex Limited(string pattern) => new(pattern, RegexOptions.IgnoreCase, Limit);

    // ok: regex-limit
    static Regex Any => new("^a+$", RegexOptions.NonBacktracking);

    void Hits(string pattern, string text)
    {
        // ruleid: regex-limit
        new Regex(pattern, RegexOptions.IgnoreCase);
        // ruleid: regex-limit
        Regex.IsMatch(text, pattern);
        // ruleid: regex-limit
        Regex.Replace(text, pattern, "");
        // ruleid: regex-limit
        Regex.IsMatch(text, pattern, RegexOptions.NonBacktracking);
        // ruleid: regex-limit
        new Regex(pattern, RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));
    }

    void Allowed(string pattern, string text)
    {
        // ok: regex-limit
        new Regex(pattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
        // ok: regex-limit
        Regex.IsMatch(text, "^([a-z]+)+$", RegexOptions.NonBacktracking);
        // ok: regex-limit
        new Regex(@"^([a-z]+)+$", RegexOptions.NonBacktracking);
        // ok: regex-limit
        _safe.Replace(text, "");
    }
}

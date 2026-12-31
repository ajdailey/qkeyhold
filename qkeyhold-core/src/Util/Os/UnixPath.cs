using System.Text;

namespace QKeyhold.Core.Util.Os;

/// <summary>Follows a path of Linux or macOS one name at a time.</summary>
internal static class UnixPath
{
    /// <summary>The most links Linux follows in one path; macOS follows fewer.</summary>
    internal const int MostLinks = 40;

    /// <summary>
    /// Tells whether a use of a path would reach a share, or nobody can tell. See <see cref="Reach"/>.
    /// </summary>
    internal static bool LeadsToShare(
        string path,
        Func<string, bool> isShare,
        Func<string, string?> linkOf
    ) => Reach(path, isShare, linkOf) is null;

    /// <summary>
    /// Finds how far a path leads on this computer, without touching a share: to its end, or to the last folder
    /// before a name the system does not find.
    /// </summary>
    /// <param name="path">A full path; it need not exist.</param>
    /// <param name="isShare">Whether a folder is the root of a mount that can be a share.</param>
    /// <param name="linkOf">
    /// Where a link leads, empty for what is no link, and null for nothing. What it throws passes through.
    /// </param>
    /// <returns>The place without links; null when the path leads to a share, or nobody can tell.</returns>
    internal static string? Reach(
        string path,
        Func<string, bool> isShare,
        Func<string, string?> linkOf
    )
    {
        if (isShare("/"))
        {
            return null;
        }
        var rest = new Stack<string>();
        var links = 0;
        var place = Follow("/", path);
        while (rest.TryPop(out var name))
        {
            if (name == "..")
            {
                place = Path.GetDirectoryName(place) ?? "/";
                continue;
            }
            // Not by SafePath, which refuses the links that are followed here.
            var next = $"{place.TrimEnd('/')}/{name}";
            // Before the question for the link, which would be a use.
            if (isShare(next))
            {
                return null;
            }
            var target = linkOf(next);
            // Nothing is there, or the system refuses the path here too. Nothing further on is asked for.
            if (target is null || (target.Length > 0 && ++links > MostLinks))
            {
                return place;
            }
            // What .NET makes of bytes that are no text. The name is another one.
            if (target.Contains('\uFFFD', StringComparison.Ordinal))
            {
                return null;
            }
            place = target.Length > 0 ? Follow(place, target) : next;
        }
        return place;

        string Follow(string from, string to)
        {
            foreach (var part in to.Split('/').Where(part => part is not ("" or ".")).Reverse())
            {
                rest.Push(part);
            }
            return to.StartsWith('/') ? "/" : from;
        }
    }

    /// <summary>
    /// The form in which the folders of mounts are compared. A drive can ignore case and the form of accents
    /// by rules of its own, so letters are taken apart and what is not ASCII then is left out. Two names that
    /// differ only there count as one: a folder beside a share can be taken for it, never the other way round.
    /// </summary>
    /// <param name="folder">A full path.</param>
    /// <exception cref="ArgumentException">The name is no text.</exception>
    internal static string Key(string folder)
    {
        var plain = folder
            .Replace("\u00DF", "ss", StringComparison.Ordinal)
            .Replace("\u1E9E", "ss", StringComparison.Ordinal)
            .Normalize(NormalizationForm.FormKD);
        var key = string.Concat(plain.Where(char.IsAscii)).ToUpperInvariant();
        // A name without a letter left must not count as the root.
        return key == "/" && folder != "/" ? "/?" : key;
    }
}

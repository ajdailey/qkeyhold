using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.IO;

/// <summary>Puts a name from a database, an archive or any other data under a folder.</summary>
public static class SafePath
{
    private const int _mostLinks = 40;

    /// <summary>
    /// Returns the path of a file or folder directly under a folder. A link at that place may only
    /// lead to something under the folder. The name can exist already, also in another case.
    /// </summary>
    /// <remarks>
    /// It checks at the time of the call. Where another account can write to the folder, that
    /// account can put a link there afterwards; hard links and mounts are not seen at all.
    /// </remarks>
    /// <param name="folder">A full path the data did not choose.</param>
    /// <param name="name">The name; one step only, so a tree is built one folder at a time.</param>
    /// <param name="os">Tells which names are plain ones.</param>
    /// <exception cref="ArgumentException">The folder is not a full path.</exception>
    /// <exception cref="IOException">
    /// The name is not a plain one, or a link leads out. The message leaves the name out.
    /// </exception>
    public static string Child(string folder, string name, OsTraits os)
    {
        if (!Path.IsPathFullyQualified(folder))
        {
            throw new ArgumentException("The folder is not a full path.", nameof(folder));
        }
        if (!os.IsFileName(name))
        {
            throw new IOException("The name is not the name of one file or folder.");
        }
        folder = Path.GetFullPath(folder);
        var path = Path.Join(folder, name);
        var real = FollowLinks(folder);
        if (!Path.EndsInDirectorySeparator(real))
        {
            real += Path.DirectorySeparatorChar;
        }
        return FollowLinks(path).StartsWith(real, StringComparison.Ordinal)
            ? path
            : throw new IOException("A link leads out of the folder.");
    }

    /// <summary>
    /// Replaces every link in a full path by its target, as the system does when it opens the path.
    /// .NET itself follows a link only at the end of a path. A part that is missing stays as it is.
    /// </summary>
    /// <param name="path">A full path without <c>..</c>.</param>
    /// <exception cref="IOException">There are too many links, which can lead in a circle.</exception>
    public static string FollowLinks(string path)
    {
        var current = Path.GetPathRoot(path)!;
        var rest = new Stack<string>();
        Push(rest, path[current.Length..]);
        for (var links = 0; rest.TryPop(out var part); )
        {
            if (part == "..")
            {
                current = Path.GetDirectoryName(current) ?? current;
                continue;
            }
            var next = Path.Join(current, part);
            if (new FileInfo(next).LinkTarget is not { } target)
            {
                current = next;
                continue;
            }
            if (++links > _mostLinks)
            {
                throw new IOException("The path has too many links.");
            }
            if (Path.IsPathRooted(target))
            {
                target = Path.GetFullPath(target, current);
                current = Path.GetPathRoot(target)!;
                target = target[current.Length..];
            }
            Push(rest, target);
        }
        return current;
    }

    private static void Push(Stack<string> rest, string path)
    {
        var parts = path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
        foreach (var part in parts.Reverse().Where(part => part is not ("" or ".")))
        {
            rest.Push(part);
        }
    }
}

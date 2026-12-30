using System.Security.Cryptography;
using System.Text.RegularExpressions;
using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Storage;

/// <summary>
/// A new file for this account only that gets its real name once it is whole. Its name starts with
/// <c>~</c> and ends with <c>.tmp</c>, as programs name what need not be synchronized.
/// </summary>
internal static partial class TemporaryFile
{
    /// <summary>
    /// The age at which a file belongs to a run that was killed. No save takes that long, and clocks of
    /// computers that share a folder are assumed to differ by less.
    /// </summary>
    internal static readonly TimeSpan Abandoned = TimeSpan.FromDays(1);

    private const string Unsaved = "qkeyhold-unsaved-";

    /// <summary>Creates a file. The caller deletes it unless it got another name.</summary>
    /// <param name="folder">The folder of its later name.</param>
    /// <param name="os">Creates it.</param>
    /// <returns>The path, and the empty file open for writing and reading.</returns>
    /// <exception cref="IOException">It cannot be created.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not.</exception>
    internal static (string Path, FileStream File) Create(string folder, OsTraits os)
    {
        var path = SafePath.Child(
            folder,
            $"~qkeyhold-{RandomNumberGenerator.GetHexString(32, lowercase: true)}.tmp",
            os
        );
        return (
            path,
            os.OpenOwnerOnly(
                path,
                new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.ReadWrite,
                    Share = FileShare.None,
                    // Nothing is left to write in Dispose, whose failure would come too late.
                    BufferSize = 0,
                }
            )
        );
    }

    /// <summary>
    /// Gives a file a name <see cref="RemoveAbandoned"/> does not delete. A move can fail together with the
    /// drive, when a rename comes too late, so this happens before. Programs that synchronize a folder leave
    /// the name alone, as they do the first one.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="os">Renames it.</param>
    /// <returns>Its path.</returns>
    /// <exception cref="IOException">It can have either name.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    internal static string Protect(string path, OsTraits os)
    {
        var name = Path.GetFileName(path)["~qkeyhold-".Length..][..16];
        var kept = SafePath.Child(Path.GetDirectoryName(path)!, $"~{Unsaved}{name}.tmp", os);
        try
        {
            // The name is random, so no other file has it.
            os.MoveFile(path, kept, OsTraits.Patience);
            return kept;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Delete(kept, os);
            throw;
        }
    }

    /// <summary>Whether a temporary file still has its name.</summary>
    /// <param name="path">The path that this class gave.</param>
    internal static bool IsThere(string path) => File.Exists(path);

    /// <summary>
    /// Gives a protected file that stays a name the user can open. A failure leaves it as it is.
    /// </summary>
    /// <param name="path">The file from <see cref="Protect"/>.</param>
    /// <param name="os">Renames it.</param>
    /// <returns>Its path.</returns>
    internal static string Show(string path, OsTraits os)
    {
        var name = Path.GetFileNameWithoutExtension(path)[1..];
        var shown = SafePath.Child(Path.GetDirectoryName(path)!, name + ".kdbx", os);
        try
        {
            os.MoveFile(path, shown, OsTraits.Patience);
            return shown;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A drive can report a failure for a rename it made.
            return !File.Exists(path) && File.Exists(shown) ? shown : path;
        }
    }

    /// <summary>For the answer of a drive that made the rename and reported a failure.</summary>
    private static void Delete(string path, OsTraits os)
    {
        try
        {
            os.DeleteFile(path, TimeSpan.Zero);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The first failure is what counts.
        }
    }

    /// <summary>
    /// Finds the files with a name of <see cref="Protect"/> or <see cref="Show"/>. A link and an empty file,
    /// which holds nothing, are left out.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <exception cref="IOException">It cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not read it.</exception>
    internal static IReadOnlyList<(string Path, DateTime Written)> FindKept(string folder) =>
        [
            .. new DirectoryInfo(folder)
                .EnumerateFiles($"*{Unsaved}*")
                .Where(file =>
                    IsKept(file.Name) && file is { LinkTarget: null, Exists: true, Length: > 0 }
                )
                .Select(file => (file.FullName, file.LastWriteTimeUtc))
                .OrderByDescending(file => file.LastWriteTimeUtc),
        ];

    /// <summary>Whether a name is one that <see cref="Protect"/> or <see cref="Show"/> gives.</summary>
    /// <param name="name">The name.</param>
    internal static bool IsKept(string name) => KeptName().IsMatch(name);

    /// <summary>
    /// Deletes the files that killed runs left in a folder. A file stays when its name is not exactly one
    /// of ours, when it is young, when a program holds it, or when this account may not write it.
    /// </summary>
    /// <param name="folder">The folder; it can be missing.</param>
    /// <param name="os">Deletes them.</param>
    /// <param name="clock">Tells their age.</param>
    internal static void RemoveAbandoned(string folder, OsTraits os, TimeProvider clock)
    {
        try
        {
            var limit = clock.GetUtcNow().UtcDateTime - Abandoned;
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("~qkeyhold-*.tmp"))
            {
                if (
                    OwnName().IsMatch(file.Name)
                    && file.LinkTarget is null
                    && file.LastWriteTimeUtc < limit
                    && IsFree(file.FullName, os)
                )
                {
                    os.DeleteFile(file.FullName, TimeSpan.Zero);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Upkeep only: the next save tries again.
        }
    }

    /// <summary>
    /// A running save holds its file until the content is checked, and after that only the age protects
    /// it: without the file, when the clock was set ahead by a day, that save fails and the old version
    /// stays. That of another account does not open, because it is for its owner only.
    /// </summary>
    private static bool IsFree(string path, OsTraits os)
    {
        try
        {
            using var file = os.OpenExisting(path, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Held, not ours or no file.
            return false;
        }
    }

    [GeneratedRegex(@"^~qkeyhold-[0-9a-f]{32}\.tmp\z", RegexOptions.NonBacktracking)]
    private static partial Regex OwnName();

    [GeneratedRegex(
        @"^(~qkeyhold-unsaved-[0-9a-f]{16}\.tmp|qkeyhold-unsaved-[0-9a-f]{16}\.kdbx)\z",
        RegexOptions.NonBacktracking
    )]
    private static partial Regex KeptName();
}

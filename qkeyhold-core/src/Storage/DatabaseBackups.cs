using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using QKeyhold.Core.IO;
using QKeyhold.Core.Security;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Storage;

/// <summary>
/// Keeps copies of the versions that saves replace. Each database has a folder of its own, named after
/// its file and a hash of its place.
/// </summary>
/// <param name="settings">Where and how many.</param>
/// <param name="os">Creates files and folders for this account only.</param>
/// <param name="log">Receives what could not be deleted, without a path.</param>
public sealed partial class DatabaseBackups(BackupSettings settings, OsTraits os, ILogger log)
{
    private const string TimeForm = "yyyyMMdd-HHmmss-fff";

    /// <summary>The end of the name of a backup that is kept for good.</summary>
    private const string OldFormat = "-kdbx3";

    private const string Extension = ".kdbx";

    /// <summary>The first year whose names count as none of ours: a later one has to exist.</summary>
    private const int _endOfTime = 9998;

    /// <summary>The most characters of a database's name in that of its folder.</summary>
    private const int _longestName = 40;

    /// <summary>
    /// The folder with the backups of a database, which exists after the first one. A database that is
    /// moved or renamed gets another one.
    /// </summary>
    /// <param name="database">The real path of the database.</param>
    internal string FolderOf(string database)
    {
        var name = new StringBuilder();
        foreach (var each in Path.GetFileNameWithoutExtension(database).Take(_longestName))
        {
            // The folder can be on a drive that takes fewer characters than that of the database.
            var isPlain =
                char.IsLetterOrDigit(each)
                || each is '-' or '_' or ' '
                || char.GetUnicodeCategory(each)
                    is UnicodeCategory.NonSpacingMark
                        or UnicodeCategory.SpacingCombiningMark;
            name.Append(isPlain ? each : '_');
        }
        var id = SHA256.HashData(Encoding.UTF8.GetBytes(Place(database)));
        name.Append('-').Append(Convert.ToHexStringLower(id.AsSpan(0, 8)));
        return SafePath.Child(settings.Folder, name.ToString(), os);
    }

    /// <summary>The backups of a database, the newest first.</summary>
    /// <param name="database">The real path of the database.</param>
    /// <exception cref="IOException">The folder cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not read it.</exception>
    internal IReadOnlyList<DatabaseBackup> List(string database) =>
        [.. All(database).Where(each => !each.IsEmpty).Select(each => each.Backup)];

    /// <summary>
    /// Every file with the name of a backup, the newest first. An empty one is none: a drive can lose the
    /// content of a file when the power fails. A link is left out: it can lead to the database itself.
    /// </summary>
    private IReadOnlyList<(DatabaseBackup Backup, bool IsEmpty)> All(string database)
    {
        var folder = new DirectoryInfo(FolderOf(database));
        return folder.Exists
            ?
            [
                .. folder
                    .EnumerateFiles("*" + Extension)
                    .Where(file => !IsLink(file))
                    .Select(file =>
                        (
                            Backup: Read(file.FullName, file.Name)!,
                            IsEmpty: file.Exists && file.Length == 0
                        )
                    )
                    .Where(each => each.Backup is not null)
                    .OrderByDescending(each => each.Backup.Made),
            ]
            : [];
    }

    /// <summary>On Windows a file that is only in the cloud has the attribute too, and is no link.</summary>
    private static bool IsLink(FileInfo file) =>
        file.Attributes.HasFlag(FileAttributes.ReparsePoint) && file.LinkTarget is not null;

    /// <summary>Tells the age of what killed runs left; a test decides that itself.</summary>
    internal TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>Tells whether a file is in the folder for backups.</summary>
    /// <param name="path">The real path of the file.</param>
    internal bool Holds(string path)
    {
        var relative = Path.GetRelativePath(os.RealPath(settings.Folder), path);
        // A database directly in the folder is none of the backups, which are one level below.
        return !Path.IsPathRooted(relative)
            && relative.Split(Path.DirectorySeparatorChar) is [not "..", _, ..];
    }

    /// <summary>Tells whether a save has to make a backup.</summary>
    /// <param name="isOldFormat">Whether the version is kept for good.</param>
    internal bool IsNeeded(bool isOldFormat) => settings.Count > 0 || isOldFormat;

    /// <summary>
    /// Takes the turn to replace a database, which another session of this program can have: the file is
    /// open for one alone. It stays afterwards, because deleting it would let two have the turn.
    /// </summary>
    /// <param name="database">The real path of the database.</param>
    /// <returns>The turn, until it is disposed.</returns>
    /// <exception cref="IOException">Another session has the turn, or the file cannot be opened.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    internal FileStream Lock(string database)
    {
        var folder = FolderOf(database);
        CreateFolder(folder);
        MakeOwnerOnly(folder);
        if (settings.IsDefaultFolder)
        {
            MakeOwnerOnly(settings.Folder);
        }
        return os.OpenOwnerOnly(
            SafePath.Child(folder, "lock", os),
            new FileStreamOptions
            {
                Mode = FileMode.OpenOrCreate,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
            }
        );
    }

    /// <summary>Creates a folder and flushes the names of all it had to create.</summary>
    private void CreateFolder(string folder)
    {
        var parents = new List<string>();
        // It ends at the root, which can be a drive that is not there.
        for (
            var part = folder;
            !Directory.Exists(part) && Path.GetDirectoryName(part) is { } parent;
            part = parent
        )
        {
            parents.Add(parent);
        }
        os.CreateOwnerOnlyFolder(folder);
        parents.ForEach(os.FlushFolder);
    }

    /// <summary>Takes the rights of others from a folder.</summary>
    private void MakeOwnerOnly(string folder)
    {
        try
        {
            os.MakeOwnerOnly(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The files in it are for the account only in any case.
            log.LogWarning("The backup folder stays open to others: {Reason}", e.GetType().Name);
        }
    }

    /// <summary>
    /// Copies a version and flushes the copy to the drive, unless the newest backup is the same: saves that
    /// fail would otherwise push out the older versions with copies of one. Only for the session that has the
    /// <see cref="Lock"/>, which also makes the folder.
    /// </summary>
    /// <param name="database">The real path of the database.</param>
    /// <param name="content">The version.</param>
    /// <param name="isOldFormat">Whether it is kept for good, apart from the others.</param>
    /// <param name="cancel">Ends the work until the backup has its name.</param>
    /// <returns>
    /// The path of the backup it made, or null when it made none: the settings ask for none, or there is
    /// one.
    /// </returns>
    /// <exception cref="IOException">There is no backup.</exception>
    /// <exception cref="UnauthorizedAccessException">There is no backup.</exception>
    internal string? Add(
        string database,
        SteadyContent content,
        bool isOldFormat,
        CancellationToken cancel
    )
    {
        if (!IsNeeded(isOldFormat))
        {
            return null;
        }
        // One that is not kept for good does not serve a conversion.
        var newest = List(database).FirstOrDefault(each => !isOldFormat || each.IsOldFormat);
        if (newest is not null && Serves(newest.Path, content, cancel))
        {
            return null;
        }
        var folder = FolderOf(database);
        TemporaryFile.RemoveAbandoned(folder, os, Clock);
        var (temporary, file) = TemporaryFile.Create(folder, os);
        try
        {
            using (file)
            {
                file.Write(content.Memory.Span);
                file.Flush(flushToDisk: true);
            }
            var path = Name(database, folder, temporary, isOldFormat, cancel);
            try
            {
                // The folder itself can be new.
                os.FlushFolder(folder);
                os.FlushFolder(settings.Folder);
                return path;
            }
            catch
            {
                // No save follows, and each one that stays would push out an older version.
                Delete(path);
                throw;
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new IOException("The backup is larger than the system allows.");
        }
        finally
        {
            Delete(temporary);
        }
    }

    /// <summary>
    /// Reads a backup whole and compares it; its name and length prove nothing. The save that made the
    /// file can have ended before its flush, so that follows here.
    /// </summary>
    private bool Serves(string path, SteadyContent content, CancellationToken cancel)
    {
        try
        {
            // .NET flushes only a file that is open for writing.
            using var file = os.OpenExisting(path, FileAccess.ReadWrite, os.Reader);
            if (file.Length != content.Length)
            {
                return false;
            }
            using var part = new SecretBytes(1 << 18);
            for (var at = 0; ; )
            {
                cancel.ThrowIfCancellationRequested();
                var count = file.Read(part.Span);
                if (count == 0)
                {
                    if (at != content.Length)
                    {
                        return false;
                    }
                    file.Flush(flushToDisk: true);
                    os.FlushFolder(Path.GetDirectoryName(path)!);
                    os.FlushFolder(settings.Folder);
                    return true;
                }
                if (!content.Memory.Span[at..].StartsWith(part.Span[..count]))
                {
                    return false;
                }
                at += count;
            }
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // One that cannot be read or flushed is no backup of this version.
            return false;
        }
    }

    /// <summary>Deletes a file; one that stays changes nothing about the backups that were made.</summary>
    private void Delete(string path)
    {
        try
        {
            os.DeleteFile(path, OsTraits.Patience);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("A file of the backups stays: {Reason}", e.GetType().Name);
        }
    }

    /// <summary>Deletes the oldest backups above the number, and none that is kept for good.</summary>
    /// <param name="database">The real path of the database.</param>
    internal void Prune(string database)
    {
        if (settings.Count == 0)
        {
            return;
        }
        try
        {
            var old = List(database)
                .Where(backup => !backup.IsOldFormat)
                .Skip(settings.Count)
                .Concat(All(database).Where(each => each.IsEmpty).Select(each => each.Backup));
            foreach (var backup in old)
            {
                os.DeleteFile(backup.Path, OsTraits.Patience);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The save is done; the next one tries again.
            log.LogWarning("An old backup stays: {Reason}", e.GetType().Name);
        }
    }

    /// <summary>
    /// Gives a backup its name, the time in UTC. It is later than that of every other one, whatever the
    /// clock says, or a clock set back would make the newest backup the first to go. The lock keeps other
    /// sessions from the name.
    /// </summary>
    /// <exception cref="IOException">It has none.</exception>
    private string Name(
        string database,
        string folder,
        string temporary,
        bool isOldFormat,
        CancellationToken cancel
    )
    {
        var now = DateTime.UtcNow;
        var made = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
        if (All(database) is [var (newest, _), ..])
        {
            made = Later(made, newest.Made.AddMilliseconds(1));
        }
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            var name =
                made.ToString(TimeForm, CultureInfo.InvariantCulture)
                + (isOldFormat ? OldFormat : "")
                + Extension;
            var path = SafePath.Child(folder, name, os);
            if (!Path.Exists(path))
            {
                os.MoveFile(temporary, path, OsTraits.Patience);
                return path;
            }
            // One that Read leaves out.
            made = made.AddMilliseconds(1);
        }
    }

    private static DateTime Later(DateTime one, DateTime other) => one > other ? one : other;

    private static DatabaseBackup? Read(string path, string name) =>
        OwnName().IsMatch(name)
        && DateTime.TryParseExact(
            name.AsSpan(0, TimeForm.Length),
            TimeForm,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var made
        )
        && made.Year < _endOfTime
            ? new DatabaseBackup(path, made, name.Length > TimeForm.Length + Extension.Length)
            : null;

    /// <summary>
    /// What tells databases of the same name apart. In portable mode the letter or mount point of the
    /// drive is left out, and the computer is named for a database on another drive: two computers can
    /// have different ones at the same place.
    /// </summary>
    private string Place(string database) =>
        !settings.IsPortable
            ? database
            : OnDrive(database)?.Replace(Path.DirectorySeparatorChar, '/')
                ?? $"{Environment.MachineName}\n{database}";

    /// <summary>
    /// The path below the root of the drive the program is carried on, or null when it has a fixed place or
    /// the database is on another drive.
    /// </summary>
    /// <param name="database">The real path of the database.</param>
    internal string? OnDrive(string database) =>
        Drive() is { } drive && os.DriveOf(database) == drive
            ? Path.GetRelativePath(drive, database)
            : null;

    /// <summary>The root of that drive now, or null when the program has a fixed place.</summary>
    internal string? Drive() =>
        settings.IsPortable ? os.DriveOf(os.RealPath(settings.Folder)) : null;

    [GeneratedRegex(@"^\d{8}-\d{6}-\d{3}(-kdbx3)?\.kdbx\z", RegexOptions.NonBacktracking)]
    private static partial Regex OwnName();
}

/// <summary>A backup of a database, an ordinary database file.</summary>
/// <param name="Path">Its full path.</param>
/// <param name="Made">When it was made, in UTC.</param>
/// <param name="IsOldFormat">
/// True for the last version before a conversion to a newer format, which is kept for good.
/// </param>
public sealed record DatabaseBackup(string Path, DateTime Made, bool IsOldFormat);

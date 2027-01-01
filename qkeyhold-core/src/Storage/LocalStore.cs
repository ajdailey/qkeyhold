using Microsoft.Extensions.Logging;
using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Storage;

/// <summary>Keeps databases in files, also on a mounted or synchronized folder.</summary>
/// <param name="backups">Keeps the versions that saves replace.</param>
/// <param name="os">Moves files and creates them for this account only.</param>
/// <param name="log">Receives what could not be cleaned up, without a path.</param>
/// <param name="longest">The most bytes of a database.</param>
public sealed class LocalStore(
    DatabaseBackups backups,
    OsTraits os,
    ILogger log,
    int longest = LocalStore.Longest
) : IDatabaseStore, IDatabasePlaces
{
    /// <summary>
    /// Above every file the reader opens: 512 MiB of content, the header, and what encryption adds.
    /// </summary>
    public const int Longest = 640 << 20;

    /// <summary>Runs after each step of a save; null in the program.</summary>
    internal Action<SaveStep>? Step { get; set; }

    /// <summary>Tells a save when to stop trying; a test decides that itself.</summary>
    internal TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>Makes a reference of a path the user chose.</summary>
    /// <param name="value">The path as written; the file need not exist.</param>
    /// <param name="folder">The full path a relative value starts from.</param>
    /// <exception cref="IOException">
    /// The path is empty, names a device or a stream, or leads to a folder.
    /// </exception>
    public DatabaseReference Refer(string value, string folder) =>
        new LocalDatabase(ConfiguredPath.Resolve(value, folder, PathKind.FileOrMissing, os));

    /// <inheritdoc/>
    public async Task<LoadResult> OpenAsync(DatabaseReference database, CancellationToken cancel)
    {
        try
        {
#pragma warning disable CA2000 // The receiver of the result disposes the content; a failure does here.
            var path = PathOf(database);
            var folder = os.FolderId(FolderOf(path));
            var content = await new SteadyFile(path, longest, os)
                .ReadAsync(cancel)
                .ConfigureAwait(false);
#pragma warning restore CA2000
            try
            {
                return new LoadResult.Loaded(content, StampOf(content.Stamp(cancel), folder));
            }
            catch
            {
                content.Dispose();
                throw;
            }
        }
        catch (InvalidDataException)
        {
            return new LoadResult.Failed(LoadError.TooLarge);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new LoadResult.Failed(
                OsTraits.IsMissing(e) ? LoadError.Missing
                : e is NotAFileException ? LoadError.NotAFile
                : e is FileBusyException ? LoadError.Busy
                : e is UnauthorizedAccessException ? LoadError.NoAccess
                : LoadError.Unreadable
            );
        }
    }

    /// <inheritdoc/>
    public async Task<VersionResult> LookAsync(
        DatabaseReference database,
        IReadOnlyList<DatabaseStamp> versions,
        CancellationToken cancel
    )
    {
        var wasThere = IsThere();
        switch (await OpenAsync(database, cancel).ConfigureAwait(false))
        {
            case LoadResult.Loaded(var content, var stamp):
                content.Dispose();
                var now = FileOf(stamp);
                for (var i = 0; i < versions.Count; i++)
                {
                    if (now.HasSameContent(FileOf(versions[i])))
                    {
                        return new VersionResult.Found(i);
                    }
                }
                return new VersionResult.Other(IsMissing: false);
            case LoadResult.Failed(LoadError.Missing):
                // Without its drive nothing is known about it.
                return wasThere && IsThere()
                    ? new VersionResult.Other(IsMissing: true)
                    : new VersionResult.Unreadable();
            case LoadResult.Failed(LoadError.NotAFile or LoadError.TooLarge):
                return new VersionResult.Other(IsMissing: false);
            default:
                return new VersionResult.Unreadable();
        }

        bool IsThere()
        {
            try
            {
                var folder = FolderOf(PathOf(database));
                return versions.All(version =>
                    LocalTarget.IsThere(folder, ((LocalStamp)version).FolderId, os)
                );
            }
            catch (Exception e) when (LocalTarget.IsOfDrive(e))
            {
                // The path cannot be followed, so nothing is known about the file either.
                return false;
            }
        }
    }

    /// <summary>
    /// Writes a new version beside the file, checks it, copies the old version to the backups and puts the
    /// new one in its place by one move. A symbolic link stays, and the file it leads to is replaced.
    /// </summary>
    /// <remarks>
    /// Another program can still write between the last look at the file and the move, which nothing here
    /// can exclude. <see cref="LocalSave"/> says how long that is.
    /// </remarks>
    /// <param name="database">A reference of this store.</param>
    /// <param name="content">Writes the new version and checks what was written.</param>
    /// <param name="basedOn">The version the content came from, or null for a new file.</param>
    /// <param name="cancel">Ends the work until the move.</param>
    public Task<SaveResult> SaveAsync(
        DatabaseReference database,
        IStoredContent content,
        DatabaseStamp? basedOn,
        CancellationToken cancel
    ) =>
        new LocalSave(
            PathOf(database),
            longest,
            content,
            basedOn is null ? null : FileOf(basedOn),
            (basedOn as LocalStamp)?.FolderId,
            backups,
            os,
            log,
            Clock,
            Step
        ).RunAsync(cancel);

    /// <inheritdoc/>
    public Stream OpenStart(DatabaseReference database) =>
        os.OpenExisting(PathOf(database), FileAccess.Read, os.Reader);

    /// <inheritdoc/>
    public Task<KeptVersions> FindKeptAsync(DatabaseReference database, CancellationToken cancel) =>
        new LocalKept(this, backups, os, log, Clock).FindAsync(PathOf(database), cancel);

    /// <inheritdoc/>
    public Task<bool> DeleteKeptAsync(
        (DatabaseReference Database, DatabaseStamp Stamp) kept,
        DatabaseReference database,
        DatabaseStamp? holder,
        CancellationToken cancel
    ) =>
        new LocalKept(this, backups, os, log, Clock).DeleteAsync(
            (PathOf(kept.Database), kept.Stamp),
            (PathOf(database), holder),
            cancel
        );

    /// <inheritdoc/>
    public byte[] Describe(DatabaseReference database, DatabaseStamp stamp) =>
        LocalNote.Write(PathOf(database), FileOf(stamp), backups, os);

    /// <inheritdoc/>
    public (DatabaseReference Database, DatabaseStamp Stamp)? Recall(ReadOnlySpan<byte> text)
    {
        if (LocalNote.Read(text, backups, os) is not (var path, var file))
        {
            return null;
        }
        return Refer(path) is { } database ? (database, StampOf(file, null)) : null;
    }

    /// <inheritdoc/>
    public DatabaseReference? Refer(string address)
    {
        if (!Path.IsPathFullyQualified(address))
        {
            return null;
        }
        try
        {
            return new LocalDatabase(
                ConfiguredPath.Resolve(address, Path.GetPathRoot(address)!, PathKind.Unseen, os)
            );
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // No path of this system.
            return null;
        }
    }

    /// <inheritdoc/>
    public string AddressText(DatabaseReference database) => PathOf(database);

    /// <inheritdoc/>
    public string FolderNameOf(DatabaseReference database) =>
        Path.GetDirectoryName(PathOf(database)) ?? "";

    /// <inheritdoc/>
    public bool IsOnNetwork(DatabaseReference database) => os.IsOnNetwork(PathOf(database));

    /// <inheritdoc/>
    public DatabaseStamp Locate(DatabaseReference database, DatabaseStamp stamp) =>
        StampOf(FileOf(stamp), FolderIdOf(database));

    /// <inheritdoc/>
    public bool? IsAt(DatabaseReference database, RecoverySlot slot) => slot.IsAt(PathOf(database));

    /// <inheritdoc/>
    public DatabaseStamp UnknownVersion(DatabaseReference database) =>
        StampOf(new FileStamp(-1, default, ""), FolderIdOf(database));

    /// <inheritdoc/>
    public IDatabaseWatch? Watch(DatabaseReference database) =>
        os.WatchHoldsDrive
            ? new LocalLook(PathOf(database), Clock)
            // Without its folder, or on a system that cannot watch it.
            : LocalWatch.Start(PathOf(database), os, log, Clock)
                ?? (IDatabaseWatch)new LocalLook(PathOf(database), Clock);

    /// <summary>The backups of a database, the newest first.</summary>
    /// <param name="database">A reference of this store.</param>
    /// <exception cref="IOException">The folder cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not read it.</exception>
    public IReadOnlyList<DatabaseBackup> ListBackups(DatabaseReference database) =>
        backups.List(RealPathOf(database));

    /// <summary>The folder with those backups, for the user to look at; it can be missing.</summary>
    /// <param name="database">A reference of this store.</param>
    /// <exception cref="IOException">The path of the database cannot be followed.</exception>
    public string BackupFolder(DatabaseReference database) =>
        backups.FolderOf(RealPathOf(database));

    private static string PathOf(DatabaseReference database) =>
        database is LocalDatabase local
            ? local.Path
            : throw new ArgumentException("A database of another store.", nameof(database));

    private static FileStamp FileOf(DatabaseStamp stamp) =>
        stamp is LocalStamp local
            ? local.File
            : throw new ArgumentException("A stamp of another store.", nameof(stamp));

    private string RealPathOf(DatabaseReference database) =>
        os.RealPath(SafePath.FollowLinks(PathOf(database)));

    /// <summary>Makes a reference of a file this store wrote.</summary>
    internal static DatabaseReference ReferenceOf(string path) => new LocalDatabase(path);

    private sealed class LocalDatabase(string path) : DatabaseReference
    {
        internal string Path { get; } = path;

        public override string Name => System.IO.Path.GetFileName(Path);
    }

    /// <summary>Null when the folder is not there or cannot be asked.</summary>
    private string? FolderIdOf(DatabaseReference database)
    {
        try
        {
            return os.FolderId(FolderOf(PathOf(database)));
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // The edits of a recovery file open without the place of their database.
            return null;
        }
    }

    /// <summary>The folder of the file a path leads to.</summary>
    private static string FolderOf(string path) =>
        Path.GetDirectoryName(SafePath.FollowLinks(path))!;

    private sealed record LocalStamp(FileStamp File, string? FolderId) : DatabaseStamp
    {
        public override bool HasSameContent(DatabaseStamp other) =>
            File.HasSameContent(FileOf(other));
    }

    /// <summary>Makes the stamp of a file.</summary>
    /// <param name="file">Its version.</param>
    /// <param name="folder">What <see cref="OsTraits.FolderId"/> said about its folder.</param>
    internal static DatabaseStamp StampOf(FileStamp file, string? folder) =>
        new LocalStamp(file, folder);
}

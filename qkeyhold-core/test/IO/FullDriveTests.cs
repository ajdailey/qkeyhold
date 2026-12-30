using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.IO;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Tests.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.IO;

/// <summary>
/// A save on a drive that is really full. It runs only when the variable names a folder on a small drive that
/// is there for the test, as it fills the drive.
/// </summary>
public sealed class FullDriveTests : IDisposable
{
    private const string FolderVariable = "QKEYHOLD_TEST_SMALL_DRIVE";
    private const long _largestDrive = 1L << 30;

    private readonly string _folder;

    public FullDriveTests()
    {
        var root = Environment.GetEnvironmentVariable(FolderVariable);
        // Before anything is created: nothing is disposed after a skip.
        Assert.SkipWhen(string.IsNullOrEmpty(root), $"{FolderVariable} names no folder.");
        var path = Path.GetFullPath(root!);
        Assert.True(
            new DriveInfo(path).TotalSize <= _largestDrive,
            $"{FolderVariable} is on a drive of more than 1 GiB."
        );
        _folder = Path.Combine(path, $"qkeyhold-test-{Guid.NewGuid():N}");
        OsTraits.Current.CreateOwnerOnlyFolder(_folder);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void A_save_that_does_not_fit_leaves_the_old_file()
    {
        var path = Path.Combine(_folder, "settings");
        var rest = Path.Combine(_folder, "rest");
        var large = new string('x', 1 << 20);
        AtomicFile.Write(path, "old", OsTraits.Current);
        Fill(rest);

        var failure = Assert.ThrowsAny<IOException>(() =>
            AtomicFile.Write(path, large, OsTraits.Current)
        );

        Assert.True(OsTraits.Current.IsDiskFull(failure), $"{failure.HResult:X8} {failure}");
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal(new[] { rest, path }.Order(), Directory.GetFiles(_folder).Order());

        File.Delete(rest);
        AtomicFile.Write(path, large, OsTraits.Current);
        Assert.Equal(large, File.ReadAllText(path));
    }

    /// <summary>The backup or the new version does not fit; the database stays as it was.</summary>
    [Fact]
    public async Task A_database_that_does_not_fit_stays_as_it_was()
    {
        var cancel = TestContext.Current.CancellationToken;
        var home = Path.Combine(_folder, "home");
        Directory.CreateDirectory(home);
        var path = Path.Combine(home, "mock.kdbx");
        File.WriteAllText(path, "old");
        var store = new LocalStore(
            new DatabaseBackups(
                new BackupSettings(Path.Combine(_folder, "data", "backups"), 5, false),
                OsTraits.Current,
                NullLogger.Instance
            ),
            OsTraits.Current,
            NullLogger.Instance
        );
        var database = store.Refer(path, home);
        var loaded = Assert.IsType<LoadResult.Loaded>(await store.OpenAsync(database, cancel));
        loaded.Content.Dispose();
        var large = new string('x', 1 << 20);
        var rest = Path.Combine(_folder, "rest");
        Fill(rest);

        var result = await store.SaveAsync(database, new MockContent(large), loaded.Stamp, cancel);

        Assert.Equal(new SaveResult.Failed(SaveError.DiskFull), result);
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(home));

        File.Delete(rest);
        Assert.IsType<SaveResult.Saved>(
            await store.SaveAsync(database, new MockContent(large), loaded.Stamp, cancel)
        );
        Assert.Equal(large, File.ReadAllText(path));
    }

    /// <summary>Random bytes, which a drive can neither compress nor leave out.</summary>
    private static void Fill(string path)
    {
        // EINVAL.
        const int invalid = 22;
        using var file = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 0
        );
        var isFull = false;
        var good = 0L;
        for (var size = 1 << 20; size > 0; )
        {
            try
            {
                file.Write(RandomNumberGenerator.GetBytes(size));
                file.Flush(flushToDisk: true);
                good = file.Length;
            }
            catch (IOException e)
                when (OsTraits.Current.IsDiskFull(e)
                    || (isFull && OperatingSystem.IsMacOS() && e.HResult == invalid)
                )
            {
                isFull = true;
                // On macOS a failed write on exFAT can make the file longer. Each later one is then invalid.
                file.SetLength(good);
                file.Position = good;
                // What is left takes smaller parts.
                size /= 4;
            }
        }
    }
}

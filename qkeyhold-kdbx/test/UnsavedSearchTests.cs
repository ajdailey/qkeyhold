using System.Text;
using Microsoft.Extensions.Logging;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>What a look leaves alone, what it reports instead of a version, and what it costs.</summary>
public sealed class UnsavedSearchTests : RecoveryTest
{
    /// <summary>The README calls a recovery file an ordinary database, so a user opens one.</summary>
    [Theory]
    [InlineData("path", true)]
    [InlineData("path", false)]
    [InlineData("link", true)]
    [InlineData("hard link", true)]
    public async Task The_opened_file_is_no_version_of_itself(string way, bool hasNumbers)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() && way == "hard link", "No program for it.");
        await CreateAsync();
        // Its list of custom data makes the content the same without the note.
        using (var first = await OpenAsync())
        {
            AddData(first, "other", "mock");
            Assert.IsType<SaveResult.Saved>(await first.SaveAsync(false, Cancel));
        }
        (await EditAsync(titles: "one")).Dispose();
        var file = Assert.Single(Files());
        var path = way == "path" ? file : Folder.File("mine.kdbx");
        if (way == "link")
        {
            Links.ToFile(path, file);
        }
        else if (way != "path")
        {
            var (code, _, text) = await ChildTest.TryAsync("ln", [file, path]);
            Assert.True(code == 0, text);
        }
        var services = With(new HookedTraits { HasNumbers = hasNumbers });
        using var session = await OpenAsync(
            at: services.Store is LocalStore store ? store.Refer(path, Folder.Path) : null,
            services: services
        );
        Assert.Equal(["one"], Titles(session));

        Assert.Empty(await SkippedAsync(session));

        Assert.True(File.Exists(file));
        Assert.True(File.Exists(path));
    }

    /// <summary>Nobody can tell whether it is the open file, so it is not deleted.</summary>
    [Fact]
    public async Task Without_numbers_of_files_an_equal_version_is_offered()
    {
        await CreateAsync();
        Orphan('a', FilePath);
        var services = With(new HookedTraits { HasNumbers = false });
        using var session = await OpenAsync(services: services);

        using var version = await OneAsync(session);

        Assert.Single(Files());
    }

    /// <summary>The path of the database would go out with every later save.</summary>
    [Fact]
    public async Task A_recovery_file_opened_as_a_database_has_no_note()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        var file = Assert.Single(Files());
        using var session = await OpenAsync(at: Store.Refer(file, Folder.Path));

        Assert.False(session.HasUnsavedChanges);
        Assert.Equal((4, 1), (session.Database.Header.Major, session.Database.Header.Minor));
        Assert.Null(((KdbxDatabase)session.Database).Meta.CustomData);
        AddEntry(session, "two");
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        using var again = await OpenAsync(at: Store.Refer(file, Folder.Path));
        Assert.Null(again.Database.TakeNote());
        Assert.Equal(["one", "two"], Titles(again));
    }

    /// <summary>A program can open the recovery file and store something of its own.</summary>
    [Fact]
    public async Task Data_that_another_program_added_is_a_difference()
    {
        await CreateAsync();
        using (var session = await OpenAsync())
        {
            using var copy = (KdbxDatabase)session.Database.Snapshot("0\n"u8)!;
            copy.Meta.CustomData!.ItemList.Add(Data(copy, "theirs", "mock"));
            Directory.CreateDirectory(RecoveryPath);
            using var file = File.Create(Path.Combine(RecoveryPath, $"{new string('a', 32)}.kdbx"));
            Assert.IsType<WriteResult.Written>(
                Writer.Write(copy, file, session.State.Key, true, Cancel)
            );
        }
        using var next = await OpenAsync();

        using var version = await OneAsync(next);

        using var opened = Opened(await UnsavedVersions.OpenAsync(next, version, Cancel));
        var item = Assert.Single(((KdbxDatabase)opened.Database).Meta.CustomData!.ItemList);
        Assert.Equal("theirs", item.Key);
    }

    /// <summary>Each reason a file is not looked at. The others are found all the same.</summary>
    [Theory]
    [InlineData("lock without access", SkipReason.NoAccess)]
    [InlineData("folder without access", SkipReason.NoAccess)]
    [InlineData("lock is a folder", SkipReason.NoAccess)]
    [InlineData("file without access", SkipReason.NoAccess)]
    [InlineData("file is damaged", SkipReason.Damaged)]
    [InlineData("file is cut", SkipReason.Damaged)]
    [InlineData("file is no database", SkipReason.Damaged)]
    public async Task What_cannot_be_looked_at_is_reported(string what, SkipReason reason)
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows() && what.Contains("without", StringComparison.Ordinal),
            "Unix permissions."
        );
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        var file = Files()[0];
        var held = Path.ChangeExtension(file, ".lock");
        switch (what)
        {
            case "lock without access":
                File.WriteAllText(held, "");
                UnixMode.Set(held, UnixFileMode.None);
                break;
            case "folder without access":
                File.Delete(held);
                UnixMode.Set(RecoveryPath, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                break;
            case "lock is a folder":
                File.Delete(held);
                Directory.CreateDirectory(held);
                break;
            case "file without access":
                UnixMode.Set(file, UnixFileMode.None);
                break;
            case "file is damaged":
                var bytes = File.ReadAllBytes(file);
                bytes[^40] ^= 1;
                File.WriteAllBytes(file, bytes);
                break;
            case "file is cut":
                using (var cut = File.OpenWrite(file))
                {
                    cut.SetLength(100);
                }
                break;
            default:
                File.WriteAllText(file, "no database");
                break;
        }
        if (!what.StartsWith("folder", StringComparison.Ordinal))
        {
            using var second = await OpenAsync();
            AddEntry(second, "two");
            Assert.Equal(RecoveryResult.Written, second.WriteRecovery(Cancel));
        }
        using var session = await OpenAsync();

        using var found = await UnsavedVersions.FindAsync(session, Cancel);

        var skipped = Assert.Single(found.Skipped);
        // Which of the two Windows gives for a folder is its own matter.
        Assert.True(skipped.Reason == reason || what == "lock is a folder", $"{skipped.Reason}");
        Assert.NotNull(skipped.Written);
        Assert.Equal(
            what.StartsWith("folder", StringComparison.Ordinal) ? 0 : 1,
            found.Versions.Count
        );
        Assert.True(File.Exists(file));
        Restore();
    }

    [Fact]
    public async Task A_folder_that_cannot_be_read_is_reported()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions.");
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        UnixMode.Set(RecoveryPath, UnixFileMode.None);
        using var session = await OpenAsync();

        Assert.Equal([SkipReason.Unreadable], await SkippedAsync(session));

        Restore();
    }

    /// <summary>The start of a file beside the database could be read, and the rest is on a bad place.</summary>
    [Fact]
    public async Task A_kept_version_that_fails_in_the_middle_is_reported()
    {
        await CreateAsync();
        var kept = Folder.File(Kept);
        File.Copy(FilePath, kept);
        File.SetLastWriteTimeUtc(kept, DateTime.UtcNow.AddHours(-1));
        var opens = 0;
        var os = new HookedTraits
        {
            BeforeOpen = path =>
            {
                if (path == kept && ++opens > 1)
                {
                    throw new IOException("mock");
                }
            },
        };
        using var session = await OpenAsync(services: With(os));

        Assert.Equal([SkipReason.Unreadable], await SkippedAsync(session));

        Assert.True(File.Exists(kept));
    }

    /// <summary>Another process that looks too has a file for a moment only.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_held_file_is_tried_again_for_a_second(bool goesOn)
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        var held = File.Open(
            Path.ChangeExtension(Files()[0], ".lock"),
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None
        );
        var session = await OpenAsync();
        var start = Clock.GetTimestamp();

        var search = UnsavedVersions.FindAsync(session, Cancel);
        await Wait.Until(() => Clock.Waiting == 1);
        if (!goesOn)
        {
            await held.DisposeAsync();
        }
        using var found = await PassAsync(search);

        Assert.InRange(
            Clock.GetElapsedTime(start),
            TimeSpan.FromMilliseconds(100),
            TimeSpan.FromSeconds(1)
        );
        Assert.Equal(goesOn ? 0 : 1, found.Versions.Count);
        Assert.Equal(goesOn ? [SkipReason.InUse] : [], found.Skipped.Select(each => each.Reason));
        await held.DisposeAsync();
        session.Dispose();
    }

    /// <summary>
    /// Two databases are unlocked at the start of the program. Each look finds its file, also while the
    /// other one has begun.
    /// </summary>
    [Fact]
    public async Task Two_looks_at_once_do_not_hide_files_from_each_other()
    {
        await CreateAsync();
        var otherPath = Folder.File("other.kdbx");
        await CreateAsync(otherPath);
        (await EditAsync(titles: "one")).Dispose();
        var other = Store.Refer(otherPath, Folder.Path);
        using (var session = await OpenAsync(at: other))
        {
            AddEntry(session, "two");
            Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
        }
        using var first = await OpenAsync();
        var second = await OpenAsync(at: other);
        Task<FoundVersions>? inside = null;
#pragma warning disable CA2025 // Awaited below, before the dispose.
        Reader.BeforeFits = () => inside ??= UnsavedVersions.FindAsync(second, Cancel);
#pragma warning restore CA2025

        using var one = await UnsavedVersions.FindAsync(first, Cancel).Bounded();
        using var two = await inside!.Bounded();

        Assert.Single(one.Versions);
        Assert.Single(two.Versions);
        Assert.Empty(one.Skipped);
        Assert.Empty(two.Skipped);
        second.Dispose();
    }

    /// <summary>A file of another database is given back before the next one is looked at.</summary>
    [Fact]
    public async Task One_file_is_locked_at_a_time()
    {
        await CreateAsync();
        var otherPath = Folder.File("other.kdbx");
        await CreateAsync(otherPath);
        foreach (var digit in "abc")
        {
            Orphan(digit, otherPath);
        }
        using var session = await OpenAsync();
        List<int> locks = [];
        Reader.BeforeFits = () => locks.Add(Directory.GetFiles(RecoveryPath, "*.lock").Length);

        Assert.Empty(await SkippedAsync(session));

        // Those that were looked at have none left either: their file is there, so the lock file stays.
        Assert.Equal([1, 2, 3], locks);
        foreach (var path in Directory.GetFiles(RecoveryPath, "*.lock"))
        {
            File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
        }
    }

    /// <summary>A virus scanner can hold what a killed write left.</summary>
    [Fact]
    public async Task A_part_that_stays_does_not_hide_the_file()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        var part = Files()[0] + ".0123456789abcdef.tmp";
        File.WriteAllText(part, "mock");
        var os = new HookedTraits
        {
            BeforeDelete = path =>
            {
                if (path == part)
                {
                    throw PassThroughTraits.Held();
                }
            },
        };
        using var session = await OpenAsync(services: With(os));

        using var version = await OneAsync(session);

        Assert.True(File.Exists(part));
    }

    /// <summary>One file that throws ends neither the look nor keeps a key.</summary>
    [Fact]
    public async Task A_failure_with_one_file_leaves_the_others()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        using (var second = await OpenAsync())
        {
            AddEntry(second, "two");
            Assert.Equal(RecoveryResult.Written, second.WriteRecovery(Cancel));
        }
        var hasThrown = false;
        List<DerivedKey> keys = [];
        using var session = await OpenAsync();
        Reader.After = opened =>
        {
            keys.Add(opened.Key);
            if (!hasThrown)
            {
                hasThrown = true;
                opened.Key.Dispose();
                opened.Database.Dispose();
                throw new IOException("mock");
            }
        };

        using var found = await UnsavedVersions.FindAsync(session, Cancel);

        Assert.Single(found.Versions);
        Assert.Equal(SkipReason.Unreadable, Assert.Single(found.Skipped).Reason);
        Assert.All(keys, key => Assert.True(IsCleared(key)));
        // Nothing stays locked but what was handed out.
        found.Dispose();
        Reader.After = null;
        Assert.Equal(2, (await FindAsync()).Length);
    }

    /// <summary>A defect or a cancel in the middle gives back what was found before.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_was_found_is_given_back_when_the_look_ends_early(bool isCanceled)
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        using (var second = await OpenAsync())
        {
            AddEntry(second, "two");
            Assert.Equal(RecoveryResult.Written, second.WriteRecovery(Cancel));
        }
        using var session = await OpenAsync();
        using var stop = new CancellationTokenSource();
        var opened = 0;
        Reader.Before = () =>
        {
            if (++opened == 2)
            {
                stop.Cancel();
                return isCanceled ? null : throw new NotSupportedException("mock");
            }
            return null;
        };

        await Assert.ThrowsAnyAsync<Exception>(() =>
            UnsavedVersions.FindAsync(session, stop.Token)
        );

        Reader.Before = null;
        using var again = await UnsavedVersions.FindAsync(session, Cancel);
        Assert.Equal(2, again.Versions.Count);
    }

    /// <summary>Why nothing is found belongs into the log, without a name.</summary>
    [Fact]
    public async Task A_file_that_cannot_be_taken_is_logged()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        var held = Path.ChangeExtension(Files()[0], ".lock");
        File.Delete(held);
        Directory.CreateDirectory(held);
        var log = new ListLog();
        using var session = await OpenAsync(services: With(OsTraits.Current, log));

        Assert.Single(await SkippedAsync(session));

        var line = Assert.Single(log.Lines);
        Assert.DoesNotContain(Folder.Path, line, StringComparison.Ordinal);
        Assert.DoesNotContain(
            Path.GetFileNameWithoutExtension(held),
            line,
            StringComparison.Ordinal
        );
    }

    /// <summary>The temporary folder has to go.</summary>
    private void Restore()
    {
        if (!OperatingSystem.IsWindows())
        {
            UnixMode.Set(
                RecoveryPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            );
        }
    }

    private static void AddData(DatabaseSession session, string key, string value)
    {
        var database = (KdbxDatabase)session.Database;
        (database.Meta.CustomData ??= new()).ItemList.Add(Data(database, key, value));
        database.NoteEdit();
    }

    private static KdbxCustomData Data(KdbxDatabase database, string key, string value)
    {
        using var text = new SecretBuffer();
        var bytes = Encoding.UTF8.GetBytes(value);
        bytes.CopyTo(text.GetSpan(bytes.Length));
        text.Advance(bytes.Length);
        return new KdbxCustomData
        {
            Key = key,
            Value = database.Pool.Take(text, isProtected: false),
        };
    }

    private sealed class ListLog : ILogger
    {
        internal List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Lines.Add(formatter(state, exception));
    }
}

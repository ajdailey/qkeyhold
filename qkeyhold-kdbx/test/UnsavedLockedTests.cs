using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>What a look does with the recovery files that another process has.</summary>
public sealed class UnsavedLockedTests : RecoveryTest
{
    private const string FolderVariable = "QKEYHOLD_TEST_HELD_FOLDER";
    private const string NameVariable = "QKEYHOLD_TEST_HELD_NAME";

    /// <summary>
    /// A process of its own has unsaved edits of another database. Nobody waits for them, and that is told
    /// apart from those of the open database, which are waited for.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Another_process_is_waited_for_only_with_the_same_database(bool isSame)
    {
        await CreateAsync();
        await CreateAsync(Folder.File("other.kdbx"));
        var start = ChildTest.Program(typeof(UnsavedLockedTests), nameof(Holds_edits));
        start.Environment[FolderVariable] = Folder.Path;
        start.Environment[NameVariable] = isSame ? "mock.kdbx" : "other.kdbx";
        foreach (var (name, value) in ChildTest.Temporary(Folder.Path))
        {
            start.Environment[name] = value;
        }
        await using (var owner = ChildProcess.Start(start))
        {
            await owner.Until(Wait.Until(() => File.Exists(Folder.File("ready"))));
            Assert.Single(Files());
            using var session = await OpenAsync();

            var (hasWaited, reasons) = await LookAsync(session);

            Assert.Equal(isSame, hasWaited);
            Assert.Equal([isSame ? SkipReason.InUse : SkipReason.HeldUnknown], reasons);
            Assert.Single(Files());
        }
        await HeldFiles.ReleasedAsync(Folder.Path);
    }

    /// <summary>Runs in a process of its own, until that is ended.</summary>
    [Fact(Explicit = true)]
    public async Task Holds_edits()
    {
        var folder = Environment.GetEnvironmentVariable(FolderVariable)!;
        var os = OsTraits.Current;
        var log = NullLogger.Instance;
        var settings = Recovery.Settings with { Folder = Path.Combine(folder, "recovery") };
        var services = new DatabaseServices(Reader, Writer, Store)
        {
            Recovery = new RecoveryFolder(settings, os, log) { Clock = Clock },
        };
        var name = Environment.GetEnvironmentVariable(NameVariable)!;
        using var owner = await OpenAsync(at: Store.Refer(name, folder), services: services);
        AddEntry(owner, "one");
        Assert.Equal(RecoveryResult.Written, owner.WriteRecovery(Cancel));
        await File.WriteAllTextAsync(Path.Combine(folder, "ready"), "", Cancel);
        await Task.Delay(Timeout.Infinite, Cancel);
    }

    /// <summary>The lock of another process, and a file whose start does not say "another database".</summary>
    [Theory]
    [InlineData("failed", SkipReason.InUse, true)]
    [InlineData("damaged", SkipReason.Damaged, false)]
    [InlineData("gone", null, false)]
    public async Task A_locked_file_that_cannot_be_judged_is_told(
        string what,
        SkipReason? expected,
        bool waits
    )
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        var file = Assert.Single(Files());
        if (what == "damaged")
        {
            await File.WriteAllTextAsync(file, "mock", Cancel);
        }
        await using var held = Lock(file);
        var os = new HookedTraits
        {
            BeforeOpen = path =>
            {
                if (path == file && what == "gone")
                {
                    File.Delete(path);
                }
                else if (path == file && what == "failed")
                {
                    throw new IOException("mock");
                }
            },
        };
        using var session = await OpenAsync(services: With(os));

        var (hasWaited, reasons) = await LookAsync(session);

        Assert.Equal(waits, hasWaited);
        Assert.Equal(expected is { } reason ? [reason] : [], reasons);
    }

    /// <summary>Its start is read once, however often the look asks for the lock.</summary>
    [Fact]
    public async Task A_locked_file_costs_one_start()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        await using var held = Lock(Assert.Single(Files()));
        using var session = await OpenAsync();
        var starts = 0;
        Reader.BeforeFits = () => starts++;

        using var found = await RingAsync(UnsavedVersions.FindAsync(session, Cancel));

        Assert.Equal([SkipReason.InUse], found.Skipped.Select(each => each.Reason));
        Assert.Equal(1, starts);
    }

    /// <summary>
    /// The key was changed while another process has edits. They can be of this database, so they are told;
    /// without a holder they are not, as documented.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Edits_with_an_earlier_key_are_told_while_they_are_held(bool isHeld)
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        using var session = await OpenAsync();
        using (var other = new SecretText(Other))
        {
            var changed = await session.ChangeKeyAsync(other, null, null, false, Cancel);
            Assert.IsType<SaveResult.Saved>(Assert.IsType<KeyChangeResult.Done>(changed).Save);
        }
        await using var held = isHeld ? Lock(Assert.Single(Files())) : null;

        var (hasWaited, reasons) = await LookAsync(session);

        Assert.False(hasWaited);
        Assert.Equal(isHeld ? [SkipReason.HeldUnknown] : [], reasons);
    }

    /// <summary>Its owner has written the next one under another name, and ended.</summary>
    [Fact]
    public async Task A_locked_file_that_goes_makes_the_look_list_again()
    {
        await CreateAsync();
        (await EditAsync(titles: "one")).Dispose();
        var file = Assert.Single(Files());
        await using var held = Lock(file);
        var os = new HookedTraits
        {
            BeforeOpen = path =>
            {
                if (path == file && File.Exists(file))
                {
                    File.Move(file, Path.Combine(RecoveryPath, new string('b', 32) + ".kdbx"));
                }
            },
        };
        using var session = await OpenAsync(services: With(os));

        using var found = await RingAsync(UnsavedVersions.FindAsync(session, Cancel));

        Assert.Single(found.Versions);
        Assert.Empty(found.Skipped);
    }

    /// <summary>
    /// A window of this process takes the file of another database during the look. That is no other process,
    /// so nothing is told.
    /// </summary>
    [Fact]
    public async Task A_locked_file_that_this_process_takes_is_not_told()
    {
        await CreateAsync();
        var otherPath = Folder.File("other.kdbx");
        await CreateAsync(otherPath);
        await using var held = Lock(Orphan('a', otherPath));
        using var session = await OpenAsync();
        RecoverySlot? taken = null;
        Reader.BeforeFits = () =>
        {
            Reader.BeforeFits = null;
            held.Dispose();
            taken = Recovery.Take(Assert.Single(Recovery.FindOrphans().Files), out _);
        };

        var (_, reasons) = await LookAsync(session);

        Assert.NotNull(taken);
        taken.Dispose();
        Assert.Empty(reasons);
    }

    /// <summary>
    /// Each locked file counts as one start, also one that cannot be read and is tried in each round. Past the
    /// limit none is opened, and it is told as before.
    /// </summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public async Task Locked_files_count_once_for_the_limit(int more, bool isReadableLater)
    {
        await CreateAsync();
        var otherPath = Folder.File("other.kdbx");
        await CreateAsync(otherPath);
        Directory.CreateDirectory(RecoveryPath);
        var locks = new List<FileStream>();
        string? unreadable = Path.Combine(RecoveryPath, $"{0:x32}.kdbx");
        for (var i = 0; i < UnsavedSearch.MostStarts + more; i++)
        {
            var file = Path.Combine(RecoveryPath, $"{i:x32}.kdbx");
            File.Copy(otherPath, file);
            // The newest are judged first.
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-i));
            locks.Add(Lock(file));
        }
        var os = new HookedTraits
        {
            BeforeOpen = path =>
            {
                if (path == unreadable)
                {
                    unreadable = isReadableLater ? null : unreadable;
                    throw new IOException("mock");
                }
            },
        };
        using var session = await OpenAsync(services: With(os));

        using var found = await RingAsync(UnsavedVersions.FindAsync(session, Cancel));

        locks.ForEach(each => each.Dispose());
        Assert.Equal(
            UnsavedSearch.MostStarts - (isReadableLater ? 0 : 1),
            found.Skipped.Count(each => each.Reason == SkipReason.HeldUnknown)
        );
        Assert.Equal(
            (isReadableLater ? 0 : 1) + more,
            found.Skipped.Count(each => each.Reason == SkipReason.InUse)
        );
    }

    /// <summary>Tells whether a look waits before it ends, and what it leaves out.</summary>
    private async Task<(bool HasWaited, SkipReason[] Reasons)> LookAsync(DatabaseSession session)
    {
        var search = UnsavedVersions.FindAsync(session, Cancel);
        await Wait.Until(() => search.IsCompleted || Clock.Waiting > 0);
        var hasWaited = !search.IsCompleted;
        using var found = await RingAsync(search);
        Assert.Empty(found.Versions);
        return (hasWaited, [.. found.Skipped.Select(each => each.Reason)]);
    }

    /// <summary>Holds the lock of a recovery file as another process does.</summary>
    private static FileStream Lock(string file) =>
        File.Open(
            Path.ChangeExtension(file, ".lock"),
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None
        );
}

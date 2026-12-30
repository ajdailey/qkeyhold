using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>When a session writes its recovery file, and what is in it.</summary>
public sealed class RecoveryFileTests : RecoveryTest
{
    [Fact]
    public async Task Edits_of_a_killed_session_are_found_and_saved()
    {
        await CreateAsync();
        (await EditAsync(titles: ["one", "two"])).Dispose();

        using (var session = await OpenAsync())
        {
            using var version = await OneAsync(session);
            Assert.True(version.IsRecovery);
            Assert.True(version.IsBasedOnPresent);
            Assert.Equal("mock.kdbx", version.Source!.Name);
            Assert.InRange(DateTime.UtcNow - version.Written, TimeSpan.Zero, TimeSpan.FromHours(1));
            using var recovered = Opened(await UnsavedVersions.OpenAsync(session, version, Cancel));

            Assert.True(recovered.HasUnsavedChanges);
            Assert.Equal(["one", "two"], Titles(recovered));
            Assert.Single(Files());
            Assert.IsType<SaveResult.Saved>(await recovered.SaveAsync(false, Cancel));
        }

        Assert.Empty(Everything());
        using var again = await OpenAsync();
        Assert.Equal(["one", "two"], Titles(again));
        Assert.Equal(0, again.Database.Header.Minor);
    }

    [Fact]
    public async Task Without_an_edit_there_is_no_file()
    {
        await CreateAsync();
        using var session = await OpenAsync();

        Assert.Equal(RecoveryResult.NotNeeded, session.WriteRecovery(Cancel));
        Assert.Empty(Everything());
        AddEntry(session, "one");
        Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
        Assert.Equal(RecoveryResult.NotNeeded, session.WriteRecovery(Cancel));
        AddEntry(session, "two");
        Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
        Assert.Single(Files());
    }

    /// <summary>The bytes outside of the encryption tell nothing about the user.</summary>
    [Fact]
    public async Task No_place_and_no_title_stand_outside_of_the_encryption()
    {
        await CreateAsync();
        using var session = await EditAsync(titles: "mock title");

        var path = Assert.Single(Files());
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(path));

        Assert.Matches("^[0-9a-f]{32}$", Path.GetFileNameWithoutExtension(path));
        Assert.DoesNotContain("mock", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("QKeyhold", text, StringComparison.OrdinalIgnoreCase);
        using var file = File.OpenRead(path);
        var header = Assert.IsType<InspectResult.Header>(Reader.Inspect(file, Cancel)).Value;
        Assert.Equal((4, 1), (header.Major, header.Minor));
        Assert.Equal(session.Database.Header.KeyDerivation, header.KeyDerivation);
    }

    /// <summary>No key derivation runs, but everything random is new.</summary>
    [Fact]
    public async Task Two_writes_share_the_salt_only()
    {
        await CreateAsync();
        Writer.BeforeKey = () => Assert.Fail("A key was derived.");
        using var session = await EditAsync(titles: "one");
        var first = File.ReadAllBytes(Files()[0]);
        AddEntry(session, "two");
        session.WriteRecovery(Cancel);
        var second = File.ReadAllBytes(Files()[0]);

        Assert.False(first.AsSpan(^256..).SequenceEqual(second.AsSpan(^256..)));
        Assert.Equal(
            [
                ["one", "two"],
            ],
            await AfterAsync(session)
        );
    }

    /// <summary>The time of the injected clock decides, and a session that ends ends the loop.</summary>
    [Fact]
    public async Task The_file_is_written_at_each_interval()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        var results = new List<RecoveryResult>();
        var run = session.RunRecoveryAsync(results.Add, Cancel);
        AddEntry(session, "one");
        await RingAsync(1);
        Assert.Equal([RecoveryResult.Written], results);
        await RingAsync(1);
        // The second time nothing was due.
        Assert.Equal([RecoveryResult.Written], results);
        AddEntry(session, "two");
        Clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Single(results);
        Clock.Advance(TimeSpan.FromSeconds(1));
        await Wait.Until(() => results.Count == 2);

        session.Dispose();

        await run.Bounded();

        async Task RingAsync(int waiting)
        {
            await Wait.Until(() => Clock.Waiting == waiting);
            Clock.Advance(TimeSpan.FromMinutes(1));
            await Wait.Until(() => Clock.Waiting == waiting);
        }
    }

    /// <summary>An edit waits for the copy in memory, not for the write.</summary>
    [Fact]
    public async Task An_edit_goes_on_during_the_write()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        AddEntry(session, "one");
        Writer.Before = () =>
        {
            Writer.Before = null;
            AddEntry(session, "two");
            // Another write at once is refused.
            Assert.Equal(RecoveryResult.Busy, session.WriteRecovery(Cancel));
        };

        Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));

        Assert.True(session.NeedsRecovery);
        var bytes = File.ReadAllBytes(Files()[0]);
        Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
        Assert.NotEqual(bytes, File.ReadAllBytes(Files()[0]));
        Assert.Equal(
            [
                ["one", "two"],
            ],
            await AfterAsync(session)
        );
    }

    /// <summary>The earlier file is better than none.</summary>
    [Theory]
    [InlineData(WriteFailure.Canceled, RecoveryResult.Ended)]
    [InlineData(WriteFailure.Full, RecoveryResult.DiskFull)]
    [InlineData(WriteFailure.Drive, RecoveryResult.Failed)]
    [InlineData(WriteFailure.Closed, RecoveryResult.Ended)]
    [InlineData(WriteFailure.Refused, RecoveryResult.Refused)]
    public async Task A_write_that_fails_leaves_the_earlier_file(
        WriteFailure failure,
        RecoveryResult expected
    )
    {
        await CreateAsync();
        using var session = await EditAsync(titles: "one");
        AddEntry(session, "two");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        Writer.Before = () =>
        {
            switch (failure)
            {
                case WriteFailure.Canceled:
                    stop.Cancel();
                    break;
                case WriteFailure.Closed:
                    session.Dispose();
                    break;
                case WriteFailure.Refused:
                    Writer.Refusal = WriteError.TooLarge;
                    break;
                case WriteFailure.Drive:
                    throw new IOException("mock");
                default:
                    throw new IOException(
                        "mock",
                        OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28
                    );
            }
        };

        Assert.Equal(expected, session.WriteRecovery(stop.Token));

        (Writer.Before, Writer.Refusal) = (null, null);
        Assert.Single(Everything(), path => !path.EndsWith(".lock", StringComparison.Ordinal));
        Assert.Equal(
            [
                ["one"],
            ],
            await AfterAsync(session)
        );
    }

    /// <summary>
    /// Nothing at the file system fails, but the folder cannot be made: a file has its name.
    /// </summary>
    [Fact]
    public async Task Without_a_folder_the_result_says_so()
    {
        await CreateAsync();
        File.WriteAllText(RecoveryPath, "");
        using var session = await OpenAsync();
        AddEntry(session, "one");

        Assert.Equal(RecoveryResult.Failed, session.WriteRecovery(Cancel));
        Assert.Equal(new LockResult.Lost(RecoveryResult.Failed), await session.LockAsync());
        using var off = await OpenAsync(services: Services with { Recovery = null });
        AddEntry(off, "one");
        Assert.Equal(RecoveryResult.Off, off.WriteRecovery(Cancel));
        await off.RunRecoveryAsync(_ => { }, Cancel).Bounded();
    }

    /// <summary>The same database can be open twice, and each session has its own edits.</summary>
    [Fact]
    public async Task Two_sessions_have_two_files_and_neither_takes_the_others()
    {
        await CreateAsync();
        using var first = await EditAsync(titles: "one");
        using var second = await EditAsync(titles: "two");
        Assert.Equal(2, Files().Length);
        Assert.Equal([SkipReason.OtherSession], await SkippedAsync(second));

        first.Dispose();

        using var version = await OneAsync(second);
        using var recovered = Opened(await UnsavedVersions.OpenAsync(second, version, Cancel));
        Assert.Equal(["one"], Titles(recovered));
        // The new session has the file, so a third one does not get it.
        Assert.Equal([SkipReason.OtherSession], await SkippedAsync(second));
        Assert.IsType<SaveResult.Saved>(await second.SaveAsync(false, Cancel));
        Assert.Single(Files());
        Assert.Equal(new SaveResult.Changed(false), await recovered.SaveAsync(false, Cancel));
        Assert.Single(Files());
    }

    /// <summary>The recovery file is needed most when the drive of the database was pulled out.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_file_is_written_without_the_drive_of_the_database(bool isPortable)
    {
        var home = Folder.File("home");
        Directory.CreateDirectory(home);
        var path = Path.Combine(home, "mock.kdbx");
        await CreateAsync(path);
        var store = new LocalStore(
            new DatabaseBackups(
                new BackupSettings(Folder.File("data"), 5, isPortable),
                OsTraits.Current,
                NullLogger.Instance
            ),
            OsTraits.Current,
            NullLogger.Instance
        );
        var place = store.Refer(path, Folder.Path);
        using (var session = await OpenAsync(at: place, services: Services with { Store = store }))
        {
            AddEntry(session, "one");
            Directory.Move(home, Folder.File("away"));

            Assert.Equal(new LockResult.Kept(), await session.LockAsync());
        }
        Directory.Move(Folder.File("away"), home);

        using var next = await OpenAsync(at: place, services: Services with { Store = store });
        using var version = await OneAsync(next);
        Assert.Equal("mock.kdbx", version.Source!.Name);
        Assert.True(version.IsBasedOnPresent);
    }

    /// <summary>What nobody could read back would be of no use, so it goes with the discarded edits.</summary>
    [Fact]
    public async Task Discarded_edits_are_not_offered()
    {
        await CreateAsync();
        var session = await EditAsync(titles: "one");

        Assert.True(await session.DiscardAsync());

        Assert.Empty(Everything());
        await Assert.ThrowsAsync<ObjectDisposedException>(session.DiscardAsync);
        await Assert.ThrowsAsync<ObjectDisposedException>(session.LockAsync);
    }

    /// <summary>A file cannot be given up during its write, so the end of the write does it.</summary>
    [Fact]
    public async Task Edits_discarded_during_a_write_are_not_offered()
    {
        await CreateAsync();
        var session = await EditAsync(titles: "one");
        AddEntry(session, "two");
        Task<bool>? discarded = null;
        Writer.After = () => discarded = session.DiscardAsync();

        Assert.Equal(RecoveryResult.Ended, session.WriteRecovery(Cancel));

        Assert.True(await RingAsync(discarded!));
        Assert.Empty(Everything());
    }

    [Fact]
    public async Task KDBX_3_is_recovered_as_it_was_and_asks_before_it_is_converted()
    {
        File.WriteAllBytes(FilePath, Fixture.Read("keepass-31-aes-aeskdf-password.kdbx"));
        using (var session = await OpenAsync())
        {
            AddEntry(session, "recovered");
            Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
        }
        using var next = await OpenAsync();
        using var version = await OneAsync(next);
        using var recovered = Opened(await UnsavedVersions.OpenAsync(next, version, Cancel));

        Assert.Equal(3, recovered.Database.Header.Major);
        Assert.Equal(
            new SaveResult.Failed(SaveError.Refused, WriteError.OldVersion),
            await recovered.SaveAsync(false, Cancel)
        );
        Assert.IsType<SaveResult.Saved>(await recovered.SaveAsync(true, Cancel));
        Assert.True(Assert.Single(Store.ListBackups(recovered.Reference)).IsOldFormat);
        Assert.Empty(Files());
    }

    private async Task<string[][]> AfterAsync(DatabaseSession session)
    {
        Writer.BeforeKey = null;
        session.Dispose();
        return await FindAsync();
    }
}

/// <summary>What ends the write of a recovery file.</summary>
public enum WriteFailure
{
    /// <summary>The caller.</summary>
    Canceled,

    /// <summary>The drive is full.</summary>
    Full,

    /// <summary>The drive fails.</summary>
    Drive,

    /// <summary>The end of the session.</summary>
    Closed,

    /// <summary>The writer, after it wrote a part.</summary>
    Refused,
}

using System.Security.Cryptography;
using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>That a session takes nothing for kept that the drive does not have in its present state.</summary>
public sealed class RecoveryStateTests : RecoveryTest
{
    /// <summary>How somebody else can take a recovery file away.</summary>
    public enum Loss
    {
        FileDeleted,
        FileReplaced,
        LockDeleted,
        LockReplaced,
        FolderReplaced,
        FolderDeleted,
    }

    public static TheoryData<Loss, bool> Losses =>
        new MatrixTheoryData<Loss, bool>(Enum.GetValues<Loss>(), [false, true]);

    /// <summary>The edits did not change, so only a look at the drive tells.</summary>
    [Theory]
    [MemberData(nameof(Losses))]
    public async Task A_file_that_is_lost_is_written_again(Loss loss, bool atLock)
    {
        // Windows does not let anybody delete a lock that is held, or the folder with it.
        Assert.SkipWhen(
            OperatingSystem.IsWindows() && loss is not (Loss.FileDeleted or Loss.FileReplaced),
            "Windows keeps an open file."
        );
        await CreateAsync();
        var session = await EditAsync(titles: "one");
        Assert.Equal(RecoveryResult.NotNeeded, session.WriteRecovery(Cancel));
        Lose(loss);

        if (atLock)
        {
            Assert.Equal(new LockResult.Kept(), await session.LockAsync().Bounded());
        }
        else
        {
            Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
            Assert.Equal(RecoveryResult.NotNeeded, session.WriteRecovery(Cancel));
            session.Dispose();
        }

        using var next = await OpenAsync();
        using var found = await UnsavedVersions.FindAsync(next, Cancel);
        Assert.NotEmpty(found.Versions);
        using var recovered = Opened(
            await UnsavedVersions.OpenAsync(next, found.Versions[0], Cancel)
        );
        Assert.Equal(["one"], Titles(recovered));
    }

    /// <summary>What another program put there can have other edits.</summary>
    [Fact]
    public async Task A_file_that_was_replaced_is_not_removed_by_a_save()
    {
        await CreateAsync();
        using var session = await EditAsync(titles: "one");
        Lose(Loss.FileReplaced);

        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        Assert.Equal("another", File.ReadAllText(Assert.Single(Files())));
    }

    /// <summary>The next save of the recovered edits would ask about a change that nobody made.</summary>
    [Fact]
    public async Task A_file_written_during_a_save_names_the_new_version_afterwards()
    {
        await CreateAsync();
        var store = new LateStore(Store);
        var session = await OpenAsync(services: Services with { Store = store });
        AddEntry(session, "one");
        store.AfterSave = () =>
        {
            AddEntry(session, "two");
            Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
        };
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
        Assert.Equal(new LockResult.Kept(), await session.LockAsync());

        using var next = await OpenAsync();
        using var version = await OneAsync(next);
        Assert.True(version.IsBasedOnPresent);
        using var recovered = Opened(await UnsavedVersions.OpenAsync(next, version, Cancel));
        Assert.IsType<SaveResult.Saved>(await recovered.SaveAsync(false, Cancel));
        Assert.Empty(Files());
    }

    /// <summary>
    /// Nobody knows which password the database has, so the edits have to open with the one that turns out.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task While_a_new_key_is_open_the_edits_open_with_each(bool isInPlace)
    {
        await CreateAsync();
        var store = new DoubtfulStore(Store) { Saves = isInPlace };
        var session = await EditAsync(Services with { Store = store }, "one");
        await ChangeKeyAsync<SaveResult.Unknown>(session);
        AddEntry(session, "two");

        Assert.Equal(new LockResult.Kept(), await session.LockAsync());

        Assert.Equal(2, Files().Length);
        // The other file is that of another key.
        Assert.Equal(
            [
                ["one", "two"],
            ],
            await FindAsync(isInPlace ? Other : Fixture.Password)
        );
        // The version in it is that of the same key.
        using var next = await OpenAsync(isInPlace ? Other : Fixture.Password);
        using var version = await OneAsync(next);
        Assert.True(version.IsBasedOnPresent);
    }

    /// <summary>One of the two files failed: with the wrong password the edits are gone.</summary>
    [Fact]
    public async Task With_one_of_two_files_the_edits_are_kept_in_part()
    {
        await CreateAsync();
        var session = await EditAsync(
            Services with
            {
                Store = new DoubtfulStore(Store) { Saves = true },
            },
            "one"
        );
        Writer.Before = null;
        var writes = 0;
        await ChangeKeyAsync<SaveResult.Unknown>(session, () =>
            Writer.Before = () =>
            {
                // The first is the save itself.
                if (++writes > 1)
                {
                    throw new IOException("mock");
                }
            }
        );

        Assert.Equal(
            RecoveryResult.Failed,
            Assert.IsType<LockResult.KeptInPart>(await session.LockAsync()).Reason
        );
    }

    /// <summary>The file with the key that is out is removed, and the other has the present state.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Once_the_key_is_known_one_file_stays(bool isInPlace)
    {
        await CreateAsync();
        var store = new DoubtfulStore(Store) { Saves = isInPlace };
        using var session = await EditAsync(Services with { Store = store }, "one");
        var old = session.State.Key;
        DerivedKey? key = null;
        Writer.AfterKey = made => key = made;
        await ChangeKeyAsync<SaveResult.Unknown>(session);
        AddEntry(session, "two");
        Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
        Assert.Equal(2, Files().Length);
        store.IsAway = false;

        await session.SettleAsync(Cancel);

        Assert.Equal((isInPlace, !isInPlace), (IsCleared(old), IsCleared(key!)));
        Assert.Single(Files());
        Assert.Equal(RecoveryResult.NotNeeded, session.WriteRecovery(Cancel));
        session.Dispose();
        Assert.False(await OpensAsync(isInPlace ? Fixture.Password : Other));
        Assert.True(await OpensAsync(isInPlace ? Other : Fixture.Password));
    }

    /// <summary>The key of the recovered database is the old one, and so is its time.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_change_of_the_key_that_fails_leaves_its_time_in_no_file(
        bool isUnknown,
        bool editsLater
    )
    {
        await CreateAsync();
        var before = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        using (var first = await OpenAsync())
        {
            first.Database.KeyChanged = before;
            Assert.IsType<SaveResult.Saved>(await first.SaveAsync(false, Cancel));
        }
        var store = new DoubtfulStore(Store) { Fails = !isUnknown };
        var session = await EditAsync(Services with { Store = store }, "one");
        store.Meanwhile = () =>
        {
            Clock.Advance(TimeSpan.FromHours(1));
            AddEntry(session, "two");
            Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
        };
        using (var other = new SecretText(Other))
        {
            await session.ChangeKeyAsync(other, null, null, false, Cancel);
        }
        if (!isUnknown)
        {
            Assert.Equal(before, session.Database.KeyChanged);
        }
        if (editsLater)
        {
            AddEntry(session, "three");
            Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
        }

        session.Dispose();

        using var next = await OpenAsync();
        using var version = await OneAsync(next);
        using var recovered = Opened(await UnsavedVersions.OpenAsync(next, version, Cancel));
        Assert.Equal(editsLater ? 3 : 2, Titles(recovered).Length);
        Assert.Equal(before, recovered.Database.KeyChanged);
    }

    /// <summary>The key was changed while the file was written, so its key is cleared.</summary>
    [Fact]
    public async Task A_write_that_loses_its_key_is_tried_again_with_the_new_one()
    {
        await CreateAsync();
        var session = await EditAsync(titles: "one");
        AddEntry(session, "two");
        Task? changed = null;
        var key = session.State.Key;
        Writer.Before = () =>
        {
            // The save writes through the same hook.
            Writer.Before = null;
            changed = Task.Run(() => ChangeKeyAsync<SaveResult.Saved>(session), Cancel);
            Assert.True(SpinWait.SpinUntil(() => session.State.Key != key, TestSettings.Bound));
        };

        Assert.Equal(RecoveryResult.Busy, session.WriteRecovery(Cancel));

        // The change itself waits for the turn.
        while (!changed!.IsCompleted)
        {
            await Wait.Until(() => Clock.Waiting > 0 || changed.IsCompleted);
            Clock.Advance(TimeSpan.FromMilliseconds(10));
        }
        await changed;
        Assert.Empty(Files());
        AddEntry(session, "three");
        Assert.Equal(new LockResult.Kept(), await session.LockAsync());
        Assert.Single(await FindAsync(Other));
    }

    /// <summary>
    /// The first failure says that the drive is full. exFAT on macOS answers each later write with another
    /// one, which must not take its place.
    /// </summary>
    [Fact]
    public async Task A_full_drive_is_told_and_nothing_is_written_after_it()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        // Of several blocks, so that one write of the compressor meets the failure more than once.
        var database = (KdbxDatabase)session.Database;
        var editor = Mock.Editor(database);
        var entry = Mock.Entry(editor, database.Root.Group, ("Title", "one", false));
        Mock.Attach(editor, entry, "mock", RandomNumberGenerator.GetBytes(3 << 20));
        List<FullDrive> drives = [];
        Writer.Wrap = file =>
        {
            drives.Add(new FullDrive(file));
            return drives[^1];
        };

        Assert.Equal(RecoveryResult.DiskFull, session.WriteRecovery(Cancel));
        Assert.Equal(
            new SaveResult.Failed(SaveError.DiskFull),
            await session.SaveAsync(false, Cancel)
        );

        Assert.Equal([1, 1], drives.Select(drive => drive.Failures));
        Writer.Wrap = null;
        Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
    }

    /// <summary>What .NET throws when the system limits the size of a file, and without memory.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_limit_of_the_system_is_a_result(bool isMemory)
    {
        await CreateAsync();
        var session = await OpenAsync();
        AddEntry(session, "one");
        Writer.Before = () =>
            throw (
                isMemory
                    ? new InsufficientMemoryException()
                    : new ArgumentOutOfRangeException(nameof(isMemory))
            );

        Assert.Equal(RecoveryResult.Failed, session.WriteRecovery(Cancel));
        Assert.Equal(new LockResult.Lost(RecoveryResult.Failed), await session.LockAsync());
    }

    /// <summary>Another session can have the place by then. It finds the same content as the database.</summary>
    [Fact]
    public async Task A_save_that_ends_after_the_session_leaves_the_file_alone()
    {
        await CreateAsync();
        var store = new LateStore(Store);
        var session = await EditAsync(Services with { Store = store }, "one");
        store.AfterSave = session.Dispose;

        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        Assert.Single(Files());
        Assert.Equal(RecoveryResult.Ended, session.WriteRecovery(Cancel));
        Assert.Empty(await FindAsync());
        Assert.Empty(Files());
    }

    /// <summary>The time in a note orders the versions, and anybody with the key can write one.</summary>
    [Theory]
    [InlineData("-1")]
    [InlineData("3155378975999999999")]
    [InlineData("3155378976000000000")]
    [InlineData("99999999999999999999")]
    [InlineData("x")]
    public async Task A_time_outside_of_the_calendar_is_none(string ticks)
    {
        await CreateAsync();
        using var session = await OpenAsync();
        AddEntry(session, "one");
        Directory.CreateDirectory(RecoveryPath);
        var path = Path.Combine(RecoveryPath, $"{new string('a', 32)}.kdbx");
        using (var file = File.Create(path))
        using (var copy = session.Database.Snapshot(Encoding.UTF8.GetBytes(ticks + "\n"))!)
        {
            Writer.Write(copy, file, session.State.Key, true, Cancel);
        }

        using var version = await OneAsync(session);

        Assert.Equal(
            ticks == "3155378975999999999" ? DateTime.MaxValue : File.GetLastWriteTimeUtc(path),
            version.Written
        );
    }

    private void Lose(Loss loss)
    {
        var file = Assert.Single(Files());
        var held = Path.ChangeExtension(file, ".lock");
        switch (loss)
        {
            case Loss.FileDeleted:
                File.Delete(file);
                break;
            case Loss.FileReplaced:
                File.Delete(file);
                File.WriteAllText(file, "another");
                break;
            case Loss.LockDeleted:
                File.Delete(held);
                break;
            case Loss.LockReplaced:
                // Beside the old one first, or the drive can give its number again.
                File.WriteAllText(held + "2", "");
                File.Move(held + "2", held, overwrite: true);
                break;
            case Loss.FolderReplaced:
                var away = Folder.File("away");
                Directory.Move(RecoveryPath, away);
                Directory.CreateDirectory(RecoveryPath);
                File.Copy(Path.Combine(away, Path.GetFileName(file)), file);
                File.WriteAllText(held, "");
                break;
            default:
                Directory.Delete(RecoveryPath, recursive: true);
                break;
        }
    }

    private static async Task ChangeKeyAsync<T>(DatabaseSession session, Action? before = null)
        where T : SaveResult
    {
        using var other = new SecretText(Other);
        before?.Invoke();
        var changed = await session.ChangeKeyAsync(other, null, null, false, Cancel);
        Assert.IsType<T>(Assert.IsType<KeyChangeResult.Done>(changed).Save);
    }

    /// <summary>A store that does not know how a save ended, as when its drive goes.</summary>
    private sealed class DoubtfulStore(LocalStore store) : PassThroughStore(store)
    {
        /// <summary>Whether the new version is in place.</summary>
        internal bool Saves { get; init; }

        /// <summary>Whether the save knows that it failed.</summary>
        internal bool Fails { get; init; }
        internal bool IsAway { get; set; }
        internal Action? Meanwhile { get; set; }

        public override async Task<VersionResult> LookAsync(
            DatabaseReference database,
            IReadOnlyList<DatabaseStamp> versions,
            CancellationToken cancel
        ) =>
            IsAway
                ? new VersionResult.Unreadable()
                : await base.LookAsync(database, versions, cancel);

        public override async Task<SaveResult> SaveAsync(
            DatabaseReference database,
            IStoredContent content,
            DatabaseStamp? basedOn,
            CancellationToken cancel
        )
        {
            IsAway = !Fails;
            if (Saves)
            {
                var saved = (SaveResult.Saved)
                    await base.SaveAsync(database, content, basedOn, cancel);
                Meanwhile?.Invoke();
                return new SaveResult.Unknown(saved.Stamp, null);
            }
            using var nowhere = new MemoryStream();
            content.Write(nowhere, cancel);
            nowhere.Position = 0;
            Assert.Null(await content.CheckAsync(nowhere, cancel));
            Meanwhile?.Invoke();
            return Fails
                ? new SaveResult.Failed(SaveError.Failed)
                : new SaveResult.Unknown(store.UnknownVersion(database), null);
        }
    }

    /// <summary>A drive with room for the header only.</summary>
    private sealed class FullDrive(Stream file) : MemoryStream
    {
        private long _length;

        internal int Failures { get; private set; }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            _length += buffer.Length;
            if (_length > 400)
            {
                var full = OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28;
                // The second is EINVAL.
                throw new IOException("mock", Failures++ == 0 ? full : 22);
            }
            file.Write(buffer);
        }

        public override void Write(byte[] buffer, int offset, int count) =>
            Write(buffer.AsSpan(offset, count));

        public override void Flush() => file.Flush();
    }
}

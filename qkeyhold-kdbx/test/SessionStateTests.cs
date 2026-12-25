using QKeyhold.Core.Databases;
using QKeyhold.Core.IO;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>What a session knows about its file: the key, the version and the unsaved edits.</summary>
public sealed class SessionStateTests : SessionTest
{
    /// <summary>The file a user can choose as a key file by mistake.</summary>
    public enum KeySource
    {
        Itself,
        Link,
        Backup,
        Another,
        Kdb,
    }

    /// <summary>Each save gives it another content, so the key would be gone with the next one.</summary>
    [Theory]
    [InlineData(KeySource.Itself)]
    [InlineData(KeySource.Link)]
    [InlineData(KeySource.Backup)]
    [InlineData(KeySource.Another)]
    [InlineData(KeySource.Kdb)]
    public async Task A_database_does_not_become_a_key_file(KeySource source)
    {
        await CreateAsync();
        using var session = await OpenAsync();
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
        var path = source switch
        {
            KeySource.Itself => FilePath,
            KeySource.Backup => Store.ListBackups(session.Reference)[0].Path,
            _ => Folder.File("chosen"),
        };
        switch (source)
        {
            case KeySource.Link:
                Links.ToFile(path, FilePath);
                break;
            case KeySource.Another:
                await CreateAsync(path);
                break;
            case KeySource.Kdb:
                File.WriteAllBytes(path, [3, 0xD9, 0xA2, 0x9A, 0x65, 0xFB, 0x4B, 0xB5, 0, 0]);
                break;
        }
        var before = File.ReadAllBytes(FilePath);
        var keyFile = new SteadyFile(path, 1 << 20, OsTraits.Current);
        using var password = new SecretText(Other);

        Assert.IsType<KeyChangeResult.KeyFileIsDatabase>(
            await session.ChangeKeyAsync(password, keyFile, null, false, Cancel)
        );
        Assert.IsType<KeyChangeResult.KeyFileIsDatabase>(
            await session.ChangeCostAsync(password, keyFile, Cheap, false, Cancel)
        );
        var created = await TryCreateAsync(password, keyFile, Folder.File("new.kdbx"));

        Assert.IsType<KeyChangeResult.KeyFileIsDatabase>(
            Assert.IsType<CreateResult.NoKey>(created).Reason
        );
        Assert.Equal(before, File.ReadAllBytes(FilePath));
        Assert.False(File.Exists(Folder.File("new.kdbx")));
    }

    /// <summary>Other programs allow such a key file, so there are databases that have one.</summary>
    [Fact]
    public async Task A_database_with_another_one_as_key_file_opens_and_is_saved()
    {
        await CreateAsync(KeyPath);
        using (var bytes = new SecretBytes(File.ReadAllBytes(KeyPath)))
        using (var credentials = new DatabaseCredentials(null, bytes))
        using (
            var key = Assert
                .IsType<DeriveResult.Derived>(Writer.DeriveKey(credentials, Cheap, Cancel))
                .Key
        )
        using (var database = Mock.New())
        using (var file = File.Create(FilePath))
        {
            Assert.IsType<WriteResult.Written>(Writer.Write(database, file, key, false, Cancel));
        }

        using var session = Assert
            .IsType<SessionResult.Opened>(
                await DatabaseSession.OpenAsync(
                    Services,
                    Store.Refer(FilePath, Folder.Path),
                    null,
                    KeyFile(),
                    KeyDerivationLimits.Default,
                    Cancel
                )
            )
            .Session;

        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
    }

    [Fact]
    public async Task A_key_file_above_the_limit_is_refused_whatever_the_caller_allows()
    {
        using (var file = File.Create(KeyPath))
        {
            file.SetLength(DatabaseSession.LongestKeyFile + 1);
        }

        var created = await TryCreateAsync(
            null,
            new SteadyFile(KeyPath, int.MaxValue / 2, OsTraits.Current)
        );

        Assert.IsType<KeyChangeResult.NoKeyFile>(Assert.IsType<CreateResult.NoKey>(created).Reason);
    }

    /// <summary>The user could never open the new database.</summary>
    [Fact]
    public async Task A_new_database_is_proven_with_the_key_file_as_it_stands()
    {
        File.WriteAllText(KeyPath, "mock key file");
        using var password = new SecretText(Fixture.Password);
        Writer.Before = () => File.WriteAllText(KeyPath, "another");

        Assert.Equal(
            new CreateResult.NotSaved(new SaveResult.Failed(SaveError.KeyFileChanged)),
            await TryCreateAsync(password, KeyFile())
        );

        Assert.Equal([KeyPath], Directory.GetFiles(Folder.Path));
        Writer.Before = null;
        using var session = Assert
            .IsType<CreateResult.Created>(await TryCreateAsync(password, KeyFile()))
            .Session;
        Assert.False(session.HasUnsavedChanges);
        using var again = await OpenAsync(keyFile: KeyFile());
        Assert.Equal(
            new CreateResult.NotSaved(new SaveResult.Failed(SaveError.Exists)),
            await TryCreateAsync(password, KeyFile())
        );
    }

    /// <summary>An edit is in the file, or refused, or counts as unsaved.</summary>
    [Theory]
    [InlineData(SaveStep.Created, true, false)]
    [InlineData(SaveStep.Written, false, false)]
    [InlineData(SaveStep.Flushed, false, false)]
    [InlineData(SaveStep.Checked, true, true)]
    [InlineData(SaveStep.BackedUp, true, true)]
    [InlineData(SaveStep.ComparedAgain, true, true)]
    [InlineData(SaveStep.Moved, true, true)]
    [InlineData(SaveStep.Pruned, true, true)]
    public async Task An_edit_during_a_save_is_never_lost_unseen(
        object step,
        bool isTaken,
        bool isUnsaved
    )
    {
        await CreateAsync();
        using var session = await OpenAsync();
        Assert.False(session.HasUnsavedChanges);
        AddEntry(session, "before");
        Assert.True(session.HasUnsavedChanges);
        Exception? failure = null;
        Store.Step = each =>
        {
            if (each == (SaveStep)step)
            {
                failure = Record.Exception(() => AddEntry(session, "during"));
            }
        };

        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        Store.Step = null;
        Assert.Equal(isTaken, failure is null);
        Assert.True(failure is null or InvalidOperationException, $"{failure}");
        Assert.Equal(isUnsaved, session.HasUnsavedChanges);
        Assert.Equal(
            isTaken && !isUnsaved ? ["before", "during"] : ["before"],
            await InFileAsync()
        );
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
        Assert.False(session.HasUnsavedChanges);
        Assert.Equal(isTaken ? ["before", "during"] : ["before"], await InFileAsync());

        async Task<string[]> InFileAsync()
        {
            using var again = await OpenAsync();
            return Titles(again);
        }
    }

    [Fact]
    public async Task Only_a_change_in_the_database_is_unsaved()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        var database = (KdbxDatabase)session.Database;
        var editor = Mock.Editor(database);
        var stranger = new KdbxEntry();

        Assert.Throws<EditException>(() => editor.Delete(stranger));
        Assert.False(editor.EmptyBin());
        Assert.False(session.HasUnsavedChanges);

        AddEntry(session, "one");
        Assert.IsType<SaveResult.Saved>(
            await session.SaveCopyAsync(Store.Refer("copy.kdbx", Folder.Path), false, Cancel)
        );
        Assert.True(session.HasUnsavedChanges);

        // A save that fails lets edits in again.
        Reader.Before = () => new OpenResult.Refused(DatabaseError.DamagedContent);
        Assert.Equal(
            new SaveResult.Failed(SaveError.Incorrect),
            await session.SaveAsync(false, Cancel)
        );
        Reader.Before = null;
        AddEntry(session, "two");
        Assert.True(session.HasUnsavedChanges);
    }

    /// <summary>The user locks the program: nothing may decrypt the database after that.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_end_of_a_session_ends_the_work_with_its_secrets(bool isInDerivation)
    {
        await CreateAsync();
        var file = File.ReadAllBytes(FilePath);
        using var session = await OpenAsync();
        var opened = Reader.Opened;
        if (isInDerivation)
        {
            Writer.BeforeKey = session.Dispose;
        }
        else
        {
            Store.Step = step =>
            {
                if (step == SaveStep.Flushed)
                {
                    session.Dispose();
                }
            };
        }
        using var password = new SecretText(Other);

        var result = await session.ChangeKeyAsync(password, null, null, false, Cancel);

        Assert.Equal(
            new KeyChangeResult.Done(new SaveResult.Failed(SaveError.Refused, WriteError.Closed)),
            result
        );
        Assert.Equal(opened, Reader.Opened);
        Assert.Equal(file, File.ReadAllBytes(FilePath));
    }

    /// <summary>A drive on the network fails during the move and answers again later.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task An_open_save_is_settled_by_the_file(bool isMade, bool hasNewKey)
    {
        await CreateAsync();
        var store = new DoubtfulStore(Store, FilePath, isMade);
        using var session = await OpenAsync(services: Services with { Store = store });
        var keyChanged = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        session.Database.KeyChanged = keyChanged;
        AddEntry(session, "one");
        using var password = new SecretText(Other);

        store.IsDown = true;
        var unknown = hasNewKey
            ? Assert
                .IsType<KeyChangeResult.Done>(
                    await session.ChangeKeyAsync(password, null, null, false, Cancel)
                )
                .Save
            : await session.SaveAsync(false, Cancel);
        Assert.Same(store.Kept, Assert.IsType<SaveResult.Unknown>(unknown).Kept);
        var file = File.ReadAllBytes(FilePath);
        // Nothing is known, so nothing is written.
        Assert.IsType<SaveResult.Unknown>(await session.SaveAsync(false, Cancel));
        Assert.Equal(unknown, await session.SettleAsync(Cancel));
        Assert.True(session.IsUnsettled);
        Assert.True(session.HasUnsavedChanges);
        Assert.Equal(file, File.ReadAllBytes(FilePath));

        store.IsDown = false;
        var settled = await session.SettleAsync(Cancel);

        Assert.Equal(isMade, settled is SaveResult.Saved);
        Assert.Equal(!isMade, settled is SaveResult.Failed { Error: SaveError.Failed });
        Assert.Equal(!isMade, session.HasUnsavedChanges);
        Assert.Null(await session.SettleAsync(Cancel));
        if (!isMade)
        {
            Assert.Equal(keyChanged, session.Database.KeyChanged);
        }
        AddEntry(session, "two");
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
        using var again = await OpenAsync(isMade && hasNewKey ? Other : Fixture.Password);
        Assert.Equal(["one", "two"], Titles(again));
    }

    /// <summary>The second password was never used, so nothing may say that it is valid.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_key_change_after_an_open_one_is_not_tried(bool isNewKey)
    {
        await CreateAsync();
        var store = new DoubtfulStore(Store, FilePath, isMade: true) { IsDown = true };
        using var session = await OpenAsync(services: Services with { Store = store });
        using var second = new SecretText(Other);
        using var third = new SecretText("mock third password");
        var unknown = Assert
            .IsType<KeyChangeResult.Done>(
                await session.ChangeKeyAsync(second, null, null, false, Cancel)
            )
            .Save;

        Assert.Equal(new KeyChangeResult.Unsettled(unknown), await ChangeAsync());

        var written = File.ReadAllBytes(FilePath);
        store.IsDown = false;
        File.WriteAllText(FilePath, "theirs");
        Assert.Equal(
            new KeyChangeResult.Unsettled(new SaveResult.Changed(false)),
            await ChangeAsync()
        );
        File.WriteAllBytes(FilePath, written);
        Assert.IsType<SaveResult.Saved>(await session.SettleAsync(Cancel));
        using var again = await OpenAsync(Other);

        async Task<KeyChangeResult> ChangeAsync() =>
            isNewKey
                ? await session.ChangeKeyAsync(third, null, null, false, Cancel)
                : await session.ChangeCostAsync(third, null, Cheap, false, Cancel);
    }

    [Fact]
    public async Task An_open_save_never_replaces_a_third_version()
    {
        await CreateAsync();
        var store = new DoubtfulStore(Store, FilePath, isMade: true) { IsDown = true };
        using var session = await OpenAsync(services: Services with { Store = store });
        Assert.IsType<SaveResult.Unknown>(await session.SaveAsync(false, Cancel));
        // Without an edit: whether the file has the database is what nobody knows.
        Assert.True(session.HasUnsavedChanges);
        store.IsDown = false;
        File.WriteAllText(FilePath, "theirs");

        Assert.Equal(new SaveResult.Changed(false), await session.SaveAsync(false, Cancel));
        Assert.Equal("theirs", File.ReadAllText(FilePath));
        File.Delete(FilePath);
        Assert.Equal(new SaveResult.Changed(true), await session.SaveAsync(false, Cancel));
        Assert.True(session.IsUnsettled);
    }

    /// <summary>The key that waits for the file is cleared with the session.</summary>
    [Fact]
    public async Task An_open_key_is_cleared_with_the_session()
    {
        await CreateAsync();
        var store = new DoubtfulStore(Store, FilePath, isMade: true) { IsDown = true };
        using var session = await OpenAsync(services: Services with { Store = store });
        using var password = new SecretText(Other);
        var bytes = new List<byte[]>();
        SecretBytes.Made.Value = bytes.Add;
        await session.ChangeKeyAsync(password, null, null, false, Cancel);
        Assert.Contains(bytes, each => each.AsSpan().ContainsAnyExcept((byte)0));

        session.Dispose();

        Assert.All(bytes, each => Assert.False(each.AsSpan().ContainsAnyExcept((byte)0)));
    }

    /// <summary>A defect of the writer that changes a setting and reports what it wrote.</summary>
    [Theory]
    [InlineData(DatabaseCipher.ChaCha20, true, 1)]
    [InlineData(DatabaseCipher.Aes256, false, 1)]
    [InlineData(DatabaseCipher.Aes256, true, 0)]
    public async Task A_file_with_other_settings_is_not_saved(
        DatabaseCipher cipher,
        bool isCompressed,
        int minor
    )
    {
        await CreateAsync();
        using var session = await OpenAsync();
        var header = session.Database.Header with
        {
            Cipher = DatabaseCipher.Aes256,
            IsCompressed = true,
            Minor = 1,
        };
        session.Database.MarkSaved(header);
        Writer.Before = () =>
            session.Database.MarkSaved(
                header with
                {
                    Cipher = cipher,
                    IsCompressed = isCompressed,
                    Minor = minor,
                }
            );

        Assert.Equal(
            new SaveResult.Failed(SaveError.Incorrect),
            await session.SaveAsync(false, Cancel)
        );
    }

    /// <summary>The file is not damaged, and the user can free memory.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_lack_of_memory_during_the_check_is_named(bool isThrown)
    {
        await CreateAsync();
        using var session = await OpenAsync();
#pragma warning disable CA2201 // What the runtime throws.
        Reader.Before = () =>
            isThrown
                ? throw new OutOfMemoryException()
                : new OpenResult.Refused(DatabaseError.NotEnoughMemory);
#pragma warning restore CA2201

        Assert.Equal(
            new SaveResult.Failed(SaveError.NotEnoughMemory),
            await session.SaveAsync(false, Cancel)
        );
    }

    /// <summary>Reports that it does not know how a save ended.</summary>
    private sealed class DoubtfulStore(LocalStore store, string path, bool isMade) : IDatabaseStore
    {
        internal bool IsDown { get; set; }

        /// <summary>Any reference; nothing opens it.</summary>
        internal DatabaseReference Kept { get; } =
            store.Refer("kept.kdbx", Path.GetDirectoryName(path)!);

        public Task<LoadResult> OpenAsync(DatabaseReference database, CancellationToken cancel) =>
            store.OpenAsync(database, cancel);

        public async Task<VersionResult> LookAsync(
            DatabaseReference database,
            IReadOnlyList<DatabaseStamp> versions,
            CancellationToken cancel
        ) =>
            IsDown
                ? new VersionResult.Unreadable()
                : await store.LookAsync(database, versions, cancel);

        public async Task<SaveResult> SaveAsync(
            DatabaseReference database,
            IStoredContent content,
            DatabaseStamp? basedOn,
            CancellationToken cancel
        )
        {
            if (!IsDown)
            {
                return await store.SaveAsync(database, content, basedOn, cancel);
            }
            var before = File.ReadAllBytes(path);
            var saved = (SaveResult.Saved)await store.SaveAsync(database, content, basedOn, cancel);
            if (!isMade)
            {
                File.WriteAllBytes(path, before);
            }
            return new SaveResult.Unknown(saved.Stamp, Kept);
        }
    }
}

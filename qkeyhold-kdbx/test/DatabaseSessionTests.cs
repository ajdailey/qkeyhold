using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Concurrency;
using QKeyhold.Core.Databases;
using QKeyhold.Core.IO;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>A session with the engine and local files, as the program uses it.</summary>
public sealed class DatabaseSessionTests : SessionTest
{
    [Fact]
    public async Task An_edit_is_saved_and_the_next_one_too()
    {
        await CreateAsync();
        using var session = await OpenAsync();

        AddEntry(session, "one");
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
        AddEntry(session, "two");
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        using var again = await OpenAsync();
        Assert.Equal(["one", "two"], Titles(again));
        Assert.Equal(2, Store.ListBackups(session.Reference).Count);
    }

    [Fact]
    public async Task A_change_of_another_program_is_not_replaced()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        using (var other = await OpenAsync())
        {
            AddEntry(other, "theirs");
            Assert.IsType<SaveResult.Saved>(await other.SaveAsync(false, Cancel));
        }
        AddEntry(session, "ours");

        Assert.Equal(new SaveResult.Changed(false), await session.SaveAsync(false, Cancel));
        Assert.Equal(new SaveResult.Changed(false), await session.SaveAsync(false, Cancel));

        using var again = await OpenAsync();
        Assert.Equal(["theirs"], Titles(again));
        Assert.Equal(["ours"], Titles(session));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_key_opens_the_database_and_the_old_one_does_not(bool hasKeyFile)
    {
        await CreateAsync();
        File.WriteAllText(KeyPath, "mock key file");
        using var session = await OpenAsync();
        session.Database.KeyChanged = null;
        var before = DateTime.UtcNow.AddSeconds(-1);
        using var password = new SecretText(Other);

        var result = await session.ChangeKeyAsync(
            password,
            hasKeyFile ? KeyFile() : null,
            null,
            false,
            Cancel
        );

        Assert.IsType<SaveResult.Saved>(Assert.IsType<KeyChangeResult.Done>(result).Save);
        Assert.Equal(Other, password.Span);
        Assert.Equal(DatabaseError.WrongKey, await RefusalAsync(Fixture.Password, null));
        if (hasKeyFile)
        {
            Assert.Equal(DatabaseError.WrongKey, await RefusalAsync(Other, null));
        }
        using var again = await OpenAsync(Other, hasKeyFile ? KeyFile() : null);
        Assert.True(again.Database.KeyChanged >= before);
        // The session goes on with the new key.
        AddEntry(session, "one");
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
        using var last = await OpenAsync(Other, hasKeyFile ? KeyFile() : null);
        Assert.Equal(["one"], Titles(last));
    }

    [Fact]
    public async Task A_new_key_that_was_not_saved_leaves_the_old_one()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        var before = session.Database.KeyChanged;
        var file = File.ReadAllBytes(FilePath);
        File.WriteAllText(FilePath, "theirs");
        using var password = new SecretText(Other);

        var result = await session.ChangeKeyAsync(password, null, null, false, Cancel);

        Assert.Equal(new KeyChangeResult.Done(new SaveResult.Changed(false)), result);
        Assert.Equal(before, session.Database.KeyChanged);
        File.WriteAllBytes(FilePath, file);
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
        using var again = await OpenAsync();
    }

    /// <summary>
    /// Another program changes the key file while the database is written: the user could never open the
    /// database with it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_key_file_that_changed_meanwhile_stops_the_save(bool isDeleted)
    {
        await CreateAsync();
        var file = File.ReadAllBytes(FilePath);
        File.WriteAllText(KeyPath, "mock key file");
        using var session = await OpenAsync();
        Writer.Before = () =>
        {
            File.Delete(KeyPath);
            if (!isDeleted)
            {
                File.WriteAllText(KeyPath, "another");
            }
        };

        var result = await session.ChangeKeyAsync(null, KeyFile(), null, false, Cancel);

        Assert.Equal(
            new KeyChangeResult.Done(new SaveResult.Failed(SaveError.KeyFileChanged)),
            result
        );
        Assert.Equal(file, File.ReadAllBytes(FilePath));
        Assert.IsType<KeyChangeResult.NoKeyFile>(
            await session.ChangeKeyAsync(
                null,
                new SteadyFile(Folder.File("missing"), 10, OsTraits.Current),
                null,
                false,
                Cancel
            )
        );
    }

    [Fact]
    public async Task Another_cost_needs_the_present_password()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        var changed = session.Database.KeyChanged;
        using var wrong = new SecretText(Other);
        using var right = new SecretText(Fixture.Password);
        var cost = new KeyDerivationCost(KeyDerivationFunction.Argon2id, 1, 1 << 16, 1);

        Assert.Equal(
            new KeyChangeResult.Refused(DatabaseError.WrongKey),
            await session.ChangeCostAsync(wrong, null, cost, false, Cancel)
        );
        var result = await session.ChangeCostAsync(right, null, cost, false, Cancel);

        Assert.IsType<SaveResult.Saved>(Assert.IsType<KeyChangeResult.Done>(result).Save);
        Assert.Equal(cost, session.Database.Header.KeyDerivation);
        using var again = await OpenAsync();
        Assert.Equal(cost, again.Database.Header.KeyDerivation);
        Assert.Equal(changed, again.Database.KeyChanged);
    }

    /// <summary>Memory and lanes mean nothing for AES-KDF, and no file has them.</summary>
    [Fact]
    public async Task A_cost_with_values_the_function_ignores_is_saved()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        using var password = new SecretText(Other);

        var result = await session.ChangeKeyAsync(
            password,
            null,
            new KeyDerivationCost(KeyDerivationFunction.AesKdf, 2, 1 << 20, 4)
            {
                Argon2Version = 0,
            },
            false,
            Cancel
        );

        Assert.IsType<SaveResult.Saved>(Assert.IsType<KeyChangeResult.Done>(result).Save);
    }

    [Fact]
    public async Task A_copy_replaces_nothing_and_the_session_keeps_its_file()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        AddEntry(session, "one");
        var copy = Store.Refer("copy.kdbx", Folder.Path);

        Assert.IsType<SaveResult.Saved>(await session.SaveCopyAsync(copy, false, Cancel));
        Assert.Equal(
            new SaveResult.Failed(SaveError.Exists),
            await session.SaveCopyAsync(copy, false, Cancel)
        );
        Assert.Equal(
            new SaveResult.Failed(SaveError.Exists),
            await session.SaveCopyAsync(session.Reference, false, Cancel)
        );

        using (var original = await OpenAsync())
        {
            Assert.Empty(Titles(original));
        }
        using (var copied = await OpenAsync(at: copy))
        {
            Assert.Equal(["one"], Titles(copied));
        }
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
    }

    [Fact]
    public async Task An_old_version_needs_consent_once_and_its_file_is_kept()
    {
        var name = Fixture.Names.First(each =>
        {
            using var file = new MemoryStream(Fixture.Read(each));
            return new KdbxReader().Inspect(file, Cancel) is InspectResult.Header({ Major: 3 })
                && OpensWithPassword(each);
        });
        var old = Fixture.Read(name);
        File.WriteAllBytes(FilePath, old);
        using var session = await OpenAsync();

        Assert.Equal(
            new SaveResult.Failed(SaveError.Refused, WriteError.OldVersion),
            await session.SaveAsync(false, Cancel)
        );
        Assert.Equal(old, File.ReadAllBytes(FilePath));
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(true, Cancel));
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        var backups = Store.ListBackups(session.Reference);
        Assert.Equal([false, true], backups.Select(each => each.IsOldFormat));
        Assert.Equal(old, File.ReadAllBytes(backups[1].Path));
        using var again = await OpenAsync();
        Assert.Equal(4, again.Database.Header.Major);
    }

    /// <summary>A defect of the writer that loses an entry.</summary>
    [Fact]
    public async Task A_file_without_the_whole_content_is_not_saved()
    {
        await CreateAsync();
        var file = File.ReadAllBytes(FilePath);
        using var session = await OpenAsync();
        AddEntry(session, "one");
        var group = ((KdbxDatabase)session.Database).Root.Group;
        var entry = group.EntryList[0];
        Writer.Before = () => group.EntryList.Clear();
        Writer.After = () => group.EntryList.Add(entry);

        Assert.Equal(
            new SaveResult.Failed(SaveError.Incorrect),
            await session.SaveAsync(false, Cancel)
        );

        Assert.Equal(file, File.ReadAllBytes(FilePath));
        Assert.Empty(Store.ListBackups(session.Reference));
        Writer.Before = Writer.After = null;
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
    }

    [Fact]
    public async Task What_does_not_open_says_why()
    {
        Assert.Equal(new SessionResult.NotLoaded(LoadError.Missing), await TryOpenAsync());
        await CreateAsync();

        using var password = new SecretText(Fixture.Password);
        Assert.IsType<SessionResult.NoKeyFile>(await TryOpenAsync(keyFile: KeyFile()));
        Assert.Equal(DatabaseError.WrongKey, await RefusalAsync(Other, null));
        Assert.IsType<OpenResult.OverLimit>(
            Assert
                .IsType<SessionResult.NotOpened>(
                    await DatabaseSession.OpenAsync(
                        Services,
                        Store.Refer(FilePath, Folder.Path),
                        password,
                        null,
                        new KeyDerivationLimits(0, 0, 0, 0),
                        Cancel
                    )
                )
                .Result
        );
    }

    [Fact]
    public async Task One_operation_at_a_time_uses_a_session()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        Exception? second = null;
        Writer.Before = () =>
            second = Record.Exception(() =>
                session.SaveAsync(false, Cancel).GetAwaiter().GetResult()
            );

        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        Assert.IsType<InvalidOperationException>(second);
    }

    /// <summary>The program locks while a save runs.</summary>
    [Theory]
    [InlineData(SaveStep.Created, false)]
    [InlineData(SaveStep.Flushed, false)]
    [InlineData(SaveStep.ComparedAgain, true)]
    public async Task A_dispose_during_a_save_leaves_a_whole_file(object step, bool isSaved)
    {
        await CreateAsync();
        var file = File.ReadAllBytes(FilePath);
        var made = new List<byte[]>();
        using var session = await OpenAsync();
        AddEntry(session, "one");
        Store.Step = each =>
        {
            if (each == (SaveStep)step)
            {
                session.Dispose();
            }
        };

        var result = await session.SaveAsync(false, Cancel);

        Store.Step = null;
        if (isSaved)
        {
            Assert.IsType<SaveResult.Saved>(result);
            using var again = await OpenAsync();
            Assert.Equal(["one"], Titles(again));
        }
        else
        {
            Assert.Equal(new SaveResult.Failed(SaveError.Refused, WriteError.Closed), result);
            Assert.Equal(file, File.ReadAllBytes(FilePath));
        }
        Assert.Equal([FilePath], Directory.GetFiles(Folder.Path));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.SaveAsync(false, Cancel));
    }

    /// <summary>The key that comes in after the end of the session is cleared like the old one.</summary>
    [Theory]
    [InlineData(Ending.Normal)]
    [InlineData(Ending.Exception)]
    [InlineData(Ending.Cancel)]
    [InlineData(Ending.Dispose)]
    public async Task Every_buffer_is_cleared(Ending ending)
    {
        await CreateAsync();
        File.Copy(Path.Combine(AppContext.BaseDirectory, "data", Fixture.KeyFile), KeyPath);
        using var password = new SecretText(Other);
        using var present = new SecretText(Fixture.Password);
        var bytes = new List<byte[]>();
        var characters = new List<char[]>();
        SecretBytes.Made.Value = bytes.Add;
        SecretCharacters.Made.Value = characters.Add;
        using var cancel = new CancellationTokenSource();
        var opened = Assert.IsType<SessionResult.Opened>(await TryOpenAsync());
        using var session = opened.Session;
        Store.Step = step =>
        {
            if (step != SaveStep.ComparedAgain)
            {
                return;
            }
            switch (ending)
            {
                case Ending.Exception:
                    throw new InvalidOperationException("mock");
                case Ending.Cancel:
                    cancel.Cancel();
                    break;
                case Ending.Dispose:
                    session.Dispose();
                    break;
            }
        };

        var failure = await Record.ExceptionAsync(() =>
            session.ChangeKeyAsync(password, KeyFile(), Cheap, false, cancel.Token)
        );

        Assert.Equal(ending is Ending.Exception or Ending.Cancel, failure is not null);
        if (ending != Ending.Dispose)
        {
            // Once more would clear a new key that came in after the first one.
            session.Dispose();
        }
        Assert.True(bytes.Count > 20, $"{bytes.Count}");
        Assert.NotEmpty(characters);
        Assert.All(bytes, each => Assert.False(each.AsSpan().ContainsAnyExcept((byte)0)));
        Assert.All(characters, each => Assert.False(each.AsSpan().ContainsAnyExcept('\0')));
        Assert.True(((KdbxDatabase)session.Database).Pool.IsCleared);
    }

    /// <summary>The program ends while a save runs on a worker.</summary>
    [Fact]
    public async Task A_shutdown_ends_a_save_before_its_move()
    {
        await CreateAsync();
        var file = File.ReadAllBytes(FilePath);
        using var session = await OpenAsync();
        using var workers = new Workers(NullLogger.Instance);
        using var reached = new SemaphoreSlim(0);
        using var goOn = new ManualResetEventSlim();
        Store.Step = step =>
        {
            if (step == SaveStep.BackedUp)
            {
                reached.Release();
                Assert.True(goOn.Wait(TestSettings.Bound));
            }
        };
        Assert.True(workers.TryStart("save", cancel => session.SaveAsync(false, cancel)));
        await reached.WaitAsync(Cancel).Bounded();

        var close = workers.CloseAsync(TestSettings.Bound);
        goOn.Set();

        Assert.Empty(await close.Bounded());
        Assert.Equal(file, File.ReadAllBytes(FilePath));
        Assert.Equal([FilePath], Directory.GetFiles(Folder.Path));
        Assert.Empty(Store.ListBackups(session.Reference));
    }

    /// <summary>How a change of the key ends.</summary>
    public enum Ending
    {
        Normal,
        Exception,
        Cancel,
        Dispose,
    }

    private static bool OpensWithPassword(string name)
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        if (Fixture.Open(Fixture.Read(name), credentials) is not OpenResult.Opened opened)
        {
            return false;
        }
        using (opened.Key)
        using (opened.Database)
        {
            return opened.Database.ReadOnlyReasons.Count == 0;
        }
    }
}

using System.Security.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Core.IO;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// The end of a session at each step of a change of the key, while the drive answers or hangs: which edits
/// the next unlock finds, and which secrets stay.
/// </summary>
public sealed class KeyChangeEndTests : RecoveryTest
{
    /// <summary>How far the change is when the end comes.</summary>
    public enum Stage
    {
        /// <summary>The key exists, and nothing is written with it.</summary>
        Derived,

        /// <summary>The new version was read back, and edits are let in again.</summary>
        Checked,
        BackedUp,
        Moved,

        /// <summary>The session knows the new key, and writes the recovery file with it.</summary>
        Noted,
    }

    public enum Ending
    {
        Lock,
        Dispose,
        Discard,
    }

    public static TheoryData<Stage, Ending, bool> Cases =>
        new MatrixTheoryData<Stage, Ending, bool>(
            Enum.GetValues<Stage>(),
            Enum.GetValues<Ending>(),
            [false, true]
        );

    private readonly List<byte[]> _made = [];
    private readonly List<byte[]> _secrets = [];
    private readonly List<KdbxDatabase> _opened = [];

    /// <summary>
    /// A result that says so is true with the password the database has at the end. No key, no key file and no
    /// value outlasts the limit, also while the drive hangs.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task No_edit_and_no_key_is_forgotten(Stage step, Ending ending, bool hangs)
    {
        await CreateAsync();
        File.WriteAllBytes(KeyPath, RandomNumberGenerator.GetBytes(40));
        _secrets.Add(File.ReadAllBytes(KeyPath));
        Reader.After = opened => _opened.Add((KdbxDatabase)opened.Database);
        SecretBytes.Made.Value = bytes =>
        {
            lock (_made)
            {
                _made.Add(bytes);
            }
        };
        using var stop = new CancellationTokenSource();
        var rings = RingAsync(stop.Token);
        var session = await OpenAsync();
        Note(session.State.Key);
        AddEntry(session, "title one");
        Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
        List<string> done = ["title one"];
        using var inside = new ManualResetEventSlim();
        using var goesOn = new ManualResetEventSlim();
        Hook(step, session, done, () =>
        {
            inside.Set();
            Assert.True(goesOn.Wait(TestSettings.Bound, Cancel));
        });

#pragma warning disable CA2025 // Both are awaited below.
        var change = Task.Run(() => ChangeAsync(session), Cancel);
        Assert.True(inside.Wait(TestSettings.Bound, Cancel));
        var locked = Task.Run(() => EndAsync(session, ending), Cancel);
#pragma warning restore CA2025
        await Wait.Until(() => session.State.Ending.IsCancellationRequested);
        if (!hangs)
        {
            goesOn.Set();
        }
        else if (ending == Ending.Lock)
        {
            // Its first write is over, or waits for the one that hangs.
            await Wait.Until(() => step == Stage.Noted || Files().Length == 2);
            await Wait.Until(() => Clock.Waiting > 0);
        }
        if (hangs)
        {
            await RingLimitAsync(locked);
        }
        var result = await locked.Bounded();
        if (hangs)
        {
            AssertCleared();
            goesOn.Set();
        }
        var saved = await change.Bounded();
        await stop.CancelAsync();
        await rings;
        AssertCleared();
        SecretBytes.Made.Value = null;

        // The change came to its end once it was checked, whoever ended the session.
        var isChanged = saved is SaveResult.Saved;
        Assert.True(isChanged || step == Stage.Derived, $"{saved}");
        var (found, files) = await TitlesAsync(isChanged);
        if (result is LockResult.Kept or LockResult.Complete)
        {
            Assert.Empty(done.Except(found));
        }
        if (ending == Ending.Lock && step != Stage.Noted)
        {
            // The first write of the lock had every edit.
            Assert.True(result is LockResult.Kept or LockResult.Complete, $"{result}");
        }
        if (ending == Ending.Lock && hangs && step == Stage.Noted)
        {
            // The only write that could have the last edit hangs.
            Assert.Equal(new LockResult.Lost(RecoveryResult.Ended), result);
        }
        Assert.True(ending != Ending.Discard || files == 0, $"{files} files after a discard.");
    }

    /// <summary>The state clears a key that is derived too late, and no save starts with it.</summary>
    [Fact]
    public async Task A_key_that_comes_after_the_end_is_cleared()
    {
        await CreateAsync();
        var session = await OpenAsync();
        DerivedKey? late = null;
        Writer.AfterKey = key =>
        {
            late = key;
            session.Dispose();
        };
        var writes = 0;
        Writer.Before = () => writes++;
        using var other = new SecretText(Other);

        var changed = await session.ChangeKeyAsync(other, null, null, false, Cancel);

        Assert.IsType<SaveResult.Failed>(Assert.IsType<KeyChangeResult.Done>(changed).Save);
        Assert.True(IsCleared(late!));
        Assert.Equal(0, writes);
    }

    /// <summary>An operation can come to its secret while the session ends.</summary>
    [Fact]
    public async Task What_is_held_after_the_end_is_cleared()
    {
        await CreateAsync();
        var session = await OpenAsync();
        session.Dispose();
        SecretBytes.Made.Value = _made.Add;
        using var late = new SecretBytes("mock"u8);
        SecretBytes.Made.Value = null;

        Assert.Throws<ObjectDisposedException>(() => session.State.Hold(late));

        Assert.Equal(new byte[4], Assert.Single(_made));
    }

    /// <summary>A comparison that meets a cleared value has to know that the session has ended.</summary>
    [Fact]
    public async Task The_end_is_known_before_anything_is_cleared()
    {
        await CreateAsync();
        var session = await OpenAsync();
        var key = session.State.Key;
        bool? isKnown = null;
        using var secret = new Acting(() =>
            isKnown ??= session.State.Closed.IsCancellationRequested
        );
        using var held = session.State.Hold(secret);

        session.Dispose();

        Assert.True(isKnown);
        Assert.True(IsCleared(key));
    }

    /// <summary>The key file is cleared in the middle of the check, which then finds another key.</summary>
    [Fact]
    public async Task An_end_during_the_check_is_no_error_of_the_file()
    {
        await CreateAsync();
        var session = await OpenAsync();
        Reader.Before = () =>
        {
            session.Dispose();
            return new OpenResult.Refused(DatabaseError.WrongKey);
        };
        using var other = new SecretText(Other);

        var changed = await session.ChangeKeyAsync(other, null, null, false, Cancel);

        Assert.Equal(
            new SaveResult.Failed(SaveError.Refused, WriteError.Closed),
            Assert.IsType<KeyChangeResult.Done>(changed).Save
        );
    }

    /// <summary>Such a file would open with a password that never became valid.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_change_that_fails_leaves_no_file_with_the_new_key(bool isCanceled)
    {
        await CreateAsync();
        using var session = await EditAsync(titles: "one");
        using var stop = new CancellationTokenSource();
        DerivedKey? key = null;
        Writer.AfterKey = made => key = made;
        Store.Step = step =>
        {
            if (step == SaveStep.Checked)
            {
                AddEntry(session, "two");
                Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
                Assert.Equal(2, Files().Length);
                if (!isCanceled)
                {
                    throw new IOException("mock");
                }
                stop.Cancel();
            }
        };
        using var other = new SecretText(Other);

        if (isCanceled)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                session.ChangeKeyAsync(other, null, null, false, stop.Token)
            );
        }
        else
        {
            var changed = await session.ChangeKeyAsync(other, null, null, false, stop.Token);
            Assert.IsType<SaveResult.Failed>(Assert.IsType<KeyChangeResult.Done>(changed).Save);
        }

        Assert.True(IsCleared(key!));
        Assert.Single(Files());
        session.Dispose();
        Assert.Equal(["one", "two"], Assert.Single(await FindAsync()));
    }

    /// <summary>Hangs or ends the change at a step. An edit follows the check, as the save lets it in.</summary>
    private void Hook(Stage step, DatabaseSession session, List<string> done, Action act)
    {
        void Edit()
        {
            AddEntry(session, "title two");
            done.Add("title two");
        }

        switch (step)
        {
            case Stage.Derived:
                Writer.Before = () =>
                {
                    Writer.Before = null;
                    act();
                };
                break;
            case Stage.Noted:
                Store.Step = at =>
                {
                    if (at == SaveStep.Pruned)
                    {
                        Edit();
                        Writer.Before = () =>
                        {
                            Writer.Before = null;
                            act();
                        };
                    }
                };
                break;
            default:
                Store.Step = at =>
                {
                    if (at == SaveStep.Checked)
                    {
                        Edit();
                    }
                    if (at.ToString() == step.ToString())
                    {
                        act();
                    }
                };
                break;
        }
        Writer.AfterKey = Note;
    }

    private void Note(DerivedKey key) => _secrets.Add(key.Key.Span.ToArray());

    private async Task<SaveResult> ChangeAsync(DatabaseSession session)
    {
        using var other = new SecretText(Other);
        var changed = await session.ChangeKeyAsync(other, KeyFile(), null, false, Cancel);
        return Assert.IsType<KeyChangeResult.Done>(changed).Save;
    }

    private static async Task<LockResult?> EndAsync(DatabaseSession session, Ending ending)
    {
        switch (ending)
        {
            case Ending.Lock:
                return await session.LockAsync();
            case Ending.Dispose:
                session.Dispose();
                return null;
            default:
                await session.DiscardAsync();
                return null;
        }
    }

    /// <summary>Every buffer that code of the program made is looked at, not only the keys themselves.</summary>
    private void AssertCleared()
    {
        lock (_made)
        {
            Assert.NotEmpty(_made);
            // The key file and both keys.
            Assert.Equal(3, _secrets.Count);
            Assert.DoesNotContain(_made, bytes =>
                _secrets.Exists(secret => bytes.AsSpan().IndexOf(secret) >= 0)
            );
        }
        Assert.All(_opened, database => Assert.True(database.IsClosed));
    }

    /// <summary>What the next unlock has or finds, and how many recovery files there are.</summary>
    private async Task<(IReadOnlyList<string> Titles, int Files)> TitlesAsync(bool isChanged)
    {
        (Writer.Before, Store.Step, Reader.After) = (null, null, null);
        var files = Files().Length;
        SteadyFile? keyFile = isChanged ? KeyFile() : null;
        using var next = await OpenAsync(isChanged ? Other : Fixture.Password, keyFile);
        using var found = await UnsavedVersions.FindAsync(next, Cancel).Bounded();
        Assert.Empty(found.Skipped);
        List<string> titles = [.. Titles(next)];
        foreach (var version in found.Versions)
        {
            using var opened = Opened(await UnsavedVersions.OpenAsync(next, version, Cancel));
            titles.AddRange(Titles(opened));
        }
        return (titles, files);
    }

    private async Task RingLimitAsync(Task ended)
    {
        while (!ended.IsCompleted)
        {
            Clock.Advance(TimeSpan.FromSeconds(4));
            await Task.Yield();
        }
    }

    /// <summary>Rings short waits, and never the limit.</summary>
    private async Task RingAsync(CancellationToken cancel)
    {
        while (!cancel.IsCancellationRequested)
        {
            await Task.Yield();
            Clock.RingUpTo(TimeSpan.FromMilliseconds(100));
        }
    }

    private sealed class Acting(Action act) : IDisposable
    {
        public void Dispose() => act();
    }
}

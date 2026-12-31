using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// Merges with a file that has another password, or the same one with a new salt: what the user is told, which
/// of the two the database has afterwards, and that a lock keeps the edits for both.
/// </summary>
public sealed class SessionMergeKeyTests : SessionMergeTest
{
    /// <summary>KeePass and KeePassXC make a new salt with each save.</summary>
    [Fact]
    public async Task The_same_password_with_a_new_salt_is_no_other_key()
    {
        using var session = await ConflictAsync(Fixture.Password);

        Assert.Equal(
            new MergeResult.NeedsKey(DatabaseError.WrongKey),
            await TryPlanAsync(session, null)
        );
        var merge = await PlanAsync(session, Fixture.Password);
        Assert.False(merge.HasOtherKey);
        Assert.Equal(
            MergeOutcome.Applied,
            await session.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
        );

        // The file has another key all the same, and the next unlock uses that.
        Assert.Equal(new LockResult.Kept(), await session.LockAsync());
        Assert.Equal(["theirs", "ours"], Assert.Single(await FindAsync()));
    }

    /// <summary>The user keeps the password of the session or takes that of the file.</summary>
    [Theory]
    [InlineData(MergeSide.Open)]
    [InlineData(MergeSide.Other)]
    public async Task The_chosen_password_opens_the_file_after_the_save(MergeSide key)
    {
        using var session = await ConflictAsync(Other);
        session.Database.KeyChanged = Early;
        var own = session.State.Key;
        var merge = await PlanAsync(session, Other);
        Assert.True(merge.HasOtherKey);
        var theirs = merge.FileKey!;

        Assert.Equal(MergeOutcome.Applied, await session.ApplyMergeAsync(merge, key, Cancel));

        Assert.Same(key == MergeSide.Open ? own : theirs.Key, session.State.Key);
        Assert.Equal(key == MergeSide.Open ? Early : theirs.Changed, session.Database.KeyChanged);
        Assert.Equal(key == MergeSide.Other, IsCleared(own));
        Assert.False(IsCleared(theirs.Key));
        Assert.True(session.HasUnsavedChanges);
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        var (valid, invalid) =
            key == MergeSide.Open ? (Fixture.Password, Other) : (Other, Fixture.Password);
        using var again = await OpenAsync(valid);
        Assert.Equal(["theirs", "ours"], Titles(again));
        Assert.Equal(DatabaseError.WrongKey, await RefusalAsync(invalid, null));
        // The key of the file before that save is of no use any more.
        Assert.Equal(key == MergeSide.Open, IsCleared(theirs.Key));
        Assert.Single(session.State.Targets);
        Assert.Empty(Files());
    }

    /// <summary>The edits are found with the password that opens the file, and with the chosen one.</summary>
    [Theory]
    [InlineData(MergeSide.Open)]
    [InlineData(MergeSide.Other)]
    public async Task A_lock_before_the_save_keeps_the_edits_for_the_file(MergeSide key)
    {
        var session = await ConflictAsync(Other);
        // Two changes in the same second would have the same time.
        session.Database.KeyChanged = Early;
        var merge = await PlanAsync(session, Other);
        var changed = merge.FileKey!.Changed;
        await session.ApplyMergeAsync(merge, key, Cancel);
        var keys = session.State.Targets.Select(target => target.Key).ToList();
        Assert.Equal(key == MergeSide.Open ? 2 : 1, keys.Count);

        Assert.Equal(new LockResult.Kept(), await session.LockAsync());

        Assert.All(keys, each => Assert.True(IsCleared(each)));
        Assert.Equal(DatabaseError.WrongKey, await RefusalAsync(Fixture.Password, null));
        Assert.Equal(["theirs", "ours"], Assert.Single(await FindAsync(Other)));
        using var next = await OpenAsync(Other);
        var version = await OneAsync(next);
        Assert.True(version.IsBasedOnPresent);
        using (var recovered = Opened(await UnsavedVersions.OpenAsync(next, version, Cancel)))
        {
            // It has the password of the file, so it has that time too.
            Assert.Equal(changed, recovered.Database.KeyChanged);
            Assert.IsType<SaveResult.Saved>(await recovered.SaveAsync(false, Cancel));
        }
        if (key == MergeSide.Open)
        {
            using var own = Opened(await OpenOrphanAsync(Fixture.Password));
            Assert.Equal(["theirs", "ours"], Titles(own));
        }
    }

    /// <summary>The content is the same, but the password of the session does not open the file.</summary>
    [Theory]
    [InlineData(MergeSide.Open)]
    [InlineData(MergeSide.Other)]
    public async Task An_empty_plan_with_another_password_is_unsaved(MergeSide key)
    {
        await CreateAsync();
        using var session = await OpenAsync();
        await ChangeAsync(Other, title: null);
        var merge = await PlanAsync(session, Other);
        Assert.True(merge.IsEmpty);

        Assert.Equal(MergeOutcome.Applied, await session.ApplyMergeAsync(merge, key, Cancel));

        Assert.True(session.HasUnsavedChanges);
        Assert.Equal(new LockResult.Kept(), await session.LockAsync());
        // The file has all of it, so the next unlock asks nothing.
        Assert.Empty(await FindAsync(Other));
    }

    /// <summary>The other program saves once more: its key is known, so nobody asks again.</summary>
    [Fact]
    public async Task A_second_merge_knows_the_key_of_the_file()
    {
        using var session = await ConflictAsync(Other);
        await session.ApplyMergeAsync(await PlanAsync(session, Other), MergeSide.Open, Cancel);
        var first = session.State.FileKey!.Key;
        using (var other = await OpenAsync(Other))
        {
            AddEntry(other, "third");
            Assert.IsType<SaveResult.Saved>(await other.SaveAsync(false, Cancel));
        }

        var merge = await PlanAsync(session, null);

        Assert.True(merge.HasOtherKey);
        Assert.Equal(
            MergeOutcome.Applied,
            await session.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
        );
        Assert.Equal(["theirs", "third", "ours"], Titles(session));
        Assert.Equal(2, session.State.Targets.Count);
        Assert.True(IsCleared(first));
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
        using var again = await OpenAsync();
        Assert.Equal(["theirs", "third", "ours"], Titles(again));
    }

    /// <summary>A save after the merge fails, and the file still has its own key.</summary>
    [Fact]
    public async Task A_failed_save_leaves_both_keys_for_a_lock()
    {
        var session = await ConflictAsync(Other);
        await session.ApplyMergeAsync(await PlanAsync(session, Other), MergeSide.Open, Cancel);
        Writer.Refusal = WriteError.TooLarge;
        Assert.IsType<SaveResult.Failed>(await session.SaveAsync(false, Cancel));
        Writer.Refusal = null;

        Assert.Equal(new LockResult.Kept(), await session.LockAsync());

        Assert.Single(await FindAsync(Other));
    }

    /// <summary>A plan that is given up clears the key it read, and one that is used leaves it.</summary>
    [Fact]
    public async Task A_plan_that_is_given_up_clears_the_key_of_the_file()
    {
        using var session = await ConflictAsync(Other);
        var merge = await PlanAsync(session, Other);
        var key = merge.FileKey!.Key;

        merge.Dispose();

        Assert.True(IsCleared(key));
        Assert.False(IsCleared(session.State.Key));
        Assert.Single(session.State.Targets);
    }

    /// <summary>The user answers nothing, and the session locks itself.</summary>
    [Fact]
    public async Task The_end_clears_the_key_of_a_plan_that_waits()
    {
        var session = await ConflictAsync(Other);
        var merge = await PlanAsync(session, Other);

        session.Dispose();

        Assert.True(IsCleared(merge.FileKey!.Key));
    }

    /// <summary>Another thread ended the session between the change and the new base.</summary>
    [Theory]
    [InlineData(MergeSide.Open)]
    [InlineData(MergeSide.Other)]
    public async Task A_key_that_comes_after_the_end_is_cleared(MergeSide side)
    {
        await CreateAsync();
        var session = await OpenAsync();
        var stamp = session.State.Stamp!;
        using var key = Saved.Key(Other);
        session.Dispose();

        session.State.Rebase(stamp, new SessionFileKey(key, null, true), side);

        Assert.True(IsCleared(key));
    }

    /// <summary>
    /// The second key derivation finds no memory. Nobody knows then whether the password is another one, so
    /// the user is not asked to choose.
    /// </summary>
    [Fact]
    public async Task A_check_of_the_password_that_fails_says_nothing_about_it()
    {
        using var session = await ConflictAsync(Fixture.Password);
        OpenResult.Opened? read = null;
        Reader.After = opened => read = opened;
        Reader.CheckFailure = _ => DatabaseError.NotEnoughMemory;

        Assert.Equal(
            new MergeResult.NotOpened(new OpenResult.Refused(DatabaseError.NotEnoughMemory)),
            await TryPlanAsync(session, Fixture.Password)
        );

        Assert.True(((KdbxDatabase)read!.Database).IsClosed);
        Assert.True(IsCleared(read.Key));
        Reader.CheckFailure = null;
        using var merge = await PlanAsync(session, Fixture.Password);
        Assert.False(merge.HasOtherKey);
    }

    /// <summary>There is no plan, so nobody else can clear what was read for it.</summary>
    [Theory]
    [InlineData("refused")]
    [InlineData("failed")]
    [InlineData("canceled")]
    public async Task Without_a_plan_the_key_of_the_file_is_cleared(string end)
    {
        using var session = await ConflictAsync(Other);
        OpenResult.Opened? read = null;
        using var cancel = new CancellationTokenSource();
        Reader.After = opened => read = opened;
        Merger.Before = other =>
        {
            switch (end)
            {
                case "refused":
                    var root = ((KdbxDatabase)other).Root.Group;
                    root.GroupList.Add(new KdbxGroup { Id = root.Id });
                    break;
                case "failed":
                    throw new InvalidDataException("mock");
                default:
                    cancel.Cancel();
                    break;
            }
        };
        MergeResult? result = null;
        var thrown = await Record.ExceptionAsync(async () =>
            result = await TryPlanAsync(session, Other, cancel.Token)
        );

        Assert.Equal(end == "refused", thrown is null);
        Assert.Equal(
            end == "refused" ? new MergeResult.Refused(MergeRefusal.RepeatedId) : null,
            result
        );
        Assert.True(((KdbxDatabase)read!.Database).IsClosed);
        Assert.True(IsCleared(read.Key));
        Assert.False(IsCleared(session.State.Key));
    }

    /// <summary>The file still has the key of the session, so its password needs no second derivation.</summary>
    [Fact]
    public async Task The_password_is_not_checked_when_the_key_is_the_same()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        using (var other = await OpenAsync())
        {
            AddEntry(other, "theirs");
            await other.SaveAsync(false, Cancel);
        }
        Reader.BeforeCheck = () => Assert.Fail("A derivation takes seconds.");

        using var merge = await PlanAsync(session, Fixture.Password);

        Assert.False(merge.HasOtherKey);
        Assert.Null(merge.FileKey);
    }

    /// <summary>A window closes the plan on another thread while the merge runs.</summary>
    [Theory]
    [InlineData(MergeSide.Open, false, false)]
    [InlineData(MergeSide.Open, false, true)]
    [InlineData(MergeSide.Open, true, false)]
    [InlineData(MergeSide.Open, true, true)]
    [InlineData(MergeSide.Other, false, false)]
    [InlineData(MergeSide.Other, false, true)]
    [InlineData(MergeSide.Other, true, false)]
    [InlineData(MergeSide.Other, true, true)]
    public async Task A_dispose_during_the_merge_stops_it_or_comes_too_late(
        MergeSide key,
        bool isEmpty,
        bool isLate
    )
    {
        await CreateAsync();
        var session = await OpenAsync();
        await ChangeAsync(Other, isEmpty ? null : "theirs");
        var merge = await PlanAsync(session, Other);
        Assert.Equal(isEmpty, merge.IsEmpty);
        var (own, theirs) = (session.State.Key, merge.FileKey!.Key);
        var dispose = () => Task.Run(merge.Dispose).Wait(TestSettings.Bound);
        if (isLate)
        {
            Merger.BeforeAdopt = () => Assert.True(dispose());
            Assert.Equal(MergeOutcome.Applied, await session.ApplyMergeAsync(merge, key, Cancel));
        }
        else
        {
            Merger.BeforeApply = () => Assert.True(dispose());
            await Assert.ThrowsAsync<ObjectDisposedException>(() =>
                session.ApplyMergeAsync(merge, key, Cancel)
            );
        }

        Assert.Equal(isLate, !IsCleared(theirs));
        Assert.Equal(isLate && key == MergeSide.Other, IsCleared(own));
        Assert.All(session.State.Targets, target => Assert.False(IsCleared(target.Key)));
        Assert.Equal(isLate && !isEmpty ? ["theirs"] : [], Titles(session));
        Assert.Equal(isLate, session.HasUnsavedChanges);
        if (isLate)
        {
            Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
            using var again = await OpenAsync(key == MergeSide.Open ? Fixture.Password : Other);
            Assert.Equal(isEmpty ? [] : ["theirs"], Titles(again));
        }
        Assert.Equal(new LockResult.Complete(), await session.LockAsync());
    }

    /// <summary>The key belongs to the plan again when the merge changed nothing.</summary>
    [Fact]
    public async Task A_merge_that_does_not_happen_leaves_the_key_to_the_plan()
    {
        using var session = await ConflictAsync(Other);
        var merge = await PlanAsync(session, Other);
        AddEntry(session, "later");

        Assert.Equal(
            MergeOutcome.Outdated,
            await session.ApplyMergeAsync(merge, MergeSide.Other, Cancel)
        );

        Assert.False(IsCleared(merge.FileKey!.Key));
        merge.Dispose();
        Assert.True(IsCleared(merge.FileKey!.Key));
        Assert.False(IsCleared(session.State.Key));
    }

    /// <summary>The user put a recovery file in the place of the database.</summary>
    [Fact]
    public async Task The_note_of_a_recovery_file_is_not_merged()
    {
        await CreateAsync();
        using (var first = await EditAsync(titles: "theirs"))
        {
            File.Copy(Files()[0], Folder.File("kept"));
        }
        using var session = await OpenAsync();
        File.Copy(Folder.File("kept"), FilePath, overwrite: true);

        await session.ApplyMergeAsync(await PlanAsync(session, null), MergeSide.Open, Cancel);

        Assert.Equal(["theirs"], Titles(session));
        Assert.Empty(((KdbxDatabase)session.Database).Meta.CustomData?.Items ?? []);
    }

    /// <summary>The cost goes with the password, or stays with it.</summary>
    [Theory]
    [InlineData(MergeSide.Open)]
    [InlineData(MergeSide.Other)]
    public async Task The_cost_of_the_chosen_key_is_saved(MergeSide key)
    {
        await CreateAsync();
        using var session = await OpenAsync();
        var cost = Cheap with { Passes = 7 };
        using (var other = await OpenAsync())
        using (var password = new SecretText(Other))
        {
            AddEntry(other, "theirs");
            await other.ChangeKeyAsync(password, null, cost, false, Cancel);
        }
        var merge = await PlanAsync(session, Other);
        Assert.Contains(merge.Settings, each => each.Kind == MergeSettingKind.Encryption);

        await session.ApplyMergeAsync(merge, key, Cancel);
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        using var again = await OpenAsync(key == MergeSide.Open ? Fixture.Password : Other);
        Assert.Equal(key == MergeSide.Open ? Cheap : cost, again.Database.Header.KeyDerivation);
    }
}

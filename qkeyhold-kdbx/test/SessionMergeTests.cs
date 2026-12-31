using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>Merges the version another program saved, and saves the result.</summary>
public sealed class SessionMergeTests : RecoveryTest
{
    /// <summary>The save asks, the user merges, and the next save stores both without another question.</summary>
    [Fact]
    public async Task A_save_after_the_merge_has_the_edits_of_both()
    {
        using var session = await ConflictAsync();
        var theirs = File.ReadAllBytes(FilePath);
        Assert.Equal(new SaveResult.Changed(false), await session.SaveAsync(false, Cancel));
        KdbxDatabase? read = null;
        Merger.Before = other => read = (KdbxDatabase)other;

        var merge = await PlanAsync(session);

        Assert.Equal(["Added", "Added"], merge.Items.Select(item => $"{item.Kind}"));
        Assert.False(merge.HasOtherKey);
        Assert.False(merge.HasOtherRoot);
        Assert.Equal(["ours"], Titles(session));
        Assert.Equal(
            MergeOutcome.Applied,
            await session.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
        );
        Assert.True(read!.IsClosed);
        Assert.Equal(["theirs", "ours"], Titles(session));
        Assert.True(session.HasUnsavedChanges);
        Assert.IsType<VersionResult.Found>(await session.LookAsync(Cancel));

        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        Assert.False(session.HasUnsavedChanges);
        using var again = await OpenAsync();
        Assert.Equal(["theirs", "ours"], Titles(again));
        // The version it replaced was that of the other program.
        Assert.Equal(theirs, File.ReadAllBytes(Store.ListBackups(session.Reference)[0].Path));
    }

    [Fact]
    public async Task A_third_version_is_asked_about_again()
    {
        using var session = await ConflictAsync();
        await ApplyAsync(session);
        await SaveOtherAsync("third");

        Assert.Equal(new SaveResult.Changed(false), await session.SaveAsync(false, Cancel));

        await ApplyAsync(session);
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
        Assert.Equal(["theirs", "third", "ours"], Titles(session));
    }

    [Fact]
    public async Task A_plan_is_outdated_once_the_file_has_a_third_version()
    {
        using var session = await ConflictAsync();
        using var merge = await PlanAsync(session);
        await SaveOtherAsync("third");

        Assert.Equal(
            MergeOutcome.Outdated,
            await session.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
        );

        Assert.Equal(["ours"], Titles(session));
        Assert.Equal(new SaveResult.Changed(false), await session.SaveAsync(false, Cancel));
    }

    [Fact]
    public async Task A_plan_is_outdated_after_an_edit()
    {
        using var session = await ConflictAsync();
        using var merge = await PlanAsync(session);
        AddEntry(session, "late");

        Assert.Equal(
            MergeOutcome.Outdated,
            await session.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
        );

        Assert.Equal(["ours", "late"], Titles(session));
    }

    /// <summary>The plan is as good as before once the drive is back.</summary>
    [Fact]
    public async Task A_plan_waits_for_a_drive_that_is_away()
    {
        await CreateAsync();
        var store = new DoubtfulStore(Store, FilePath, isMade: true);
        using var session = await OpenAsync(services: Services with { Store = store });
        await SaveOtherAsync("theirs");
        using var merge = await PlanAsync(session);
        store.IsDown = true;

        Assert.Equal(
            MergeOutcome.Unreadable,
            await session.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
        );

        Assert.Empty(Titles(session));
        store.IsDown = false;
        Assert.Equal(
            MergeOutcome.Applied,
            await session.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
        );
        Assert.Equal(["theirs"], Titles(session));
    }

    [Fact]
    public async Task There_is_nothing_to_merge_without_another_version()
    {
        await CreateAsync();
        using var session = await EditAsync(titles: "ours");

        Assert.IsType<MergeResult.Unchanged>(await TryPlanAsync(session));

        File.Delete(FilePath);
        Assert.Equal(new MergeResult.NotLoaded(LoadError.Missing), await TryPlanAsync(session));
    }

    /// <summary>Another program saved the database again and changed nothing.</summary>
    [Fact]
    public async Task A_version_with_the_same_content_is_no_unsaved_edit()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        using (var other = await OpenAsync())
        {
            Assert.IsType<SaveResult.Saved>(await other.SaveAsync(false, Cancel));
        }
        var merge = await PlanAsync(session);

        Assert.True(merge.IsEmpty);
        Assert.Equal(
            MergeOutcome.Applied,
            await session.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
        );

        Assert.False(session.HasUnsavedChanges);
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
    }

    /// <summary>The file went back to an older copy, so nothing on the drive has what is open.</summary>
    [Fact]
    public async Task What_the_other_version_lacks_is_unsaved_again()
    {
        await CreateAsync();
        var old = File.ReadAllBytes(FilePath);
        using var session = await OpenAsync();
        AddEntry(session, "ours");
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
        File.WriteAllBytes(FilePath, old);
        var merge = await PlanAsync(session);
        Assert.False(merge.ChangesDatabase);

        Assert.Equal(
            MergeOutcome.Applied,
            await session.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
        );

        Assert.True(session.HasUnsavedChanges);
        Assert.True(session.NeedsRecovery);
        Assert.Equal(new LockResult.Kept(), await session.LockAsync());
    }

    /// <summary>The recovery file has the result and the version it is based on, so its save asks nothing.</summary>
    [Fact]
    public async Task A_lock_after_the_merge_keeps_it_as_an_edit()
    {
        var session = await ConflictAsync();
        await ApplyAsync(session);

        Assert.Equal(new LockResult.Kept(), await session.LockAsync());

        using var next = await OpenAsync();
        var version = await OneAsync(next);
        Assert.True(version.IsBasedOnPresent);
        using var recovered = Opened(await UnsavedVersions.OpenAsync(next, version, Cancel));
        Assert.Equal(["theirs", "ours"], Titles(recovered));
        Assert.IsType<SaveResult.Saved>(await recovered.SaveAsync(false, Cancel));
    }

    /// <summary>A copy between the new content and the new stamp would overwrite the other version later.</summary>
    [Fact]
    public async Task No_recovery_file_is_made_in_the_middle_of_the_change()
    {
        using var session = await ConflictAsync();
        var merge = await PlanAsync(session);
        RecoveryResult? result = null;
        Merger.BeforeAdopt = () => result = session.WriteRecovery(Cancel);

        Assert.Equal(
            MergeOutcome.Applied,
            await session.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
        );

        Assert.Equal(RecoveryResult.Busy, result);
        Assert.Equal(RecoveryResult.Written, session.WriteRecovery(Cancel));
    }

    /// <summary>The password of the file was changed there. The session keeps its own and says so.</summary>
    [Fact]
    public async Task A_file_with_another_password_asks_for_it_and_gets_the_old_one_back()
    {
        using var session = await ConflictAsync();
        using (var other = await OpenAsync())
        using (var password = new SecretText(Other))
        {
            Assert.IsType<KeyChangeResult.Done>(
                await other.ChangeKeyAsync(password, null, null, false, Cancel)
            );
        }

        Assert.Equal(new MergeResult.NeedsKey(DatabaseError.WrongKey), await TryPlanAsync(session));
        Assert.Equal(
            new MergeResult.NotOpened(new OpenResult.Refused(DatabaseError.WrongKey)),
            await TryPlanAsync(session, "mock-mistyped")
        );
        var merge = Assert.IsType<MergeResult.Planned>(await TryPlanAsync(session, Other)).Merge;
        Assert.True(merge.HasOtherKey);
        Assert.Equal(
            MergeOutcome.Applied,
            await session.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
        );
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));

        using var again = await OpenAsync();
        Assert.Equal(["theirs", "ours"], Titles(again));
        Assert.Equal(DatabaseError.WrongKey, await RefusalAsync(Other, null));
    }

    [Fact]
    public async Task A_missing_key_file_is_named()
    {
        using var session = await ConflictAsync();

        Assert.IsType<MergeResult.NoKeyFile>(
            await session.PlanMergeAsync(null, KeyFile(), KeyDerivationLimits.Default, Cancel)
        );
    }

    [Fact]
    public async Task A_version_that_cannot_be_merged_is_refused()
    {
        using var session = await ConflictAsync();
        Merger.Before = other =>
        {
            var root = ((KdbxDatabase)other).Root.Group;
            root.EntryList.Add(root.EntryList[0]);
        };

        Assert.Equal(new MergeResult.Refused(MergeRefusal.RepeatedId), await TryPlanAsync(session));
    }

    /// <summary>A save that nobody knows the end of, and then a third version: only the merge goes on.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_merge_ends_a_save_in_doubt(bool changesKey)
    {
        await CreateAsync();
        var first = File.ReadAllBytes(FilePath);
        var store = new DoubtfulStore(Store, FilePath, isMade: true) { IsDown = true };
        using var session = await OpenAsync(services: Services with { Store = store });
        AddEntry(session, "ours");
        DerivedKey? key = null;
        if (changesKey)
        {
            using var password = new SecretText(Other);
            Writer.AfterKey = made => key = made;
            await session.ChangeKeyAsync(password, null, null, false, Cancel);
        }
        else
        {
            Assert.IsType<SaveResult.Unknown>(await session.SaveAsync(false, Cancel));
        }
        Assert.True(session.IsUnsettled);
        store.IsDown = false;
        File.WriteAllBytes(FilePath, first);
        await SaveOtherAsync("theirs");

        await ApplyAsync(session);

        Assert.False(session.IsUnsettled);
        Assert.True(session.HasUnsavedChanges);
        Assert.True(key is null || IsCleared(key));
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
        using var again = await OpenAsync();
        Assert.Equal(["theirs", "ours"], Titles(again));
    }

    /// <summary>Two windows with the same database, each with edits.</summary>
    [Fact]
    public async Task Two_sessions_that_merge_in_turn_end_with_the_same()
    {
        await CreateAsync();
        using var one = await EditAsync(titles: "one");
        using var two = await OpenAsync();
        AddEntry(two, "two");
        Assert.IsType<SaveResult.Saved>(await one.SaveAsync(false, Cancel));
        await ApplyAsync(two);
        Assert.IsType<SaveResult.Saved>(await two.SaveAsync(false, Cancel));

        await ApplyAsync(one);

        Assert.Equal(["one", "two"], Titles(two));
        Assert.Equal(["one", "two"], Titles(one));
        Assert.IsType<SaveResult.Saved>(await one.SaveAsync(false, Cancel));
    }

    [Fact]
    public async Task Edits_go_on_while_the_other_version_is_read()
    {
        using var session = await ConflictAsync();
        Merger.Before = _ => AddEntry(session, "during");

        using var merge = await PlanAsync(session);

        Assert.Equal(3, merge.Items.Count);
        Assert.Equal(
            MergeOutcome.Applied,
            await session.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
        );
        Assert.Equal(["theirs", "ours", "during"], Titles(session));
    }

    /// <summary>An edit of the user takes a moment, and the plan waits for it.</summary>
    [Fact]
    public async Task A_plan_waits_for_an_edit_that_runs()
    {
        using var session = await ConflictAsync();
        var use = ((KdbxDatabase)session.Database).UseForEdit();
        var plan = Task.Run(() => TryPlanAsync(session), Cancel);
        await Wait.Until(() => Clock.Waiting > 0);
        use.Dispose();

        using var merge = Assert.IsType<MergeResult.Planned>(await RingAsync(plan)).Merge;

        Assert.Equal(2, merge.Items.Count);
    }

    [Fact]
    public async Task A_plan_belongs_to_its_session_and_to_a_merger()
    {
        using var session = await ConflictAsync();
        using var other = await OpenAsync(services: Services with { Merger = null });
        using var merge = await PlanAsync(session);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            other.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() => TryPlanAsync(other));
    }

    /// <summary>A database with the entry "ours", whose file another session gave the entry "theirs".</summary>
    private async Task<DatabaseSession> ConflictAsync()
    {
        await CreateAsync();
        var session = await OpenAsync();
        AddEntry(session, "ours");
        await SaveOtherAsync("theirs");
        return session;
    }

    private async Task SaveOtherAsync(string title)
    {
        using var other = await OpenAsync();
        AddEntry(other, title);
        Assert.IsType<SaveResult.Saved>(await other.SaveAsync(false, Cancel));
    }

    private static async Task<MergeResult> TryPlanAsync(
        DatabaseSession session,
        string? password = null
    )
    {
        using var text = password is null ? null : new SecretText(password);
        return await session.PlanMergeAsync(text, null, KeyDerivationLimits.Default, Cancel);
    }

    private static async Task<SessionMerge> PlanAsync(DatabaseSession session) =>
        Assert.IsType<MergeResult.Planned>(await TryPlanAsync(session)).Merge;

    private static async Task ApplyAsync(DatabaseSession session) =>
        Assert.Equal(
            MergeOutcome.Applied,
            await session.ApplyMergeAsync(await PlanAsync(session), MergeSide.Open, Cancel)
        );
}

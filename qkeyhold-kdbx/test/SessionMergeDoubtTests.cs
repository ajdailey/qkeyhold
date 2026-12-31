using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// Merges while nobody knows whether the last save of the session came through: a change of the key that the
/// merge ends is told, and as what it is.
/// </summary>
public sealed class SessionMergeDoubtTests : SessionMergeTest
{
    /// <summary>
    /// The user changed the password, and nobody knew whether the file had it. Then another program saved a
    /// third version: the new password holds nowhere, and the user has to hear of it.
    /// </summary>
    [Theory]
    [InlineData(true, MergeSide.Open)]
    [InlineData(true, MergeSide.Other)]
    [InlineData(false, MergeSide.Open)]
    public async Task A_change_of_the_password_that_the_merge_drops_is_told(
        bool changesKey,
        MergeSide key
    )
    {
        await CreateAsync();
        var first = File.ReadAllBytes(FilePath);
        var store = new DoubtfulStore(Store, FilePath, isMade: true) { IsDown = true };
        using var session = await OpenAsync(services: Services with { Store = store });
        // Two changes in the same second would have the same time.
        session.Database.KeyChanged = Early;
        using (var password = new SecretText(Other))
        {
            if (changesKey)
            {
                await session.ChangeKeyAsync(password, null, null, false, Cancel);
                Assert.NotEqual(Early, session.Database.KeyChanged);
            }
            else
            {
                await session.SaveAsync(false, Cancel);
            }
        }
        store.IsDown = false;
        File.WriteAllBytes(FilePath, first);
        await ChangeAsync(Fixture.Password, title: null);

        var merge = await PlanAsync(session, Fixture.Password);

        Assert.Equal(
            changesKey ? DroppedKeyChange.Credentials : DroppedKeyChange.None,
            merge.DroppedKeyChange
        );
        var theirs = merge.FileKey!.Changed;
        await session.ApplyMergeAsync(merge, key, Cancel);
        Assert.False(session.IsUnsettled);
        // The time of the change that never came goes with it.
        Assert.Equal(key == MergeSide.Open ? Early : theirs, session.Database.KeyChanged);
    }

    /// <summary>
    /// The change in doubt was in place, and another program saved again with the new password: with the same
    /// key, or with a new salt as most clients do.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_change_of_the_password_that_the_file_has_is_not_dropped(bool hasNewSalt)
    {
        await CreateAsync();
        var store = new DoubtfulStore(Store, FilePath, isMade: true) { IsDown = true };
        using var session = await OpenAsync(services: Services with { Store = store });
        session.Database.KeyChanged = Early;
        using (var password = new SecretText(Other))
        {
            await session.ChangeKeyAsync(password, null, null, false, Cancel);
            using var other = await OpenAsync(Other);
            AddEntry(other, "theirs");
            if (hasNewSalt)
            {
                await other.ChangeKeyAsync(password, null, null, false, Cancel);
            }
            else
            {
                await other.SaveAsync(false, Cancel);
            }
        }
        store.IsDown = false;

        var merge = await PlanAsync(session, Other);

        Assert.Equal((true, DroppedKeyChange.None), (merge.HasOtherKey, merge.DroppedKeyChange));
        await session.ApplyMergeAsync(merge, MergeSide.Other, Cancel);
        Assert.IsType<SaveResult.Saved>(await session.SaveAsync(false, Cancel));
        using var again = await OpenAsync(Other);
        Assert.Equal(["theirs"], Titles(again));
    }

    /// <summary>Only the cost was new. The file has the old one, or got the same from another program.</summary>
    [Theory]
    [InlineData(false, DroppedKeyChange.Cost)]
    [InlineData(true, DroppedKeyChange.None)]
    public async Task A_change_of_the_cost_that_the_merge_drops_is_told(
        bool hasCost,
        DroppedKeyChange dropped
    )
    {
        await CreateAsync();
        var first = File.ReadAllBytes(FilePath);
        var cost = Cheap with { Passes = 7 };
        var store = new DoubtfulStore(Store, FilePath, isMade: true) { IsDown = true };
        using var session = await OpenAsync(services: Services with { Store = store });
        using (var password = new SecretText(Fixture.Password))
        {
            await session.ChangeCostAsync(password, null, cost, false, Cancel);
        }
        Assert.True(session.IsUnsettled);
        store.IsDown = false;
        File.WriteAllBytes(FilePath, first);
        using (var other = await OpenAsync())
        using (var password = new SecretText(Fixture.Password))
        {
            AddEntry(other, "theirs");
            await other.ChangeKeyAsync(password, null, hasCost ? cost : null, false, Cancel);
        }

        using var merge = await PlanAsync(session, Fixture.Password);

        Assert.Equal((false, dropped), (merge.HasOtherKey, merge.DroppedKeyChange));
    }

    /// <summary>
    /// The file has the key of the session, so the user types nothing. What becomes of the change in doubt is
    /// told all the same.
    /// </summary>
    [Fact]
    public async Task A_dropped_change_is_told_when_nothing_was_typed()
    {
        using var session = await DoubtAsync();

        using var merge = await PlanAsync(session, null);

        Assert.Equal(
            (false, DroppedKeyChange.Credentials),
            (merge.HasOtherKey, merge.DroppedKeyChange)
        );
    }

    /// <summary>Only the check against the new key fails. Nobody knows then what is dropped.</summary>
    [Fact]
    public async Task A_check_for_the_change_in_doubt_that_fails_is_no_answer()
    {
        using var session = await DoubtAsync();
        OpenResult.Opened? read = null;
        Reader.After = opened => read = opened;
        var doubtful = session.State.Unsettled!.Key;
        Reader.CheckFailure = key => key == doubtful ? DatabaseError.NotEnoughMemory : null;

        Assert.Equal(
            new MergeResult.NotOpened(new OpenResult.Refused(DatabaseError.NotEnoughMemory)),
            await TryPlanAsync(session, Fixture.Password)
        );

        Assert.True(((KdbxDatabase)read!.Database).IsClosed);
        Assert.True(IsCleared(read.Key));
    }

    /// <summary>
    /// The session ends right after the file was opened. Its keys are cleared by then, and the change in doubt
    /// is compared with one of them.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_end_right_after_the_file_was_opened_clears_it(bool isTyped)
    {
        var session = await DoubtAsync();
        OpenResult.Opened? read = null;
        Reader.After = opened =>
        {
            read = opened;
            session.Dispose();
        };

        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            TryPlanAsync(session, isTyped ? Fixture.Password : null)
        );

        Assert.True(((KdbxDatabase)read!.Database).IsClosed);
        Assert.True(IsCleared(read.Key));
    }

    /// <summary>The own save in doubt is in place after all, so there is no other version.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_own_save_in_doubt_is_no_version_of_another_program(bool staysDown)
    {
        await CreateAsync();
        var store = new DoubtfulStore(Store, FilePath, isMade: true) { IsDown = true };
        using var session = await OpenAsync(services: Services with { Store = store });
        AddEntry(session, "ours");
        Assert.IsType<SaveResult.Unknown>(await session.SaveAsync(false, Cancel));
        // The look can fail and the read work.
        store.IsDown = staysDown;

        Assert.IsType<MergeResult.Unchanged>(await TryPlanAsync(session, null));

        Assert.Equal(staysDown, session.IsUnsettled);
    }

    /// <summary>
    /// A session whose change of the password is in doubt, and a file that another program saved with the key
    /// from before.
    /// </summary>
    private async Task<DatabaseSession> DoubtAsync()
    {
        await CreateAsync();
        var first = File.ReadAllBytes(FilePath);
        var store = new DoubtfulStore(Store, FilePath, isMade: true) { IsDown = true };
        var session = await OpenAsync(services: Services with { Store = store });
        session.Database.KeyChanged = Early;
        using (var password = new SecretText(Other))
        {
            await session.ChangeKeyAsync(password, null, null, false, Cancel);
        }
        store.IsDown = false;
        File.WriteAllBytes(FilePath, first);
        using var other = await OpenAsync();
        AddEntry(other, "theirs");
        await other.SaveAsync(false, Cancel);
        return session;
    }
}

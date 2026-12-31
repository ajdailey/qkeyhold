using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The end of a session, a cancel or a failure while a merge is planned, waits or is applied.</summary>
public sealed class SessionMergeEndTests : RecoveryTest
{
    /// <summary>When something happens.</summary>
    public enum Moment
    {
        /// <summary>The other version was read, and the plan starts.</summary>
        BeforePlan,

        /// <summary>The plan is made and not yet handed out.</summary>
        AfterPlan,

        /// <summary>The user looks at the plan.</summary>
        Waiting,

        /// <summary>The user has agreed, and the change is about to start.</summary>
        BeforeApply,

        /// <summary>The database has the result, and the session does not know it yet.</summary>
        Applying,
    }

    /// <summary>What ends it.</summary>
    public enum Ending
    {
        /// <summary>A lock, which keeps the edits.</summary>
        Lock,

        /// <summary>A dispose.</summary>
        Dispose,

        /// <summary>The user gave the edits up.</summary>
        Discard,
    }

    public static TheoryData<Moment, Ending> Ends
    {
        get
        {
            var data = new TheoryData<Moment, Ending>();
            foreach (var moment in Enum.GetValues<Moment>())
            {
                foreach (var ending in Enum.GetValues<Ending>())
                {
                    data.Add(moment, ending);
                }
            }
            return data;
        }
    }

    /// <summary>Nothing of the other version and no key stays, and no edit is lost at a lock.</summary>
    [Theory]
    [MemberData(nameof(Ends))]
    public async Task The_end_of_the_session_ends_the_merge_and_clears_it(
        Moment moment,
        Ending ending
    )
    {
        var session = await ConflictAsync();
        List<byte[]> made = [];
        KdbxDatabase? other = null;
        Reader.After = opened => other = (KdbxDatabase)opened.Database;
        Task? end = null;
        SecretBytes.Made.Value = made.Add;
        switch (moment)
        {
            case Moment.BeforePlan:
                Merger.Before = _ =>
                {
                    Start();
                    // At once, and not when the plan notices: only a lock waits for what runs.
                    Assert.True(
                        ending == Ending.Lock
                            || SpinWait.SpinUntil(() => other!.IsClosed, TestSettings.Bound)
                    );
                };
                break;
            case Moment.AfterPlan:
                Merger.After = Start;
                break;
            case Moment.BeforeApply:
                Merger.BeforeApply = Start;
                break;
            case Moment.Applying:
                Merger.BeforeAdopt = Start;
                break;
        }

        using var password = new SecretText(Fixture.Password);
        Exception? thrown;
        if (moment is Moment.BeforePlan or Moment.AfterPlan)
        {
            thrown = await Record.ExceptionAsync(() => PlanAsync(session, password));
        }
        else
        {
            var merge = await PlanAsync(session, password);
            if (moment == Moment.Waiting)
            {
                Start();
                await end!.Bounded();
            }
            thrown = await Record.ExceptionAsync(() =>
                session.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
            );
        }
        await end!.Bounded();
        SecretBytes.Made.Value = null;

        Assert.IsType<ObjectDisposedException>(thrown);
        Assert.True(other!.IsClosed);
        Assert.True(((KdbxDatabase)session.Database).IsClosed);
        Assert.NotEmpty(made);
        Assert.All(made, bytes => Assert.False(bytes.AsSpan().ContainsAnyExcept((byte)0)));
        Reader.After = null;
        if (ending == Ending.Lock)
        {
            string[] expected = moment == Moment.Applying ? ["theirs", "ours"] : ["ours"];
            Assert.Equal(expected, Assert.Single(await FindAsync()));
        }

        void Start()
        {
            // The hook runs once.
            (Merger.Before, Merger.After) = (null, null);
            (Merger.BeforeApply, Merger.BeforeAdopt) = (null, null);
            var flow = ExecutionContext.SuppressFlow();
            end = Task.Run(async () =>
            {
                switch (ending)
                {
                    case Ending.Lock:
                        // It waits for the change that runs.
                        await RingAsync(session.LockAsync());
                        break;
                    case Ending.Discard:
                        await session.DiscardAsync();
                        break;
                    default:
                        session.Dispose();
                        break;
                }
            });
            flow.Undo();
            SpinWait.SpinUntil(
                () => session.State.Ending.IsCancellationRequested,
                TestSettings.Bound
            );
        }
    }

    /// <summary>
    /// The change takes long, as on a computer under load. The lock waits for it in short steps, and its limit
    /// comes no nearer by them: 500 of them last longer than the limit.
    /// </summary>
    [Fact]
    public async Task A_lock_waits_for_a_change_that_takes_long()
    {
        var session = await ConflictAsync();
        var merge = await PlanAsync(session, null);
        Task<LockResult>? locked = null;
        Merger.BeforeAdopt = () =>
        {
            var rung = Clock.Rung;
            locked = Task.Run(() => RingAsync(session.LockAsync()));
            Assert.True(SpinWait.SpinUntil(() => Clock.Rung >= rung + 500, TestSettings.Bound));
        };

        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            session.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
        );

        Assert.Equal(new LockResult.Kept(), await locked!.Bounded());
        Assert.Equal(["theirs", "ours"], Assert.Single(await FindAsync()));
    }

    /// <summary>The end started, and has not cleared anything yet.</summary>
    [Fact]
    public async Task A_plan_that_comes_too_late_is_cleared_at_once()
    {
        using var session = await ConflictAsync();
        KdbxDatabase? other = null;
        Merger.Before = read => other = (KdbxDatabase)read;
        Merger.After = session.State.End;

        await Assert.ThrowsAsync<ObjectDisposedException>(() => PlanAsync(session, null));

        Assert.True(other!.IsClosed);
        Assert.False(((KdbxDatabase)session.Database).IsClosed);
    }

    /// <summary>The second key derivation takes long, and the other version is open by then.</summary>
    [Fact]
    public async Task The_end_clears_the_other_version_during_the_check_of_the_password()
    {
        await CreateAsync();
        var session = await OpenAsync();
        using (var other = await OpenAsync())
        using (var password = new SecretText(Other))
        {
            await other.ChangeKeyAsync(password, null, null, false, Cancel);
        }
        OpenResult.Opened? read = null;
        var isCleared = false;
        Reader.After = opened => read = opened;
        Reader.BeforeCheck = () =>
        {
            session.Dispose();
            isCleared = ((KdbxDatabase)read!.Database).IsClosed && IsCleared(read.Key);
        };
        using var text = new SecretText(Other);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => PlanAsync(session, text));

        Assert.True(isCleared);
    }

    [Fact]
    public async Task A_cancel_during_the_check_of_the_password_clears_the_other_version()
    {
        await CreateAsync();
        using var session = await OpenAsync();
        using (var other = await OpenAsync())
        using (var password = new SecretText(Other))
        {
            await other.ChangeKeyAsync(password, null, null, false, Cancel);
        }
        OpenResult.Opened? read = null;
        using var cancel = new CancellationTokenSource();
        Reader.After = opened => read = opened;
        Reader.BeforeCheck = cancel.Cancel;
        using var text = new SecretText(Other);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            session.PlanMergeAsync(text, null, KeyDerivationLimits.Default, cancel.Token)
        );

        Assert.True(((KdbxDatabase)read!.Database).IsClosed);
        Assert.True(IsCleared(read.Key));
    }

    /// <summary>The key file is held for the check of the password, which can take long.</summary>
    [Fact]
    public async Task The_end_clears_a_key_file_at_once()
    {
        File.WriteAllText(KeyPath, "mock key file");
        await CreateAsync();
        var session = await OpenAsync();
        using (var other = await OpenAsync())
        using (var password = new SecretText(Other))
        {
            await other.ChangeKeyAsync(password, KeyFile(), null, false, Cancel);
        }
        List<byte[]> made = [];
        var (before, after) = (0, 0);
        Merger.Before = _ =>
        {
            before = Count();
            session.Dispose();
            after = Count();
        };
        using var text = new SecretText(Other);
        SecretBytes.Made.Value = made.Add;

        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            session.PlanMergeAsync(text, KeyFile(), KeyDerivationLimits.Default, Cancel)
        );

        SecretBytes.Made.Value = null;
        Assert.NotEqual(0, before);
        Assert.Equal(0, after);

        int Count() => made.Count(bytes => bytes.AsSpan().SequenceEqual("mock key file"u8));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cancel_leaves_the_session_as_it_was(bool isApplying)
    {
        using var session = await ConflictAsync();
        using var cancel = new CancellationTokenSource();
        KdbxDatabase? other = null;
        Merger.Before = read =>
        {
            other = (KdbxDatabase)read;
            if (!isApplying)
            {
                cancel.Cancel();
            }
        };
        if (isApplying)
        {
            using var merge = await PlanAsync(session, null);
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                session.ApplyMergeAsync(merge, MergeSide.Open, cancel.Token)
            );
            Assert.False(other!.IsClosed);
        }
        else
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                session.PlanMergeAsync(null, null, KeyDerivationLimits.Default, cancel.Token)
            );
        }

        Assert.True(other!.IsClosed);
        Assert.Equal(["ours"], Titles(session));
        Assert.Equal(1, session.Database.Revision);
        using var again = await PlanAsync(session, null);
        Assert.Equal(
            MergeOutcome.Applied,
            await session.ApplyMergeAsync(again, MergeSide.Open, Cancel)
        );
    }

    /// <summary>What nobody expects still leaves no other version in memory.</summary>
    [Fact]
    public async Task A_failure_of_the_plan_clears_the_other_version()
    {
        using var session = await ConflictAsync();
        KdbxDatabase? other = null;
        Merger.Before = read =>
        {
            other = (KdbxDatabase)read;
            throw new InvalidDataException("mock");
        };

        await Assert.ThrowsAsync<InvalidDataException>(() => PlanAsync(session, null));

        Assert.True(other!.IsClosed);
        Assert.Equal(["ours"], Titles(session));
    }

    [Fact]
    public async Task A_plan_that_was_given_up_leaves_the_database_open()
    {
        using var session = await ConflictAsync();
        KdbxDatabase? other = null;
        Merger.Before = read => other = (KdbxDatabase)read;
        var merge = await PlanAsync(session, null);

        Assert.NotEqual(0, session.State.Held);

        merge.Dispose();

        // Or the session would keep each plan until its end.
        Assert.Equal(0, session.State.Held);
        Assert.True(other!.IsClosed);
        Assert.Equal(["ours"], Titles(session));
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            session.ApplyMergeAsync(merge, MergeSide.Open, Cancel)
        );
        Assert.Equal(new LockResult.Kept(), await session.LockAsync());
    }

    private async Task<DatabaseSession> ConflictAsync()
    {
        await CreateAsync();
        var session = await OpenAsync();
        AddEntry(session, "ours");
        using var other = await OpenAsync();
        AddEntry(other, "theirs");
        Assert.IsType<SaveResult.Saved>(await other.SaveAsync(false, Cancel));
        return session;
    }

    private static async Task<SessionMerge> PlanAsync(
        DatabaseSession session,
        SecretText? password
    ) =>
        Assert
            .IsType<MergeResult.Planned>(
                await session.PlanMergeAsync(password, null, KeyDerivationLimits.Default, Cancel)
            )
            .Merge;
}

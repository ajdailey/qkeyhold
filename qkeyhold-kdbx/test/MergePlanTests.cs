using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Merging;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>When there is no plan, and when a plan is not applied: then nothing has changed.</summary>
public sealed class MergePlanTests : MergeTest
{
    private readonly KdbxEntry _entry;

    public MergePlanTests()
    {
        At(0);
        _entry = Mock.Entry(
            Mock.Editor(Base, Clock),
            Base.Root.Group,
            ("Title", "Mock", false),
            ("Password", "base", true)
        );
    }

    [Fact]
    public void Two_equal_versions_have_an_empty_plan_which_is_no_edit()
    {
        var (open, other) = Both();

        var plan = Merge(open, other);

        Assert.True(plan.IsEmpty);
        Assert.False(plan.ChangesDatabase);
    }

    /// <summary>It counts as an edit: the file does not have what the open database has.</summary>
    [Fact]
    public void A_plan_without_news_for_the_open_database_is_an_edit()
    {
        var (open, other) = Both();
        Change(open, 1);

        var plan = Merge(open, other);

        Assert.False(plan.IsEmpty);
        Assert.False(plan.ChangesDatabase);
    }

    [Theory]
    [InlineData(true, MergeRefusal.ReadOnly)]
    [InlineData(false, MergeRefusal.OtherReadOnly)]
    public void A_database_for_reading_only_is_neither_target_nor_source(
        bool isOpen,
        MergeRefusal expected
    )
    {
        var unknown = Keep(
            MockDocument.Open(
                MockFile.Version4(MockFile.Wrap("<Group><Name>No UUID</Name></Group>"))
            )
        );
        Assert.Equal([ReadOnlyReason.MissingContent], unknown.ReadOnlyReasons);
        var usual = Open().Database;

        Assert.Equal(expected, isOpen ? Refusal(unknown, usual) : Refusal(usual, unknown));
    }

    /// <summary>A save of the other version runs, for example.</summary>
    [Fact]
    public void A_version_that_something_else_uses_is_not_read()
    {
        var (open, other) = Both();
        using (other.Database.Use())
        {
            Assert.Throws<InvalidOperationException>(() => Plan(open.Database, other.Database));
        }
        using var plan = Plan(open.Database, other.Database);
        // Nor does the plan keep it in use.
        using var use = other.Database.Use();
    }

    /// <summary>The root groups of two versions can have two UUIDs, and stand for each other all the same.</summary>
    [Fact]
    public void A_group_with_the_uuid_of_its_root_group_belongs_to_nobody()
    {
        var (open, other) = Both();
        other.Root.Id = Guid.NewGuid();
        other.Editor.AddGroup(other.Root, "A").Id = other.Root.Id;

        Assert.Equal(MergeRefusal.RepeatedId, Refusal(open.Database, other.Database));
        Assert.Equal(MergeRefusal.RepeatedId, Refusal(other.Database, open.Database));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Two_items_with_one_uuid_belong_to_nobody(bool isEntry)
    {
        var (open, other) = Both();
        if (isEntry)
        {
            Mock.Entry(other.Editor, other.Root).Id = _entry.Id;
        }
        else
        {
            other.Editor.AddGroup(other.Root, "A").Id = other.Editor.AddGroup(other.Root, "B").Id;
        }

        Assert.Equal(MergeRefusal.RepeatedId, Refusal(open.Database, other.Database));
        Assert.Equal(MergeRefusal.RepeatedId, Refusal(other.Database, open.Database));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_root_group_inside_the_other_version_is_refused(bool isInOther)
    {
        var (open, other) = Both();
        var (outer, inner) = isInOther ? (other, open) : (open, other);
        var group = outer.Editor.AddGroup(outer.Root, "Old root");
        group.Id = outer.Root.Id;
        outer.Root.Id = Guid.NewGuid();
        Assert.Equal(inner.Root.Id, group.Id);

        Assert.Equal(MergeRefusal.RootMoved, Refusal(open.Database, other.Database));
    }

    /// <summary>The plan would do something nobody has seen.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_plan_is_not_applied_after_an_edit_of_either_side(bool isOpen)
    {
        var (open, other) = Both();
        Change(other, 1);
        using var plan = Plan(open.Database, other.Database);
        var edited = isOpen ? open : other;
        At(2);
        edited.Editor.AddGroup(edited.Root, "Late");
        using var before = Saved.Reopened(open.Database);
        var revision = open.Database.Revision;

        Assert.Equal(MergeOutcome.Outdated, plan.Apply(Never, Cancel));

        Assert.Equal(revision, open.Database.Revision);
        Assert.Empty(ModelComparison.Differences(before, open.Database));
    }

    [Fact]
    public void A_plan_is_applied_once_and_not_after_its_dispose()
    {
        var (open, other) = Both();
        Change(other, 1);
        var plan = Keep(Plan(open.Database, other.Database));
        var second = Keep(Plan(open.Database, other.Database));
        second.Dispose();

        Assert.Throws<ObjectDisposedException>(() => second.Apply(Never, Cancel));
        Assert.Equal(MergeOutcome.Applied, plan.Apply(() => { }, Cancel));
        Assert.Throws<ObjectDisposedException>(() => plan.Apply(Never, Cancel));
    }

    [Fact]
    public void Nothing_is_planned_or_applied_during_another_use()
    {
        var (open, other) = Both();
        Change(other, 1);
        using var plan = Plan(open.Database, other.Database);
        using (open.Database.UseForEdit())
        {
            Assert.Equal(MergeRefusal.InUse, Refusal(open.Database, other.Database));
            Assert.Throws<InvalidOperationException>(() => plan.Apply(Never, Cancel));
        }
        using (open.Database.Hold())
        {
            Assert.Throws<InvalidOperationException>(() => plan.Apply(Never, Cancel));
        }

        Assert.Equal(MergeOutcome.Applied, plan.Apply(() => { }, Cancel));
    }

    /// <summary>The adopting code runs before a copy for a recovery file can be made.</summary>
    [Fact]
    public void Nobody_copies_the_result_before_it_is_adopted()
    {
        var (open, other) = Both();
        Change(other, 1);
        using var plan = Plan(open.Database, other.Database);

        plan.Apply(
            () =>
            {
                Assert.Null(open.Database.Snapshot([]));
                Assert.Equal("changed", Password(open));
            },
            Cancel
        );

        using var copy = open.Database.Snapshot([]);
        Assert.NotNull(copy);
    }

    /// <summary>A cancel at each value of the other version, then the same plan to its end.</summary>
    [Fact]
    public void A_cancel_during_the_change_leaves_everything_as_it_was()
    {
        var (open, other) = Both();
        Change(other, 1);
        Mock.Attach(other.Editor, other.Entry(_entry), "a", new byte[40_000]);
        using var before = Saved.Reopened(open.Database);
        using var plan = Plan(open.Database, other.Database);
        var (revision, retained) = (open.Database.Revision, open.Database.Pool.Budget.Retained);

        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => plan.Apply(Never, cancel.Token));

        Assert.Equal(revision, open.Database.Revision);
        Assert.Equal(retained, open.Database.Pool.Budget.Retained);
        Assert.Empty(ModelComparison.Differences(before, open.Database));
        Assert.Equal(MergeOutcome.Applied, plan.Apply(() => { }, Cancel));
        Assert.Equal("changed", Password(open));
    }

    /// <summary>The values of the other version go away in the middle of the change.</summary>
    [Fact]
    public void A_dispose_during_the_change_leaves_no_half_of_it()
    {
        var (open, other) = Both();
        Change(other, 1);
        using var before = Saved.Reopened(open.Database);
        using var plan = Plan(open.Database, other.Database);
        other.Database.Dispose();

        Assert.Throws<ObjectDisposedException>(() => plan.Apply(Never, Cancel));

        Assert.Empty(ModelComparison.Differences(before, open.Database));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void There_is_no_plan_for_a_disposed_database(bool isOpen)
    {
        var (open, other) = Both();
        (isOpen ? open : other).Database.Dispose();

        Assert.Throws<ObjectDisposedException>(() =>
            new KdbxMerger().Plan(open.Database, other.Database, Cancel)
        );
    }

    [Fact]
    public void A_canceled_plan_is_none()
    {
        var (open, other) = Both();
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            new KdbxMerger().Plan(open.Database, other.Database, cancel.Token)
        );

        Change(other, 1);
        Merge(open, other);
    }

    /// <summary>
    /// The file is KDBX 4.1 now, and nothing else differs. The next save must not make 4.0 of it.
    /// </summary>
    [Fact]
    public void An_empty_plan_takes_the_higher_version_too()
    {
        var (open, other) = Both();
        other.Database.MarkSaved(other.Database.Header with { Minor = 1 });

        Assert.True(Merge(open, other, isSymmetric: false).IsEmpty);

        Assert.Equal(1, open.Database.Header.Minor);
    }

    /// <summary>
    /// Another program made KDBX 4.1 of the file; a save must not make 4.0 of it. The rest of the header is
    /// that of the open database.
    /// </summary>
    [Fact]
    public void The_result_has_the_higher_version_and_the_other_settings_of_the_open_one()
    {
        var (open, other) = Both();
        Change(other, 1);
        var cost = open.Database.Header.KeyDerivation;
        other.Database.MarkSaved(
            other.Database.Header with
            {
                Minor = 1,
                Cipher = DatabaseCipher.ChaCha20,
                KeyDerivation = cost with { Passes = 9 },
            }
        );

        Merge(open, other, isSymmetric: false);

        Assert.Equal(open.Database.FileHeader.Summary with { Minor = 1 }, open.Database.Header);
    }

    /// <summary>A change of the password between plan and use is no edit, and its time stays.</summary>
    [Fact]
    public void The_time_of_the_key_is_that_of_the_open_database_at_the_end()
    {
        var (open, other) = Both();
        Change(other, 1);
        using var plan = Plan(open.Database, other.Database);
        open.Database.KeyChanged = Hour(3);

        Assert.Equal(MergeOutcome.Applied, plan.Apply(() => { }, Cancel));

        Assert.Equal(Hour(3), open.Database.KeyChanged);
    }

    /// <summary>An editor that was made before goes on, and finds the groups and entries by UUID.</summary>
    [Fact]
    public void The_same_editor_works_on_after_a_merge()
    {
        var (open, other) = Both();
        Change(other, 1);
        var bin = open.Editor.AddGroup(open.Root, "Group");

        Merge(open, other);

        At(2);
        open.Editor.Move(open.Entry(_entry), open.Group(bin));
        open.Set(_entry, "Password", "later");
        Assert.Equal("Group", open.Parent(_entry).Name);
        Assert.Equal(open.Root, open.Editor.Restore(open.Entry(_entry)));
    }

    /// <summary>Every buffer of a plan is zero after it was made, applied or given up.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_buffer_of_a_plan_is_cleared(bool isApplied)
    {
        var (open, other) = Both();
        // The tie makes the digests that have a fixed key.
        Change(open, 1, "here");
        Change(other, 1);
        Mock.Attach(other.Editor, other.Entry(_entry), "a", [1, 2, 3]);
        List<byte[]> made = [];
        SecretBytes.Made.Value = made.Add;
        try
        {
            using var plan = Plan(open.Database, other.Database);
            if (isApplied)
            {
                plan.Apply(() => { }, Cancel);
            }
        }
        finally
        {
            SecretBytes.Made.Value = null;
        }

        Assert.NotEmpty(made);
        Assert.DoesNotContain(made, bytes => bytes.AsSpan().ContainsAnyExcept((byte)0));
    }

    private void Change(Side side, int hour, string value = "changed")
    {
        At(hour);
        Assert.True(
            Mock.Set(side.Editor, side.Entry(_entry), "Password", value, isProtected: true)
        );
    }

    private string Password(Side side) => MockContent.Field(side.Entry(_entry), "Password").Text();

    private static void Never() => Assert.Fail("Nothing was applied.");
}

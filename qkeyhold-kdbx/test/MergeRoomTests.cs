using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Merging;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The limits of a file and of the memory: a merge beyond one changes nothing.</summary>
public sealed class MergeRoomTests : MergeTest
{
    private readonly KdbxEntry _entry;

    public MergeRoomTests()
    {
        At(0);
        _entry = Mock.Entry(
            Mock.Editor(Base, Clock),
            Base.Root.Group,
            ("Title", "Mock", false),
            ("Password", "base", true)
        );
    }

    /// <summary>Each version just fits into a limit, and both together do not.</summary>
    [Theory]
    [InlineData("objects")]
    [InlineData("elements")]
    [InlineData("bytes")]
    [InlineData("memory")]
    [InlineData("depth")]
    public void A_result_beyond_a_limit_is_refused_before_anything_changes(string limit)
    {
        At(0);
        var editor = Mock.Editor(Base, Clock);
        var group = editor.AddGroup(Base.Root.Group, "Group");
        var deep = Chain(editor, Base.Root.Group);
        var (open, other) = Both();
        At(1);
        for (var i = 0; i < 40; i++)
        {
            Mock.Entry(open.Editor, open.Root, ("Notes", new string('x', 900), false));
            Mock.Entry(other.Editor, other.Root, ("Notes", new string('x', 900), false));
        }
        // The groups that are new here go below the deepest one there.
        Chain(open.Editor, open.Group(group));
        other.Editor.Move(other.Group(group), other.Group(deep));
        using var before = Saved.Reopened(open.Database);
        var least = 1;
        while (!Fits(least))
        {
            least = Math.Max(least + 1, least * 21 / 20);
        }

        var result = new KdbxMerger(Limits(least)).Plan(open.Database, other.Database, Cancel);

        Assert.Equal(new MergePlanResult.Refused(MergeRefusal.TooLarge), result);
        Assert.Empty(ModelComparison.Differences(before, open.Database));
        Merge(open, other);

        bool Fits(int most) =>
            Saved.Fits(open.Database, Limits(most)) && Saved.Fits(other.Database, Limits(most));

        KdbxLimits Limits(int most) =>
            limit switch
            {
                "objects" => new KdbxLimits { Objects = most },
                "elements" => new KdbxLimits { Elements = most },
                "bytes" => new KdbxLimits { ExpandedBytes = most },
                "memory" => new KdbxLimits { RetainedBytes = most },
                _ => new KdbxLimits { Depth = most },
            };

        static KdbxGroup Chain(KdbxEditor editor, KdbxGroup into)
        {
            for (var i = 0; i < 6; i++)
            {
                into = editor.AddGroup(into, $"{i}");
            }
            return into;
        }
    }

    /// <summary>Replaced values count until the database is closed, so there can be room for the file only.</summary>
    [Fact]
    public void A_plan_without_room_in_memory_is_refused()
    {
        var (open, other) = Both();
        Mock.Attach(other.Editor, other.Entry(_entry), "a", new byte[100_000]);
        var budget = open.Database.Pool.Budget;
        budget.RetainAlways(budget.Retained - 50_000);

        Assert.Equal(MergeRefusal.TooLarge, Refusal(open.Database, other.Database));

        // The room went away after the plan was made.
        budget.RetainAlways(-1_000_000);
        using var plan = Plan(open.Database, other.Database);
        budget.RetainAlways(budget.Retained - 50_000);
        var revision = open.Database.Revision;
        Assert.Equal(MergeOutcome.TooLarge, plan.Apply(Never, Cancel));
        Assert.Equal((revision, 50_000), (open.Database.Revision, budget.Retained));
        Assert.Equal("base", Password(open));
    }

    /// <summary>Objects take memory too, also those without a value.</summary>
    [Fact]
    public void The_objects_of_the_result_count_for_the_memory()
    {
        var (open, other) = Both();
        for (var i = 0; i < 200; i++)
        {
            other.Editor.AddGroup(other.Root, "");
        }
        var budget = open.Database.Pool.Budget;
        using var plan = Plan(open.Database, other.Database);
        budget.RetainAlways(budget.Retained - 50_000);

        Assert.Equal(MergeRefusal.TooLarge, Refusal(open.Database, other.Database));
        Assert.Equal(MergeOutcome.TooLarge, plan.Apply(Never, Cancel));
        Assert.Equal(50_000, budget.Retained);
    }

    /// <summary>Each buffer of a plan in turn finds no memory.</summary>
    [Fact]
    public void A_lack_of_memory_is_named()
    {
        var (open, other) = Both();
        Change(open, 1, "here");
        Change(other, 1);
        var (most, made) = (1, 0);
        SecretBytes.Made.Value = _ =>
        {
            if (++made == most)
            {
#pragma warning disable CA2201 // What the runtime throws.
                throw new OutOfMemoryException();
#pragma warning restore CA2201
            }
        };
        for (; ; most++)
        {
            made = 0;
            var result = new KdbxMerger().Plan(open.Database, other.Database, Cancel);
            if (result is MergePlanResult.Planned(var plan))
            {
                plan.Dispose();
                break;
            }
            Assert.Equal(new MergePlanResult.Refused(MergeRefusal.NotEnoughMemory), result);
        }
        SecretBytes.Made.Value = null;

        Assert.InRange(most, 5, 100);
        Assert.Equal(
            MergeOutcome.NotEnoughMemory,
            MergePlan.Outcome(new InsufficientMemoryException())
        );
        Assert.Null(MergePlan.Outcome(new InvalidDataException()));
    }

    /// <summary>The count of the edits before knows nothing of what the merge brought.</summary>
    [Fact]
    public void An_edit_after_the_merge_counts_what_it_brought()
    {
        var other = Open();
        for (var i = 0; i < 6; i++)
        {
            Mock.Entry(other.Editor, other.Root);
        }
        var limits = new KdbxLimits { Objects = 8 };
        var open = Keep(MockDocument.Open(Saved.File(Base), limits));
        var editor = Mock.Editor(open, Clock);
        editor.AddGroup(open.Root.Group, "Before");
        using var plan = Plan(open, other.Database);
        Assert.Equal(MergeOutcome.Applied, plan.Apply(() => { }, Cancel));

        Mock.Entry(editor, open.Root.Group);

        Assert.Equal(
            EditError.TooLarge,
            Assert.Throws<EditException>(() => Mock.Entry(editor, open.Root.Group)).Error
        );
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

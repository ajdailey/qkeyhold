using System.Reflection;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Merging;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// Nothing of the other version is left in the result: its values are cleared with it, and a save would fail
/// then.
/// </summary>
public sealed class MergeOwnershipTests : MergeTest
{
    private const string Unknown = "<Mock a=\"b\">text<In>deep</In></Mock>";

    /// <summary>
    /// Goes through every field of every object, so a new place for values is found without a line here.
    /// <c>ModelComparisonTests</c> shows that the document fills every property.
    /// </summary>
    /// <param name="hasSame">Whether the open database has the same items, without unknown content.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_result_holds_nothing_of_the_other_version(bool hasSame)
    {
        var open = Keep(MockDocument.Open(hasSame ? FullDocument.File() : MockFile.Version4()));
        var file = FullDocument.File(Unknown).Plus(77, [1, 2]);
        file.InnerFields.Add((88, [3, 4]));
        var other = Keep(MockDocument.Open(file));
        Assert.Empty(other.ReadOnlyReasons);
        // A note of something that is there would go.
        var note = Guid.NewGuid();
        Assert.Single(other.Root.DeletedObjects!.ItemList).Id = note;
        var plan = Assert.IsType<MergePlan>(Keep(Plan(open, other)));
        Assert.Empty(Nodes(plan.Merged).Intersect(Nodes(open)));

        Assert.Equal(MergeOutcome.Applied, plan.Apply(() => { }, Cancel));

        var held = Reachable(open);
        Assert.DoesNotContain(held.OfType<SecretValue>(), value => !value.IsOf(open.Pool));
        Assert.DoesNotContain(other.Pool, held);
        Assert.Empty(Nodes(other).Intersect(Nodes(open)));
        Assert.Contains(open.UnknownInnerFields, field => field.Id == 88);
        Assert.Contains(open.Root.DeletedObjects!.Items, each =>
            each.Id == note && each.UnknownElements.Count > 0
        );
        // The number of an attachment is that of its own file.
        Assert.All(
            open.Root.Group.AllVersions().SelectMany(version => version.AttachmentList),
            each =>
                Assert.True(
                    each.Reference is not { } number || open.Attachments[number] == each.Content
                )
        );
        other.Dispose();
        using var saved = Saved.Reopened(open);
        Assert.Empty(ModelComparison.Differences(open, saved));
    }

    /// <summary>The search finds what the test above looks for.</summary>
    [Fact]
    public void A_foreign_value_is_found()
    {
        var (open, other) = Both();
        var entry = Mock.Entry(other.Editor, other.Root, ("Title", "Mock", false));
        open.Root.EntryList.Add(entry);

        Assert.Contains(Reachable(open.Database).OfType<SecretValue>(), value =>
            !value.IsOf(open.Database.Pool)
        );
        Assert.NotEmpty(Nodes(other.Database).Intersect(Nodes(open.Database)));
    }

    private static IEnumerable<object> Nodes(KdbxDatabase database) =>
        Reachable(database).Where(each => each is KdbxNode);

    private static HashSet<object> Reachable(object root)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var open = new Stack<object>([root]);
        while (open.TryPop(out var next))
        {
            // The source of a token leads to every test that runs at the same time.
            if (
                next is string or Type or Delegate or MemberInfo or CancellationTokenSource
                || !seen.Add(next)
            )
            {
                continue;
            }
            if (next is Array array)
            {
                foreach (
                    var each in array.GetType().GetElementType()!.IsPrimitive
                        ? []
                        : array.Cast<object?>()
                )
                {
                    Push(each);
                }
                continue;
            }
            for (var type = next.GetType(); type is not null; type = type.BaseType)
            {
                foreach (
                    var field in type.GetFields(
                            BindingFlags.Instance
                                | BindingFlags.NonPublic
                                | BindingFlags.Public
                                | BindingFlags.DeclaredOnly
                        )
                        .Where(field =>
                            field.FieldType
                                is { IsPrimitive: false, IsPointer: false, IsByRefLike: false }
                        )
                )
                {
                    Push(field.GetValue(next));
                }
            }
        }
        return seen;

        void Push(object? value)
        {
            if (value is not null)
            {
                open.Push(value);
            }
        }
    }
}

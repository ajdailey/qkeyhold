using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>What is true for every merge, with databases that were edited at random.</summary>
public sealed class MergeRandomTests : MergeTest
{
    /// <summary>The number of rounds for each case instead of a few.</summary>
    private const string CountVariable = "QKEYHOLD_TEST_ROUNDS";

    /// <summary>The first seed; a failure names that of its round.</summary>
    private const string SeedVariable = "QKEYHOLD_TEST_SEED";

    private static int Rounds => Number(CountVariable, 25);

    private static int First => Number(SeedVariable, 1);

    /// <summary>How the clocks of the two versions go.</summary>
    public enum Clocks
    {
        /// <summary>Both are right.</summary>
        Right,

        /// <summary>One is some days off, before or after.</summary>
        Wrong,

        /// <summary>Most edits are in the same few seconds.</summary>
        Coarse,
    }

    [Theory]
    [InlineData(Clocks.Right, 10)]
    [InlineData(Clocks.Right, 2)]
    [InlineData(Clocks.Wrong, 10)]
    [InlineData(Clocks.Coarse, 10)]
    public void Nothing_is_lost_without_a_word(Clocks clocks, int versions)
    {
        for (var seed = First; seed < First + Rounds; seed++)
        {
            try
            {
                Round(seed, clocks, versions);
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"Seed {seed}, {clocks}, {versions}", e);
            }
        }
    }

    /// <summary>
    /// The clocks are right and no two edits are in the same second. Of an entry that one version deleted only
    /// the existence is compared, and of a group nothing: a deletion takes along what an earlier merge brought
    /// in, and a group stays as long as something is in it. Left out is what the order can change: whether a removed icon or something in the recycle bin comes back depends on later
    /// changes that the merge sees at that moment, and a circle of groups can be broken at another move.
    /// </summary>
    [Fact]
    public void Three_versions_give_the_same_in_every_order()
    {
        for (var seed = First; seed < First + Rounds; seed++)
        {
            var random = new SeededRandom(seed);
            // Without times of custom data, those of the groups decide, and an item can win with its group.
            var from = Start(random, 50, minor: 1);
            Side[] sides = [Open(from), Open(from), Open(from)];
            for (var i = 0; i < sides.Length; i++)
            {
                Edit(random, sides[i], 1 + random.Next(12), i, step: sides.Length, hasAll: false);
            }

            string[] deleted =
            [
                .. sides
                    .SelectMany(side => side.Database.Root.DeletedObjects?.Items ?? [])
                    .Select(note => $"{note.Id}"),
            ];
            string[][] results =
            [
                .. new int[][] { [0, 1, 2], [2, 0, 1], [1, 2, 0], [2, 1, 0] }.Select(order =>
                {
                    var result = Open(sides[order[0]].Database).Database;
                    foreach (var next in order[1..])
                    {
                        Apply(Plan(result, Keep(Saved.Reopened(sides[next].Database))), result);
                    }
                    return MergeContent
                        .Of(result)
                        .Select(line =>
                            !deleted.Any(id => line.Contains(id, StringComparison.Ordinal)) ? line
                            : line.StartsWith("entry", StringComparison.Ordinal) ? line[..42]
                            : ""
                        )
                        .Where(line => line.Length > 0)
                        .Order(StringComparer.Ordinal)
                        .ToArray();
                }),
            ];

            foreach (var result in results[1..])
            {
                Assert.True(
                    results[0].SequenceEqual(result),
                    $"Seed {seed}:\n"
                        + string.Join('\n', results[0].Except(result))
                        + "\n---\n"
                        + string.Join('\n', result.Except(results[0]))
                );
            }
        }
    }

    private void Round(int seed, Clocks clocks, int versions)
    {
        var random = new SeededRandom(seed);
        var from = Start(random, versions, random.Next(2));
        var (open, other) = (Open(from), Open(from));
        var step = clocks == Clocks.Coarse ? 0 : 2;
        Edit(random, open, random.Next(15), 0, step, hasAll: true);
        Edit(
            random,
            other,
            random.Next(15),
            clocks == Clocks.Wrong ? random.Next(-300, 300) : 1,
            step,
            hasAll: true
        );
        using var first = Saved.Reopened(open.Database);
        using var second = Saved.Reopened(other.Database);

        var plan = Merge(open, other);

        var gone = open.Database.Root.DeletedObjects?.Items.Select(note => note.Id!.Value)
            .Except((open.Database.Meta.CustomIcons?.Items ?? []).Select(icon => icon.Id!.Value))
            .ToHashSet()
            ?? [];
        var result = MergeContent.Versions(open.Database, gone);
        var before = MergeContent
            .Versions(first, gone)
            .Union(MergeContent.Versions(second, gone))
            .ToHashSet();
        Assert.Empty(result.Except(before));

        var deleted = Ids(plan, item => item.Kind == MergeKind.Deleted && !item.IsGroup);
        var dropped = Ids(plan, item => item.DroppedVersions > 0);
        Assert.DoesNotContain(before.Except(result), version =>
            !deleted.Contains(version.Id) && !dropped.Contains(version.Id)
        );
        Assert.Empty(open.Entries.Select(entry => entry.Id!.Value).Intersect(deleted));

        var groups = open.Root.WithGroups().Select(group => group.Id!.Value).ToHashSet();
        var deletedGroups = Ids(plan, item => item.Kind == MergeKind.Deleted && item.IsGroup);
        Assert.Equal(
            Groups(first).Union(Groups(second)).Except(groups).Order(),
            deletedGroups.Order()
        );
    }

    private static HashSet<Guid> Ids(IMergePlan plan, Func<MergeItem, bool> isMeant) =>
        [.. plan.Items.Where(isMeant).Select(item => item.Id)];

    private static IEnumerable<Guid> Groups(KdbxDatabase database) =>
        database.Root.Group.WithGroups().Select(group => group.Id!.Value);

    private static void Apply(IMergePlan plan, KdbxDatabase database)
    {
        using (plan)
        {
            Assert.Equal(MergeOutcome.Applied, plan.Apply(() => { }, Cancel));
            Assert.False(database.IsClosed);
        }
    }

    /// <summary>What both versions come from.</summary>
    private KdbxDatabase Start(SeededRandom random, int versions, int minor)
    {
        var start = Open();
        At(0);
        start.Editor.SetHistoryLimits(versions, -1);
        start.Database.MarkSaved(start.Database.Header with { Minor = minor });
        Edit(random, start, 15, -500, 2, hasAll: true);
        return start.Database;
    }

    /// <summary>Makes edits a number of hours apart.</summary>
    private void Edit(SeededRandom random, Side side, int count, int start, int step, bool hasAll)
    {
        var edits = new RandomEdits(random, hasAll);
        for (var i = 1; i <= count; i++)
        {
            At(1000 + start + (step * i) + (step == 0 ? random.Next(2) : 0));
            edits.Next(side.Database, side.Editor);
        }
    }

    private static int Number(string name, int usual) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out var number) ? number : usual;
}

using System.Runtime.InteropServices;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Merging;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// Files made to take long. The steps of a plan are counted, not its time: twice as much content takes
/// about twice as many. And a cancel in the middle of any of them arrives as one.
/// </summary>
public sealed class MergeCostTests : MergeTest
{
    private const int Count = 200;

    public static TheoryData<string> Contents =>
        [
            "inner fields",
            "header fields",
            "public data",
            "unknown elements",
            "custom data",
            "data of a group",
            "icons",
            "notes",
            "versions of one second",
            "versions",
            "fields",
            "groups in the bin",
            "nested groups in the bin",
            "circles",
            "chain of icons",
        ];

    /// <summary>All of one name or one second, the worst case for a search among them.</summary>
    [Theory]
    [MemberData(nameof(Contents))]
    public void Twice_the_content_takes_twice_the_steps(string content)
    {
        var once = Steps(content, Count);
        var twice = Steps(content, 2 * Count);

        Assert.InRange(twice, 0, (once * 5 / 2) + 100);
    }

    public static TheoryData<string> Named => ["notes", "groups", "entries", "icons"];

    /// <summary>
    /// The hash code of a UUID in .NET is an XOR of its parts, so that anybody can make many with the same one.
    /// Every search among them would then compare with each.
    /// </summary>
    [Theory]
    [MemberData(nameof(Named))]
    public void Chosen_uuids_take_no_more_steps_than_others(string content)
    {
        Assert.Equal(Hostile(1).GetHashCode(), Hostile(2).GetHashCode());
        const int count = 5000;

        var usual = Comparisons(_ => Guid.NewGuid());
        var chosen = Comparisons(Hostile);

        Assert.InRange(chosen, 0, usual + (count / 10));

        long Comparisons(Func<int, Guid> id)
        {
            var (open, other) = Both();
            FillNamed(open, content, count, i => id(2 * i));
            FillNamed(other, content, count, i => id((2 * i) + 1));
            var planner = Planner(open, other, Cancel);
            using var plan = planner.Run();
            return planner.Ids.Comparisons;
        }
    }

    /// <summary>
    /// The hash code of a time in .NET has no secret. One that only adds it to that of the content would let a
    /// file choose times that all fall into one place of a table.
    /// </summary>
    [Fact]
    public void The_hash_code_of_a_version_does_not_follow_that_of_its_time()
    {
        var first = new VersionMark(new(1, 2, 3, 4), default, Hour(0));

        Assert.All(Enumerable.Range(1, 20), hour =>
        {
            var next = first with { Modified = Hour(hour) };
            Assert.NotEqual(
                unchecked(Hour(hour).GetHashCode() - Hour(0).GetHashCode()),
                unchecked(next.GetHashCode() - first.GetHashCode())
            );
        });
        Assert.Equal(first.GetHashCode(), (first with { }).GetHashCode());
    }

    /// <summary>
    /// None of these loops makes a digest for each item. A cancel in one is heard at the next item.
    /// </summary>
    [Theory]
    [MemberData(nameof(Named))]
    [InlineData("repeated notes")]
    public void A_cancel_among_uuids_is_heard_at_once(string content)
    {
        var (open, other) = Both();
        // The same in both, or no two would be compared.
        FillNamed(open, content, Count, Hostile);
        FillNamed(other, content, Count, Hostile);
        var all = Planner(open, other, Cancel);
        all.Run()!.Dispose();
        Assert.InRange(all.Ids.Comparisons, Count, long.MaxValue);
        for (var at = 1L; at <= all.Ids.Comparisons; at += Count / 7)
        {
            using var cancel = new CancellationTokenSource();
            var planner = Planner(open, other, cancel.Token);
            planner.Ids.Before = count =>
            {
                if (count == at)
                {
                    cancel.Cancel();
                }
            };

            Assert.ThrowsAny<OperationCanceledException>(planner.Run);
            Assert.InRange(planner.Ids.Comparisons, at, at + 4);
        }
    }

    /// <summary>A sort hides what its comparison throws, so nothing in it may ask.</summary>
    [Theory]
    [MemberData(nameof(Contents))]
    public void A_cancel_at_any_step_arrives_as_one(string content)
    {
        var (open, other) = Both();
        Fill(open, 0, content, 12);
        Fill(other, 1, content, 12);
        var steps = Planner(open, other, Cancel);
        steps.Run()!.Dispose();
        for (var at = 1L; at <= steps.Digests; at++)
        {
            using var cancel = new CancellationTokenSource();
            var planner = Planner(open, other, cancel.Token);
            var last = 0L;
            planner.BeforeDigest = count =>
            {
                last = count;
                if (count == at)
                {
                    cancel.Cancel();
                }
            };

            Assert.ThrowsAny<OperationCanceledException>(planner.Run);
            Assert.Equal(at, last);
        }
    }

    /// <summary>
    /// The search for icons that nothing needs any more ends after a few passes. What a longer chain
    /// leaves stays, so nothing is lost.
    /// </summary>
    [Fact]
    public void A_long_chain_of_icons_keeps_what_is_left()
    {
        var (open, other) = Both();
        Fill(open, 0, "chain of icons", 30);
        Fill(other, 1, "chain of icons", 30);
        using var plan = Plan(open.Database, other.Database);

        Assert.Equal(MergeOutcome.Applied, plan.Apply(() => { }, Cancel));

        var icons = open.Database.Meta.CustomIcons!.Items.Select(icon => icon.Id).ToHashSet();
        Assert.InRange(icons.Count, 15, 30);
        Assert.All(open.Root.Groups.Select(group => group.CustomIcon).OfType<Guid>(), icon =>
            Assert.Contains(icon, icons)
        );
    }

    private static Guid Hostile(int number)
    {
        Span<int> parts = [number, number, 1, 2];
        return new(MemoryMarshal.AsBytes(parts));
    }

    private static void FillNamed(Side side, string content, int count, Func<int, Guid> id)
    {
        var database = side.Database;
        switch (content)
        {
            case "notes" or "repeated notes":
                var repeats = content == "notes" ? 1 : 2;
                (database.Root.DeletedObjects ??= new()).ItemList.AddRange(
                    Each(count, i => new KdbxDeletedObject
                    {
                        Id = id(i / repeats),
                        DeletionTime = Hour(0),
                    })
                );
                break;
            case "groups":
                side.Root.GroupList.AddRange(
                    Each(count, i => new KdbxGroup { Id = id(i), Times = Times(0) })
                );
                break;
            case "entries":
                side.Root.EntryList.AddRange(
                    Each(count, i => new KdbxEntry { Id = id(i), Times = Times(0) })
                );
                break;
            default:
                (database.Meta.CustomIcons ??= new()).ItemList.AddRange(
                    Each(count, i => new KdbxIcon { Id = id(i), Data = Value(database, 0) })
                );
                break;
        }
    }

    private long Steps(string content, int count)
    {
        var (open, other) = Both();
        Fill(open, 0, content, count);
        Fill(other, 1, content, count);
        var planner = Planner(open, other, Cancel);
        using var plan = planner.Run();
        Assert.NotNull(plan);
        return planner.Digests;
    }

    private static MergePlanner Planner(Side open, Side other, CancellationToken cancel) =>
        new(open.Database, other.Database, new KdbxLimits(), cancel);

    private static void Fill(Side side, int number, string content, int count)
    {
        var database = side.Database;
        switch (content)
        {
            case "inner fields" or "header fields" or "public data":
                FillHeaders(database, number, content, count);
                break;
            case "unknown elements":
                foreach (var i in Enumerable.Range(0, count))
                {
                    side.Root.AddUnknown(
                        new UnknownElement(i, "Mock", [new AttributeText("a", $"{i} {number}")], [])
                    );
                }
                break;
            case "custom data" or "data of a group":
                var data =
                    content == "custom data"
                        ? database.Meta.CustomData ??= new()
                        : side.Root.CustomData ??= new();
                data.ItemList.AddRange(
                    Each(count, i => new KdbxCustomData
                    {
                        Key = "a",
                        Value = Value(database, i + (number * i)),
                    })
                );
                break;
            case "icons":
                (database.Meta.CustomIcons ??= new()).ItemList.AddRange(
                    Each(count, i => new KdbxIcon { Id = Id(1, i), Data = Value(database, number) })
                );
                break;
            case "notes":
                (database.Root.DeletedObjects ??= new()).ItemList.AddRange(
                    Each(count, i => new KdbxDeletedObject
                    {
                        Id = Id(i % 3, number),
                        DeletionTime = Hour(i),
                    })
                );
                break;
            case "versions of one second" or "versions":
                (database.Meta.HistoryMaxItems, database.Meta.HistoryMaxSize) = (-1, -1);
                var entry = NewEntry(0, number + 1);
                entry.History = new();
                entry.History.ItemList.AddRange(Each(count, i => new KdbxEntry
                    {
                        Id = entry.Id,
                        Tags = $"{(2 * i) + number}",
                        Times = new() { Modified = content == "versions" ? Hour(i) : Hour(0) },
                    }));
                side.Root.EntryList.Add(entry);
                break;
            case "fields":
                var fields = NewEntry(0, number + 1);
                fields.FieldList.AddRange(
                    Each(count, i => new KdbxField
                    {
                        Key = "a",
                        Value = Value(database, i + number),
                    })
                );
                side.Root.EntryList.Add(fields);
                break;
            case "groups in the bin" or "nested groups in the bin":
                FillBin(side, number, content[0] == 'n', count);
                break;
            case "circles":
                for (var i = 0; i < count; i++)
                {
                    var (outer, inner) = (
                        NewGroup((2 * i) + number, 1),
                        NewGroup((2 * i) + 1 - number, 1)
                    );
                    outer.GroupList.Add(inner);
                    side.Root.GroupList.Add(outer);
                }
                break;
            default:
                FillChain(database, number, count);
                break;
        }
    }

    private static void FillHeaders(KdbxDatabase database, int number, string content, int count)
    {
        var header = content switch
        {
            "header fields" => new KdbxHeader
            {
                Summary = database.FileHeader.Summary,
                UnknownFields = Each(count, i => new UnknownField(77, new[] { (byte)i })),
            },
            "public data" => new KdbxHeader
            {
                Summary = database.FileHeader.Summary,
                PublicCustomData = new VariantItems(
                    Each(count, i => new VariantItem(VariantType.Bytes, "a", new[] { (byte)i }))
                ),
            },
            _ => database.FileHeader,
        };
        IReadOnlyList<UnknownInnerField> inner =
            content == "inner fields"
                ? Each(count, i => new UnknownInnerField(77, Value(database, i)))
                : [];
        using var none = new SecretPool(new Budget(new KdbxLimits(), CancellationToken.None));
        using var from = new KdbxDatabase(database.Pool, none, 0)
        {
            FileHeader = header,
            InnerCipher = database.InnerCipher,
            UnknownInnerFields = inner,
            Attachments = database.Attachments,
            Meta = database.Meta,
            Root = database.Root,
            ReadOnlyReasons = [],
        };
        database.Take(from);
        database.Meta.SettingsChanged = Hour(number);
    }

    /// <summary>One version threw away what the other changed later.</summary>
    private static void FillBin(Side side, int number, bool isNested, int count)
    {
        var bin = NewGroup(-1, 0);
        side.Root.GroupList.Add(bin);
        side.Database.Meta.RecycleBin = bin.Id;
        var into = side.Root;
        for (var i = 0; i < count; i++)
        {
            var group = NewGroup(i, 0);
            group.Times!.LocationChanged = Hour(number == 0 ? 1 : 0);
            group.EntryList.Add(NewEntry(i, number == 0 ? 0 : 2));
            (number == 0 ? bin : into).GroupList.Add(group);
            into = isNested && i % 100 != 99 ? group : side.Root;
        }
    }

    /// <summary>
    /// Each icon is kept by a group that loses once the icon before it is gone, so that each pass finds one.
    /// </summary>
    private static void FillChain(KdbxDatabase database, int number, int count)
    {
        var (icons, notes) = (
            (database.Meta.CustomIcons ??= new()).ItemList,
            (database.Root.DeletedObjects ??= new()).ItemList
        );
        var groups = database.Root.Group.GroupList;
        for (var i = 0; i <= count; i++)
        {
            if (i % 2 == number)
            {
                icons.Add(
                    new()
                    {
                        Id = Id(1, i),
                        Data = Value(database, 1),
                        LastModificationTime = Hour(0),
                    }
                );
            }
            else
            {
                notes.Add(new() { Id = Id(1, i), DeletionTime = Hour(1) });
            }
        }
        var first = NewGroup(0, number == 0 ? 1 : 2);
        first.CustomIcon = number == 0 ? Id(1, 0) : null;
        groups.Add(first);
        using var digest = new ContentDigest(CancellationToken.None);
        for (var i = 1; i <= count; i++)
        {
            for (var text = 0; ; text++)
            {
                // The one with icon i wins while the icon before it lives.
                var (keeps, loses) = (NewGroup(i, 1), NewGroup(i, 1));
                (keeps.CustomIcon, loses.CustomIcon, loses.Notes) = (
                    Id(1, i),
                    Id(1, i - 1),
                    $"{text}"
                );
                digest.DeadIcons = new HashSet<Guid>();
                if (digest.Compare(keeps, loses) <= 0)
                {
                    continue;
                }
                digest.DeadIcons = new HashSet<Guid> { Id(1, i - 1) };
                if (digest.Compare(keeps, loses) < 0)
                {
                    groups.Add(i % 2 == number ? keeps : loses);
                    break;
                }
            }
        }
    }

    private static KdbxGroup NewGroup(int number, int hour) =>
        new()
        {
            Id = Id(2, number),
            Name = "Mock",
            Times = Times(hour),
        };

    private static KdbxEntry NewEntry(int number, int hour) =>
        new() { Id = Id(3, number), Times = Times(hour) };

    private static KdbxTimes Times(int hour) =>
        new() { Modified = Hour(hour), LocationChanged = Hour(0) };

    private static T[] Each<T>(int count, Func<int, T> make) =>
        [.. Enumerable.Range(0, count).Select(make)];

    private static Guid Id(int kind, int number) => new(number, (short)kind, 0, new byte[8]);

    private static SecretValue Value(KdbxDatabase database, int number)
    {
        using var buffer = new SecretBuffer();
        number.TryFormat(
            buffer.GetSpan(16),
            out var length,
            provider: System.Globalization.CultureInfo.InvariantCulture
        );
        buffer.Advance(length);
        return database.Pool.Take(buffer, isProtected: false);
    }
}

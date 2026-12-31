using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// Another client opened its copy and dated the settings by that. Nobody knows then when they were changed, so
/// those of a version with a real time hold.
/// </summary>
public sealed class MergeSweptSettingTests : RescueTest
{
    /// <summary>The hour at which the client opened its copy.</summary>
    private const int Swept = 50;

    /// <summary>What <see cref="Values"/> has of the settings; the rest stands in the headers and the document.</summary>
    private const int Settings = 6;

    /// <summary>The kinds a plan names when all values differ.</summary>
    private static readonly MergeSettingKind[] _kinds =
    [
        MergeSettingKind.Color,
        MergeSettingKind.HistoryLimits,
        MergeSettingKind.MaintenanceDays,
        MergeSettingKind.KeyChangeAdvice,
        MergeSettingKind.MemoryProtection,
        MergeSettingKind.CustomData,
        // In the settings, in the header, in the encrypted header, in the document.
        MergeSettingKind.UnknownContent,
        MergeSettingKind.PublicData,
        MergeSettingKind.UnknownContent,
        MergeSettingKind.UnknownContent,
        MergeSettingKind.UnknownContent,
    ];

    /// <summary>
    /// The value with the real time, its hour, whether the client's user changed an entry before the last
    /// opening, both ways to merge.
    /// </summary>
    public static MatrixTheoryData<int, int, bool, bool> Cases =>
        new([1, 2], [0, 20], [false, true], [false, true]);

    /// <summary>
    /// Each value is there twice, or a rule that takes the higher one would do. What the client's user set before
    /// its last opening loses too, and the plan names it.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void What_has_a_real_time_holds(int value, int hour, bool isChanged, bool isTurned)
    {
        var (now, copy, third) = (Version(value, hour), Version(3 - value, 0), Version(value, 0));
        if (isChanged)
        {
            At(40);
            Assert.True(Mock.Set(copy.Editor, copy.Entries.Single(), "Notes", "40", false));
        }
        Sweep.Run(copy.Database, Hour(Swept));
        var expected = Values(now);
        AssertNamed(now, copy, isTurned, isTurned ? MergeSide.Other : MergeSide.Open);

        // The same copy once more says nothing new.
        for (var i = 0; i < 3; i++)
        {
            now = Joined(now, copy, isTurned);
            Check(now);
            Assert.Equal(Hour(hour), now.Database.Meta.SettingsChanged);
        }
        third = Joined(third, now, isTurned);
        Check(third);
        Sweep.Run(copy.Database, Hour(Swept + 40));
        Check(Joined(now, copy, isTurned));
        Check(Joined(copy, third, isTurned));

        void Check(Side side) => Assert.Equal(expected, Values(side));
    }

    /// <summary>A change after the opening has a time of its own.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void What_the_client_changed_after_its_opening_holds(
        int value,
        int hour,
        bool isChanged,
        bool isTurned
    )
    {
        var (now, copy) = (Version(value, hour), Version(3 - value, 0));
        Sweep.Run(copy.Database, Hour(Swept));
        copy.Database.Meta.SettingsChanged = Hour(isChanged ? 60 : Swept).AddSeconds(1);

        for (var i = 0; i < 2; i++)
        {
            now = Joined(now, copy, isTurned);
            Assert.Equal(Values(copy), Values(now));
        }
    }

    /// <summary>
    /// Two copies of the client: the higher limits and more protection. The result counts as opened at the first
    /// time, so a real one holds against it.
    /// </summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void Of_two_openings_nothing_gets_weaker(int value, bool isTurned)
    {
        var (one, two) = (Version(value, 0), Version(3 - value, 0));
        Sweep.Run(one.Database, Hour(Swept));
        Sweep.Run(two.Database, Hour(30));
        AssertNamed(one, two, isTurned, null);

        var now = Joined(one, two, isTurned);

        var expected = Values(now)[..Settings];
        Assert.Equal(
            ["color #000002", "limit 2", "days 2", "advice 2", "title True"],
            expected[..5]
        );
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(Hour(30), now.Database.Meta.SettingsChanged);
            now = Joined(now, i == 0 ? one : two, isTurned);
            Assert.Equal(expected, Values(now)[..Settings]);
        }
        // Each copy gets the result, and they are the same then.
        (one, two) = (Joined(one, now, isTurned), Joined(two, now, isTurned));
        Assert.Equal(expected, Values(one)[..Settings]);
        Assert.Equal(expected, Values(two)[..Settings]);

        var known = Version(1, 5);
        Assert.Equal(Values(known), Values(Joined(known, now, isTurned)));
    }

    /// <summary>A version without any time, such as one of KDBX 3.1 by some clients, is as unknown.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void Against_no_time_nothing_gets_weaker(int value, bool isTurned)
    {
        var (now, copy) = (Version(value, 0), Version(3 - value, 0));
        now.Database.Meta.SettingsChanged = null;
        Sweep.Run(copy.Database, Hour(Swept));

        for (var i = 0; i < 3; i++)
        {
            now = Joined(now, copy, isTurned);
            Assert.Equal(
                ["color #000002", "limit 2", "days 2", "advice 2", "title True"],
                Values(now)[..5]
            );
            Assert.Null(now.Database.Meta.SettingsChanged);
        }
    }

    /// <summary>The plan names each value, and that the other one goes.</summary>
    private static void AssertNamed(Side one, Side two, bool isTurned, MergeSide? source)
    {
        var (open, other) = isTurned ? (two, one) : (one, two);
        using var plan = Plan(open.Database, other.Database);
        Assert.Equal(_kinds, plan.Settings.Select(setting => setting.Kind));
        Assert.All(plan.Settings, setting => Assert.True(setting.IsLost));
        if (source is { } known)
        {
            Assert.All(plan.Settings, setting => Assert.Equal(known, setting.Source));
        }
    }

    /// <summary>Two groups and an entry, and one value for all that has no time of its own.</summary>
    private Side Version(int value, int hour)
    {
        var unknown = $"<Mock>{value}</Mock>";
        var file = MockFile.Version4(
            MockFile
                .Wrap(
                    "<Group><UUID>AwAAAAAAAAAAAAAAAAAAAA==</UUID>"
                        + MockFile.Entry("<String><Key>Title</Key><Value>Mock</Value></String>")
                        + "</Group><Group><UUID>BAAAAAAAAAAAAAAAAAAAAA==</UUID></Group>",
                    $"<Color>#00000{value}</Color><HistoryMaxItems>{value}</HistoryMaxItems>"
                        + $"<MaintenanceHistoryDays>{value}</MaintenanceHistoryDays>"
                        + $"<MasterKeyChangeRec>{value}</MasterKeyChangeRec><MemoryProtection>"
                        + $"<ProtectTitle>{value == 2}</ProtectTitle></MemoryProtection><CustomData>"
                        + $"<Item><Key>mock</Key><Value>{value}</Value></Item></CustomData>{unknown}",
                    unknown
                )
                .Replace("</KeePassFile>", $"{unknown}</KeePassFile>", StringComparison.Ordinal)
        );
        file.Plus(77, [(byte)value]).Plus(12, MockFile.Dictionary((0x18, "mock", [(byte)value])));
        file.InnerFields.Add((88, [(byte)value]));
        var database = Keep(MockDocument.Open(file));
        database.Meta.SettingsChanged = Hour(hour);
        foreach (var group in database.Root.Group.WithGroups())
        {
            group.Times = Times();
            foreach (var entry in group.Entries)
            {
                entry.Times = Times();
            }
        }
        return new(database, Mock.Editor(database, Clock));

        static KdbxTimes Times() =>
            new()
            {
                Created = Hour(0),
                Modified = Hour(0),
                LocationChanged = Hour(0),
            };
    }

    private static string[] Values(Side side)
    {
        var (database, meta) = (side.Database, side.Database.Meta);
        return
        [
            $"color {meta.Color}",
            $"limit {meta.HistoryMaxItems}",
            $"days {meta.MaintenanceHistoryDays}",
            $"advice {meta.MasterKeyChangeRec}",
            $"title {meta.MemoryProtection!.Title}",
            $"data {Assert.Single(meta.CustomData!.Items).Value.Text()}",
            $"public {Assert.Single(database.FileHeader.PublicCustomData!.Items).Value.Span[0]}",
            $"header {Assert.Single(database.FileHeader.UnknownFields).Value.Span[0]}",
            $"inner {Assert.Single(database.UnknownInnerFields).Value.Bytes()[0]}",
            $"unknown {Unknown(meta)} {Unknown(database.Root)} {Unknown(database)}",
        ];

        static string Unknown(KdbxNode node) =>
            Assert.Single(Assert.Single(node.UnknownElements).Content).Text!.Text();
    }
}

using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// Three devices that change one entry and merge with one file over many rounds. Each merge names everything
/// that is gone, and once nobody edits any more no merge changes anything.
/// </summary>
public sealed class MergeRoundsTests : MergeTest
{
    private const int Devices = 3;
    private const int Rounds = 30;

    /// <summary>
    /// Two spread everything. With a limit for the size, a large version that goes can make room for older ones
    /// in the next.
    /// </summary>
    private const int QuietTurns = 4;

    /// <summary>The seeds of each case; a failure names its own.</summary>
    private const int Seeds = 5;

    /// <summary>
    /// The limits of number and size, and the first seed. Many short cases, as one that is long looks like a hang.
    /// </summary>
    public static MatrixTheoryData<(int Items, int Size), int> Cases =>
        new([(3, -1), (10, -1), (3, 60), (10, 200), (-1, 200), (0, -1)], [1, 6, 11, 16]);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Nothing_goes_without_a_word_and_all_come_to_rest(
        (int Items, int Size) limits,
        int first
    )
    {
        var (items, size) = limits;
        At(0);
        var editor = Mock.Editor(Base, Clock);
        editor.SetHistoryLimits(items, size);
        var entry = Mock.Entry(editor, Base.Root.Group, ("Notes", "0.", false));
        for (var seed = first; seed < first + Seeds; seed++)
        {
            try
            {
                Run(new SeededRandom(seed), entry, items, size);
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"Seed {seed}, {items}, {size}", e);
            }
        }
    }

    private void Run(SeededRandom random, KdbxEntry entry, int items, int size)
    {
        Side[] devices = [Open(), Open(), Open()];
        var file = Open();
        for (var round = 1; round <= Rounds; round++)
        {
            var number = random.Next(Devices);
            var device = devices[number];
            for (var edits = random.Next(4); edits > 0; edits--)
            {
                // The clock of one device is behind.
                At((10 * round) - edits - (number == 0 ? 25 : 0));
                device.Set(entry, "Notes", $"{round}-{edits}.{Filling(random, size)}");
            }
            if (random.Next(2) == 0)
            {
                file = Sync(device, file, entry, items);
            }
        }
        for (var turn = 0; turn < QuietTurns * Devices; turn++)
        {
            file = Sync(devices[turn % Devices], file, entry, items);
        }
        foreach (var device in devices)
        {
            using var plan = Plan(device.Database, file.Database);
            Assert.True(plan.IsEmpty, Describe(plan));
        }
        Array.ForEach(devices, device => device.Database.Dispose());
        file.Database.Dispose();
    }

    /// <summary>Some texts are larger than the limit alone.</summary>
    private static string Filling(SeededRandom random, int size) =>
        size < 0 ? ""
        : random.Next(4) == 0 ? new string('x', size + 50)
        : new string('x', random.Next(40));

    /// <summary>Merges the file into a device and saves it.</summary>
    private Side Sync(Side device, Side file, KdbxEntry entry, int items)
    {
        var before = Versions(device.Entry(entry)).Union(Versions(file.Entry(entry))).ToHashSet();
        var most = Math.Max(Count(device), Count(file));
        using var plan = Plan(device.Database, file.Database);

        Assert.Equal(MergeOutcome.Applied, plan.Apply(() => { }, Cancel));

        var after = Versions(device.Entry(entry));
        Assert.Empty(after.Except(before));
        Assert.Equal(before.Except(after).Count(), plan.Items.Sum(item => item.DroppedVersions));
        Assert.InRange(Count(device), 0, items < 0 ? int.MaxValue : Math.Max(items, most));
        file.Database.Dispose();
        return Open(device.Database);

        int Count(Side side) => side.Entry(entry).History?.Items.Count ?? 0;
    }

    private static HashSet<string> Versions(KdbxEntry entry) =>
        [.. entry.WithVersions().Select(each => MockContent.Field(each, "Notes").Text())];
}

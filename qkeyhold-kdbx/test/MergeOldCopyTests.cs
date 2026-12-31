using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// Three devices that change, throw away, restore and delete an entry and a group, and merge with one file. Now
/// and then a device merges a copy from many rounds ago. After each merge the last action that a version knows
/// decides, and in the end no merge changes anything.
/// </summary>
public sealed class MergeOldCopyTests : RescueTest
{
    private const int Devices = 3;
    private const int Rounds = 40;

    /// <summary>The seeds of each case; a failure names its own.</summary>
    private const int Seeds = 5;

    /// <summary>The times of all throws and deletions.</summary>
    private readonly HashSet<int> _throws = [];
    private readonly HashSet<int> _deletions = [];

    /// <summary>Whether a wrong clock moved both at first.</summary>
    private bool _isAhead;

    /// <summary>Whether no limit drops a version, which can be the only one that shows a change.</summary>
    private bool _hasAll;

    /// <summary>The limit of versions and the first seed. Many short cases, as one that is long looks like a hang.</summary>
    public static MatrixTheoryData<int, int> Cases => new([-1, 3, 0], [1, 6, 11, 16]);

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_last_action_decides_whatever_old_copy_comes(int versions, int first) =>
        RunAll(versions, first);

    /// <summary>
    /// A wrong clock moved both once, later than all that follows. The times do not say any more which of two
    /// actions came first, but a throw holds when the other version has nothing that the thrower did not know.
    /// </summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void A_throw_holds_after_a_move_dated_ahead(int versions)
    {
        _isAhead = true;
        At(20 * Rounds);
        Editor.Move(One, Editor.AddGroup(Base.Root.Group, "Three"));
        Editor.Move(Entry, Editor.AddGroup(Base.Root.Group, "Four"));
        RunAll(versions, first: 1);
    }

    private void RunAll(int versions, int first)
    {
        Editor.SetHistoryLimits(versions, -1);
        _hasAll = versions < 0;
        if (!_isAhead)
        {
            // What happens to the entry would count for a group around it.
            Editor.Move(Entry, Two);
        }
        // All have the same bin.
        Editor.Recycle(Mock.Entry(Editor, Base.Root.Group), "Bin");
        for (var seed = first; seed < first + Seeds; seed++)
        {
            try
            {
                _throws.Clear();
                _deletions.Clear();
                Run(new SeededRandom(seed));
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"Seed {seed}, {versions}", e);
            }
        }
    }

    private void Run(SeededRandom random)
    {
        Copy[] devices = [.. Enumerable.Range(0, Devices).Select(_ => new Copy(Open(), [], []))];
        var file = new Copy(Open(), [], []);
        List<Copy> old = [file];
        for (var round = 1; round <= Rounds; round++)
        {
            var number = random.Next(Devices);
            var device = devices[number];
            for (var i = random.Next(3); i < 3; i++)
            {
                Act(random, device, (10 * round) + i);
            }
            if (random.Next(3) == 0)
            {
                devices[number] = device = Join(device, old[random.Next(old.Count)]);
            }
            if (random.Next(2) == 0)
            {
                devices[number] = Join(device, file);
                file = Saved(devices[number]);
                old.Add(file);
            }
        }
        for (var turn = 0; turn < 3 * Devices; turn++)
        {
            devices[turn % Devices] = Join(devices[turn % Devices], file);
            file = Saved(devices[turn % Devices]);
        }
        foreach (var device in devices)
        {
            using var plan = Plan(device.Side.Database, file.Side.Database);
            Assert.True(plan.IsEmpty, Describe(plan));
        }
    }

    /// <summary>Does one thing with the entry or the group. The times of all actions differ.</summary>
    private void Act(SeededRandom random, Copy copy, int hour)
    {
        var isGroup = random.Next(2) == 0;
        var side = copy.Side;
        if (isGroup ? side.Find(One) is null : side.Find(Entry) is null)
        {
            return;
        }
        var isInBin = IsInBin(side, isGroup);
        At(hour);
        switch (random.Next(8))
        {
            case 0 or 1 or 2 when !isInBin:
                Recycle(side, isGroup, hour);
                _throws.Add(hour);
                break;
            case 0 or 1 when isGroup:
                side.Editor.Restore(side.Group(One));
                break;
            case 0 or 1:
                side.Editor.Restore(side.Entry(Entry));
                break;
            case 2 when isGroup:
                return;
            case 2:
                side.Editor.Delete(side.Entry(Entry));
                _deletions.Add(hour);
                break;
            // A group has no history that would show an earlier change.
            case 3 or 4 when !isInBin || !isGroup:
                Change(side, isGroup, hour);
                break;
            default:
                return;
        }
        copy.Known(isGroup).Add(hour);
    }

    private Copy Saved(Copy copy) =>
        new(Open(copy.Side.Database), [.. copy.Entries], [.. copy.Groups]);

    private Copy Join(Copy device, Copy from)
    {
        var (one, two) = (device.Side, from.Side);
        var before = Versions(one).Union(Versions(two)).ToHashSet();
        var (open, other) = (Open(one.Database), Open(two.Database));
        using var plan = Plan(open.Database, other.Database);
        Assert.Equal(MergeOutcome.Applied, plan.Apply(() => { }, Cancel));

        CheckEntry(device, from, open);
        CheckGroup(device, from, open);
        if (open.Find(Entry) is not null)
        {
            Assert.Equal(
                before.Except(Versions(open)).Count(),
                plan.Items.Where(item => item.Id == Entry.Id).Sum(item => item.DroppedVersions)
            );
        }
        return new Copy(
            Open(open.Database),
            [.. device.Entries, .. from.Entries],
            [.. device.Groups, .. from.Groups]
        );
    }

    private void CheckEntry(Copy one, Copy two, Side result)
    {
        var last = one.Entries.Union(two.Entries).DefaultIfEmpty().Max();
        Assert.True(
            _isAhead || _deletions.Contains(last) == (result.Find(Entry) is null),
            $"Deletion, {Describe(one, two)}"
        );
        if (one.Side.Find(Entry) is not null && two.Side.Find(Entry) is not null)
        {
            Check(one, two, result, isGroup: false);
        }
    }

    private void CheckGroup(Copy one, Copy two, Side result) =>
        Check(one, two, result, isGroup: true);

    /// <summary>
    /// The version that knows the throw of the other and has it outside is right, or the last action that only
    /// one of them knows.
    /// </summary>
    private void Check(Copy one, Copy two, Side result, bool isGroup)
    {
        var (isIn, isInThere) = (IsInBin(one.Side, isGroup), IsInBin(two.Side, isGroup));
        if (isIn == isInThere)
        {
            Assert.True(isIn == IsInBin(result, isGroup), $"Both agree, {Describe(one, two)}");
            return;
        }
        var (outside, thrown) = isIn ? (two, one) : (one, two);
        if (_isAhead && !outside.Known(isGroup).IsSubsetOf(thrown.Known(isGroup)))
        {
            return;
        }
        var last = thrown.Known(isGroup).Where(_throws.Contains).Max();
        var isRescue = outside.Known(isGroup).Contains(last);
        var isLater =
            isRescue
            || outside.Known(isGroup).Except(thrown.Known(isGroup)).Any(time => time > last);
        if (isLater && !isRescue && !_hasAll)
        {
            return;
        }
        Assert.True(isLater != IsInBin(result, isGroup), $"{isGroup}, {Describe(one, two)}");
    }

    /// <summary>All actions that each of the two knows, a throw with T and a deletion with D.</summary>
    private string Describe(Copy one, Copy two) =>
        string.Join(
            " | ",
            new[] { one.Entries, two.Entries, one.Groups, two.Groups }.Select(known =>
                string.Join(
                    ' ',
                    known
                        .Order()
                        .Select(time =>
                            _throws.Contains(time) ? $"T{time}"
                            : _deletions.Contains(time) ? $"D{time}"
                            : $"{time}"
                        )
                )
            )
        );

    private bool IsInBin(Side side, bool isGroup) =>
        Parent(side, isGroup).Id == side.Database.Meta.RecycleBin;

    private HashSet<string> Versions(Side side) =>
        side.Find(Entry) is { } entry
            ? [.. entry.WithVersions().Select(each => $"{each.Times!.Modified}")]
            : [];

    /// <summary>A copy of the database, with the times of all actions that led to it.</summary>
    private sealed record Copy(Side Side, HashSet<int> Entries, HashSet<int> Groups)
    {
        internal HashSet<int> Known(bool isGroup) => isGroup ? Groups : Entries;
    }
}

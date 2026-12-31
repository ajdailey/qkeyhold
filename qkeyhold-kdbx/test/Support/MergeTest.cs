using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Merging;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>A database that two programs opened and changed.</summary>
public abstract class MergeTest : IDisposable
{
    private readonly List<IDisposable> _databases = [];

    private protected static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private protected MockClock Clock { get; } = new();

    /// <summary>The first version, and what both were opened from.</summary>
    private protected KdbxDatabase Base { get; } = Mock.New();

    private protected MergeTest()
    {
        // The writer dates a new database by the real clock.
        var (meta, root) = (Base.Meta, Base.Root.Group.Times!);
        (meta.SettingsChanged, meta.DatabaseNameChanged) = (Hour(0), Hour(0));
        (meta.DatabaseDescriptionChanged, meta.DefaultUserNameChanged) = (Hour(0), Hour(0));
        (meta.RecycleBinChanged, meta.EntryTemplatesGroupChanged) = (Hour(0), Hour(0));
        (root.Created, root.Modified) = (Hour(0), Hour(0));
        (root.Accessed, root.LocationChanged) = (Hour(0), Hour(0));
    }

    public void Dispose()
    {
        _databases.ForEach(each => each.Dispose());
        Base.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Moves the clock of all editors to an hour.</summary>
    private protected void At(int hour) =>
        Clock.Now = new DateTimeOffset(2025, 1, 2, 0, 0, 0, TimeSpan.Zero).AddHours(hour);

    private protected static DateTime Hour(int hour) =>
        new DateTime(2025, 1, 2, 0, 0, 0, DateTimeKind.Utc).AddHours(hour);

    private protected T Keep<T>(T database)
        where T : IDisposable
    {
        _databases.Add(database);
        return database;
    }

    /// <summary>Opens the base, or another database, once more.</summary>
    private protected Side Open(KdbxDatabase? from = null)
    {
        var database = Keep(Saved.Reopened(from ?? Base));
        return new Side(database, Mock.Editor(database, Clock));
    }

    private protected (Side Open, Side Other) Both() => (Open(), Open());

    private protected static IMergePlan Plan(KdbxDatabase open, KdbxDatabase other) =>
        Assert.IsType<MergePlanResult.Planned>(new KdbxMerger().Plan(open, other, Cancel)).Plan;

    private protected static MergeRefusal Refusal(KdbxDatabase open, KdbxDatabase other) =>
        Assert.IsType<MergePlanResult.Refused>(new KdbxMerger().Plan(open, other, Cancel)).Reason;

    /// <summary>
    /// Merges the other version into the open one, and a copy of the open one into a copy of the other, and
    /// checks what is true for every merge.
    /// </summary>
    /// <returns>The plan, for its items.</returns>
    private protected IMergePlan Merge(Side open, Side other, bool isSymmetric = true)
    {
        using var first = Saved.Reopened(open.Database);
        using var second = Saved.Reopened(other.Database);
        var plan = Keep(Plan(open.Database, other.Database));

        // The plan changed neither.
        Assert.Empty(ModelComparison.Differences(first, open.Database));
        Assert.Empty(ModelComparison.Differences(second, other.Database));

        var (revision, adopted) = (open.Database.Revision, 0);
        Assert.Equal(MergeOutcome.Applied, plan.Apply(() => adopted++, Cancel));
        Assert.Equal(1, adopted);
        Assert.Equal(revision + (plan.IsEmpty ? 0 : 1), open.Database.Revision);
        Assert.Empty(ModelComparison.Differences(second, other.Database));
        Assert.Empty(
            open.Root.AllVersions()
                .Intersect<object>(other.Root.AllVersions(), ReferenceEqualityComparer.Instance)
        );
        if (!plan.ChangesDatabase)
        {
            Assert.Equal(
                MergeContent.Of(first, hasTraces: false),
                MergeContent.Of(open.Database, hasTraces: false)
            );
        }

        // Nothing in it belongs to the other version any more, and a save keeps it.
        other.Database.Dispose();
        using var saved = Saved.Reopened(open.Database);
        Assert.Empty(ModelComparison.Differences(open.Database, saved));

        // Merging again brings nothing new.
        using (var twice = Saved.Reopened(open.Database))
        using (var again = Plan(twice, second))
        {
            Assert.Equal(MergeOutcome.Applied, again.Apply(() => { }, Cancel));
            // The limits can drop a version that the merge before kept above them.
            var hasHistory = !again.Items.Any(item => item.DroppedVersions > 0);
            Assert.Equal(
                MergeContent.Of(open.Database, hasHistory: hasHistory),
                MergeContent.Of(twice, hasHistory: hasHistory)
            );
        }
        using (var same = Plan(saved, open.Database))
        {
            Assert.True(same.IsEmpty);
        }

        if (isSymmetric)
        {
            using var reverse = Plan(second, first);
            Assert.Equal(MergeOutcome.Applied, reverse.Apply(() => { }, Cancel));
            Assert.Equal(
                MergeContent.Of(open.Database, Guid.Empty, !plan.IsEmpty),
                MergeContent.Of(second, Guid.Empty, !plan.IsEmpty)
            );
        }
        return plan;
    }

    private protected static string Describe(IMergePlan plan) =>
        string.Join(
            ", ",
            [
                .. plan.Items.Select(item =>
                    $"{item.Kind} {(item.IsGroup ? "group" : "entry")} {item.Source}"
                    + (item.ChangesDatabase ? "!" : "")
                    + (item.Parts == MergeParts.None ? "" : $" ({item.Parts})")
                ),
                .. plan.Settings.Select(setting =>
                    $"{setting.Kind} {setting.Source}" + (setting.ChangesDatabase ? "!" : "")
                ),
            ]
        );

    /// <summary>One of the two versions.</summary>
    internal sealed record Side(KdbxDatabase Database, KdbxEditor Editor)
    {
        internal KdbxGroup Root => Database.Root.Group;

        internal IEnumerable<KdbxEntry> Entries =>
            Root.WithGroups().SelectMany(group => group.Entries);

        internal KdbxEntry Entry(KdbxEntry same) => Entries.Single(entry => entry.Id == same.Id);

        internal KdbxEntry? Find(KdbxEntry same) =>
            Entries.SingleOrDefault(entry => entry.Id == same.Id);

        internal KdbxGroup Group(KdbxGroup same) =>
            Root.WithGroups().Single(group => group.Id == same.Id);

        internal KdbxGroup? Find(KdbxGroup same) =>
            Root.WithGroups().SingleOrDefault(group => group.Id == same.Id);

        internal KdbxGroup Parent(KdbxEntry same) =>
            Root.WithGroups().Single(group => group.Entries.Any(entry => entry.Id == same.Id));

        internal KdbxGroup Parent(KdbxGroup same) =>
            Root.WithGroups().Single(group => group.Groups.Any(each => each.Id == same.Id));

        internal void Set(KdbxEntry same, string name, string value) =>
            Assert.True(Mock.Set(Editor, Entry(same), name, value, name == "Password"));
    }
}

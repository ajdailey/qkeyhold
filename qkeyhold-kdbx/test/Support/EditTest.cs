using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>
/// A test of <see cref="KdbxEditor"/> on a new database. Every edit is made as a whole, and what is
/// saved after it opens as it was.
/// </summary>
public abstract class EditTest : IDisposable
{
    private protected EditTest() => Editor = Mock.Editor(Database, Clock);

    private protected MockClock Clock { get; } = new();

    private protected KdbxDatabase Database { get; } = Mock.New();

    private protected KdbxEditor Editor { get; }

    private protected KdbxGroup Root => Database.Root.Group;

    /// <summary>Every edit has to leave a database that is written and read again.</summary>
    public void Dispose()
    {
        using (Database)
        using (var again = Saved.Reopened(Database))
        {
            Assert.Empty(ModelComparison.Differences(Database, again));
        }
        GC.SuppressFinalize(this);
    }

    private protected static void Refused(EditError error, Action edit) =>
        Assert.Equal(error, Assert.Throws<EditException>(edit).Error);

    private protected void Later() => Clock.Now = Clock.Now.AddHours(1);

    private protected KdbxEntry Entry(string title, params (string, string, bool)[] fields) =>
        Mock.Entry(Editor, Root, [("Title", title, false), .. fields]);
}

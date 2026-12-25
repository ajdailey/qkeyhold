using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>
/// Every step of a save with everything that can end it and everything that can happen to the file. After
/// each one a whole version is left: under the name, or in a file that is still there.
/// </summary>
public abstract class SaveEndingTests(int count) : EndingTest
{
    /// <summary>
    /// The steps before the first move, and those that follow one the drive reported as a failure.
    /// </summary>
    protected static TheoryData<string, bool, Ending, Happening> CasesFor(int count)
    {
        var data = new TheoryData<string, bool, Ending, Happening>();
        foreach (var step in Enum.GetValues<SaveStep>())
        {
            if (count == 0 && step == SaveStep.Pruned)
            {
                // Nothing is pruned.
                continue;
            }
            foreach (var ending in Enum.GetValues<Ending>())
            {
                foreach (var what in Enum.GetValues<Happening>())
                {
                    if (IsPossible(step, ending, what) && what != Happening.IsMovedLate)
                    {
                        data.Add($"{step}", false, ending, what);
                    }
                    if (step is SaveStep.RightsCopied or SaveStep.ComparedAgain)
                    {
                        data.Add($"{step}", true, ending, what);
                    }
                }
            }
        }
        return data;
    }

    /// <summary>Runs one case.</summary>
    protected async Task CheckAsync(string step, bool isTried, Ending ending, Happening what)
    {
        var at = Enum.Parse<SaveStep>(step);

        var result = await RunAsync(
            at,
            isTried,
            ending,
            what,
            LinkFor(what),
            FilePath,
            count,
            isNew: false
        );

        var name = File.Exists(FilePath) ? File.ReadAllText(FilePath) : null;
        var backups = BackupFiles();
        var text = $"{result}, {name}, backups {string.Join('|', backups)}";
        // Before, nothing of ours has the old version, and the new one is in memory.
        var hasBackup =
            count > 0
            && (
                at >= SaveStep.BackedUp
                || (at == SaveStep.Compared && ending is Ending.Nothing or Ending.Time)
            );
        if (name != Old && (hasBackup || (count > 0 && name == Second)))
        {
            Assert.True(backups is [Old], text);
        }
        // Once a move was tried, the drive can have done anything with the old version.
        if (isTried && name != Old)
        {
            Assert.True(name == New || Kept().Contains(New), text);
        }
        if (isTried && name != Old && name != New)
        {
            // The result names the file with the new version.
            Assert.True(result is SaveResult.KeptAside or SaveResult.Unknown, text);
        }
        if (what == Happening.LinkChanges)
        {
            LinkIsLeft(result, at, isTried, ending, hasBackup, name, backups, text);
            return;
        }
        // The save cannot know it when nothing can be read.
        if (name == Old && what != Happening.IsUnreadable)
        {
            Assert.True(result is not SaveResult.Saved, text);
            Assert.True(backups is [], text);
            Assert.Equal(["mock.kdbx"], Left());
        }
        if (what == Happening.IsUnreadable && isTried && name == Old)
        {
            Assert.True(result is SaveResult.Unknown, text);
            Assert.Contains(New, Kept());
        }
        if (name == New && what != Happening.IsUnreadable)
        {
            Assert.True(result is SaveResult.Saved, text);
            Assert.Equal(["mock.kdbx"], Left());
        }
        if (IsGone(what) && at < SaveStep.ComparedAgain && !isTried && result is not null)
        {
            Assert.True(result is SaveResult.Failed, text);
        }
    }

    /// <summary>
    /// The path of the user leads to the file of somebody else, so the save cannot prove anything about its
    /// own, and a backup stays that nobody needs.
    /// </summary>
    private static void LinkIsLeft(
        SaveResult? result,
        SaveStep at,
        bool isTried,
        Ending ending,
        bool hasBackup,
        string? name,
        string[] backups,
        string text
    )
    {
        // A second try copies the rights after its look.
        var isCompared = at == SaveStep.ComparedAgain || (isTried && at == SaveStep.RightsCopied);
        var isMoved =
            at >= SaveStep.Moved || (isCompared && ending is Ending.Nothing or Ending.Time);
        Assert.Equal(isMoved ? New : Old, name);
        Assert.Equal(hasBackup ? [Old] : [], backups);
        if (isMoved)
        {
            Assert.True(
                ending == Ending.Fault
                    ? result == new SaveResult.Changed(false)
                    : result is SaveResult.Saved,
                text
            );
        }
        else if (isTried)
        {
            Assert.True(result is SaveResult.KeptAside, text);
        }
        else if (ending is Ending.Nothing or Ending.Time)
        {
            Assert.Equal(new SaveResult.Changed(false), result);
        }
        else
        {
            Assert.True(result is null or SaveResult.Failed or SaveResult.Changed, text);
        }
    }

    /// <summary>The path the user chose.</summary>
    private string LinkFor(Happening what)
    {
        var link = what switch
        {
            Happening.LinkChanges => Folder.File("link.kdbx"),
            Happening.DriveWithLinkIsGone => Path.Combine(Home, "link.kdbx"),
            _ => null,
        };
        if (link is null)
        {
            return FilePath;
        }
        Links.ToFile(link, FilePath);
        return link;
    }
}

/// <summary>With the number of backups the program starts with.</summary>
public sealed class SaveEndingWithBackupsTests() : SaveEndingTests(5)
{
    /// <summary>Every step.</summary>
    public static TheoryData<string, bool, Ending, Happening> Cases => CasesFor(5);

    [Theory]
    [MemberData(nameof(Cases))]
    public Task A_whole_version_is_left(string step, bool isTried, Ending ending, Happening what) =>
        CheckAsync(step, isTried, ending, what);
}

/// <summary>Without backups, where only the file of the new version is left.</summary>
public sealed class SaveEndingWithoutBackupsTests() : SaveEndingTests(0)
{
    /// <summary>Every step but the last, which such a save does not have.</summary>
    public static TheoryData<string, bool, Ending, Happening> Cases => CasesFor(0);

    [Theory]
    [MemberData(nameof(Cases))]
    public Task A_whole_version_is_left(string step, bool isTried, Ending ending, Happening what) =>
        CheckAsync(step, isTried, ending, what);
}

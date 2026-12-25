using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>The same for a database that is new: no file of another program is replaced.</summary>
public sealed class NewDatabaseEndingTests : EndingTest
{
    /// <summary>The steps such a save has.</summary>
    public static TheoryData<string, bool, Ending, Happening> Cases
    {
        get
        {
            var data = new TheoryData<string, bool, Ending, Happening>();
            foreach (var step in Enum.GetValues<SaveStep>())
            {
                if (
                    step
                    is SaveStep.Compared
                        or SaveStep.BackedUp
                        or SaveStep.RightsCopied
                        or SaveStep.Pruned
                )
                {
                    continue;
                }
                foreach (var ending in Enum.GetValues<Ending>())
                {
                    foreach (var what in Enum.GetValues<Happening>())
                    {
                        // There is no file to take or to lead to before the move.
                        var fits =
                            what
                                is not (
                                    Happening.LinkChanges
                                    or Happening.DriveWithLinkIsGone
                                    or Happening.IsMovedLate
                                )
                            && (what != Happening.IsTaken || step == SaveStep.Moved);
                        if (fits && IsPossible(step, ending, what))
                        {
                            data.Add($"{step}", false, ending, what);
                        }
                        if (
                            step == SaveStep.ComparedAgain
                            && (fits || what == Happening.IsMovedLate)
                        )
                        {
                            data.Add($"{step}", true, ending, what);
                        }
                    }
                }
            }
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Nothing_is_replaced_and_no_version_is_lost(
        string step,
        bool isTried,
        Ending ending,
        Happening what
    )
    {
        var at = Enum.Parse<SaveStep>(step);
        var path = Path.Combine(Home, "new.kdbx");

        var result = await RunAsync(at, isTried, ending, what, path, path, 5, isNew: true);

        var name = File.Exists(path) ? File.ReadAllText(path) : null;
        var kept = Kept();
        var text = $"{result}, {name}, kept {string.Join('|', kept)}";
        if (!IsGone(what))
        {
            Assert.Equal(Old, File.ReadAllText(FilePath));
        }
        if (at < SaveStep.Moved && what is Happening.IsWritten or Happening.IsSavedByOther)
        {
            Assert.Equal(what == Happening.IsWritten ? Theirs : Second, name);
            Assert.True(result is not SaveResult.Saved, text);
        }
        if (name == New && what != Happening.IsUnreadable)
        {
            Assert.True(result is SaveResult.Saved, text);
        }
        var isProven = name is null && !IsGone(what) && what != Happening.IsUnreadable;
        if (isTried && !isProven)
        {
            Assert.True(name == New || kept.Contains(New), text);
        }
        if (!isTried && at < SaveStep.Moved && !IsGone(what))
        {
            // The new version is in memory, and no move can have been made.
            Assert.True(kept is [], text);
            Assert.Equal(name is null ? ["mock.kdbx"] : ["mock.kdbx", "new.kdbx"], Left());
        }
    }
}

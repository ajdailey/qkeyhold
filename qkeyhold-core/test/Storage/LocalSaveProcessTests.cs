using System.Diagnostics;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>Saves in a process of its own, which is killed or meets a limit of the account.</summary>
public sealed class LocalSaveProcessTests : StoreTest
{
    private const string FolderVariable = "QKEYHOLD_TEST_SAVE_FOLDER";
    private const string StepVariable = "QKEYHOLD_TEST_SAVE_STEP";

    public static TheoryData<SaveStepName> Steps => [.. Enum.GetValues<SaveStepName>()];

    /// <summary>Runs only when named, by the test below, with a limit of 1 MiB for each file.</summary>
    [Fact(Explicit = true)]
    public async Task Reaches_the_size_limit()
    {
        OsTraits.Current.SurviveSizeLimit();
        var folder = Environment.GetEnvironmentVariable(FolderVariable)!;
        var store = StoreAt(Path.Combine(folder, "data", "backups"));
        var path = Path.Combine(folder, "home", "mock.kdbx");
        var text = Environment.GetEnvironmentVariable(StepVariable) == "large" ? Large : New;
        await File.WriteAllTextAsync(
            Path.Combine(folder, "result"),
            $"{await SaveAsync(store, text, path)}",
            Cancel
        );
    }

    private static readonly string Large = new('x', 2 << 20);

    /// <summary>The system ends a program at this limit unless it asks for a failure instead.</summary>
    [Theory]
    [InlineData("small", nameof(SaveError.BackupFailed))]
    [InlineData("large", nameof(SaveError.TooLarge))]
    public async Task A_limit_of_the_account_is_a_result(string size, string error)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no such limit.");
        File.WriteAllText(FilePath, Large);

        var (code, text) = await ChildTest.RunAsync(
            typeof(LocalSaveProcessTests),
            nameof(Reaches_the_size_limit),
            1024,
            [
                (FolderVariable, Folder.Path),
                (StepVariable, size),
                .. ChildTest.Temporary(Folder.Path),
            ]
        );

        Assert.True(code == 0, $"{code} {text}");
        Assert.Contains(error, File.ReadAllText(Folder.File("result")), StringComparison.Ordinal);
        Assert.Equal(Large, File.ReadAllText(FilePath));
        Assert.Equal(["mock.kdbx"], Left());
    }

    /// <summary>Runs only when named, by the test below, and ends in the middle of a save.</summary>
    [Fact(Explicit = true)]
    public async Task Dies()
    {
        var folder = Environment.GetEnvironmentVariable(FolderVariable)!;
        var last = Enum.Parse<SaveStep>(Environment.GetEnvironmentVariable(StepVariable)!);
        var path = Path.Combine(folder, "home", "mock.kdbx");
        var store = StoreAt(Path.Combine(folder, "data", "backups"));
        store.Step = step =>
        {
            if (step == last)
            {
                using var self = Process.GetCurrentProcess();
                self.Kill();
                self.WaitForExit();
            }
        };
        await SaveAsync(store, New, path);
    }

    [Theory]
    [MemberData(nameof(Steps))]
    public async Task A_killed_save_leaves_a_whole_version_and_the_next_one_cleans_up(
        SaveStepName name
    )
    {
        var (code, text) = await ChildTest.RunAsync(
            typeof(LocalSaveProcessTests),
            nameof(Dies),
            [
                (FolderVariable, Folder.Path),
                (StepVariable, name.ToString()),
                .. ChildTest.Temporary(Folder.Path),
            ]
        );

        Assert.True(code != 0, text);
        await HeldFiles.ReleasedAsync(Folder.Path);
        var isMoved = name >= SaveStepName.Moved;
        Assert.Equal(isMoved ? New : Old, File.ReadAllText(FilePath));
        var left = Left().Where(each => each != "mock.kdbx").ToArray();
        Assert.Equal(isMoved ? 0 : 1, left.Length);
        // From then on the system can have been in the middle of the move.
        var isKept = name is SaveStepName.Protected or SaveStepName.ComparedAgain;
        if (isKept)
        {
            Assert.Equal(New, File.ReadAllText(Path.Combine(Home, left[0])));
            File.SetLastWriteTimeUtc(Path.Combine(Home, left[0]), DateTime.UtcNow.AddDays(-2));
        }

        string[] foreign =
        [
            "~qkeyhold-mine.tmp",
            "~qkeyhold-0123456789abcdef0123456789abcdef.tmp.txt",
            "other.tmp",
        ];
        foreach (var each in foreign)
        {
            File.WriteAllText(Path.Combine(Home, each), "");
        }
        foreach (var each in Directory.GetFiles(Home, "*.tmp*"))
        {
            File.SetLastWriteTimeUtc(each, DateTime.UtcNow.AddDays(-2));
        }
        // That of a save which runs on another computer.
        const string young = "~qkeyhold-0123456789abcdef0123456789abcdef.tmp";
        File.WriteAllText(Path.Combine(Home, young), "");

        Is<SaveResult.Saved>(await SaveAsync(Store()));
        Assert.Equal(
            new[] { "mock.kdbx", young }
                .Concat(foreign)
                .Concat(isKept ? left : [])
                .Order(StringComparer.Ordinal),
            Left()
        );
    }
}

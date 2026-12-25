using System.Diagnostics;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>
/// Something fails or interferes after each step of a save. Then the old or the new version stands whole
/// under its name, the result says which, and only a killed process leaves something behind.
/// </summary>
public sealed class LocalSaveFaultTests : StoreTest
{
    private const string FolderVariable = "QKEYHOLD_TEST_SAVE_FOLDER";
    private const string StepVariable = "QKEYHOLD_TEST_SAVE_STEP";

    public static TheoryData<SaveStepName> Steps => [.. Enum.GetValues<SaveStepName>()];

    /// <summary>After the last step nothing can fail.</summary>
    public static TheoryData<SaveStepName> Failing =>
        [.. Enum.GetValues<SaveStepName>().Except([SaveStepName.Pruned])];

    [Theory]
    [MemberData(nameof(Failing))]
    public async Task An_error_of_the_drive_is_a_result(SaveStepName name)
    {
        var store = Store();
        FailOnce(store, name, () => new IOException("mock"));

        var result = await SaveAsync(store);

        switch (name)
        {
            case SaveStepName.Moved:
                Saved(store, result);
                break;
            default:
                NotSaved(store);
                Assert.Equal(
                    name switch
                    {
                        SaveStepName.Compared or SaveStepName.BackedUp => SaveError.BackupFailed,
                        SaveStepName.RightsCopied => SaveError.RightsNotCopied,
                        _ => SaveError.Failed,
                    },
                    Is<SaveResult.Failed>(result).Error
                );
                break;
        }
    }

    /// <summary>A defect of the program passes through and leaves nothing behind either.</summary>
    [Theory]
    [MemberData(nameof(Steps))]
    public async Task Another_exception_leaves_one_whole_version(SaveStepName name)
    {
        var store = Store();
        FailOnce(store, name, () => new InvalidOperationException("mock"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => SaveAsync(store));

        if (name < SaveStepName.Moved)
        {
            NotSaved(store);
        }
        else
        {
            Saved(store, null);
        }
    }

    [Theory]
    [MemberData(nameof(Steps))]
    public async Task A_cancel_before_the_move_saves_nothing_and_a_later_one_has_no_effect(
        SaveStepName name
    )
    {
        var store = Store();
        using var cancel = new CancellationTokenSource();
        store.Step = step =>
        {
            if (step == (SaveStep)name)
            {
                cancel.Cancel();
            }
        };
        var stamp = await StampAsync(store);
        var save = store.SaveAsync(Reference(store), new MockContent(New), stamp, cancel.Token);

        if (name < SaveStepName.Moved)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => save.Bounded());
            NotSaved(store);
        }
        else
        {
            Saved(store, await save.Bounded());
        }
    }

    /// <summary>
    /// Another program changes the file. After <see cref="SaveStep.ComparedAgain"/> nothing of ours looks
    /// at the file again, so that step is the gap no test can close.
    /// </summary>
    [Theory]
    [MemberData(nameof(Interferences))]
    public async Task A_change_of_another_program_is_never_lost(
        SaveStepName name,
        Interference interference
    )
    {
        var store = Store();
        var written = File.GetLastWriteTimeUtc(FilePath);
        store.Step = step =>
        {
            if (step == (SaveStep)name)
            {
                Interfere(interference, written);
            }
        };

        var result = await SaveAsync(store);

        var isGone = interference is Interference.Deletes or Interference.Renames;
        if (name < SaveStepName.Moved)
        {
            Assert.Equal(new SaveResult.Changed(isGone), result);
            // Nothing else can be left of the old version.
            Assert.Equal(name >= SaveStepName.Compared ? [Old] : [], Backups(store));
        }
        else
        {
            Is<SaveResult.Saved>(result);
            Assert.Equal([Old], Backups(store));
        }
        Assert.Equal(
            isGone ? null : Theirs,
            File.Exists(FilePath) ? File.ReadAllText(FilePath) : null
        );
        Assert.DoesNotContain(Left(), each => each.EndsWith(".tmp", StringComparison.Ordinal));
        if (interference == Interference.Renames)
        {
            Assert.Equal(
                name < SaveStepName.Moved ? Old : New,
                File.ReadAllText(Path.Combine(Home, "renamed.kdbx"))
            );
        }
    }

    /// <summary>
    /// A move that fails for a while, as over a file a scanner holds, is tried again; one that fails to
    /// the end leaves the old version.
    /// </summary>
    [Theory]
    [InlineData(3, true)]
    [InlineData(int.MaxValue, false)]
    public async Task A_held_file_is_tried_again_for_a_while(int refusals, bool isSaved)
    {
        var store = Store(new HeldTarget(refusals));
        if (!isSaved)
        {
            Clock.Step = OsTraits.Patience / 4;
        }

        var result = await SaveAsync(store);

        if (isSaved)
        {
            Saved(store, result);
        }
        else
        {
            Assert.Equal(new SaveResult.Failed(SaveError.Held), result);
            NotSaved(store);
        }
    }

    /// <summary>An error no other try cures is reported at once, and as what it is.</summary>
    [Fact]
    public async Task A_fault_of_the_drive_is_not_a_held_file()
    {
        // 5: the number of a fault in input or output.
        var os = new HeldTarget(int.MaxValue, failure: new IOException("mock", 5));
        var store = Store(os);

        Assert.Equal(new SaveResult.Failed(SaveError.Failed), await SaveAsync(store));

        Assert.Equal(1, os.Refused);
        NotSaved(store);
    }

    /// <summary>The database is untouched, so nothing may say that it is gone.</summary>
    [Fact]
    public async Task A_temporary_file_that_vanishes_is_no_missing_database()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Files of the test run are not held there.");
        var store = Store();
        store.Step = step =>
        {
            if (step == SaveStep.BackedUp)
            {
                File.Delete(Directory.GetFiles(Home, "*.tmp").Single());
            }
        };

        Assert.Equal(new SaveResult.Failed(SaveError.Failed), await SaveAsync(store));

        NotSaved(store);
    }

    /// <summary>A link that leads to one file for the comparison and to another one for the move.</summary>
    [Fact]
    public async Task A_link_that_changes_at_the_start_never_costs_the_other_file()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Needs links that are replaced in one step.");
        var link = Path.Combine(Home, "link.kdbx");
        var other = Path.Combine(Home, "other.kdbx");
        File.WriteAllText(other, Theirs);
        Links.ToFile(link, FilePath);
        var store = Store(backups: 0);
        var stamp = await StampAsync(store);
        using var end = new CancellationTokenSource();
        var flips = Task.Run(
            () =>
            {
                for (var i = 0; !end.IsCancellationRequested; i++)
                {
                    var next = Path.Combine(Home, "next");
                    Links.ToFile(next, i % 2 == 0 ? other : FilePath);
                    File.Move(next, link, overwrite: true);
                }
            },
            Cancel
        );

        // Fewer rounds on a slow drive, or the watchdog takes them for a hang.
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < 300 && Stopwatch.GetElapsedTime(start).TotalSeconds < 30; i++)
        {
            await store
                .SaveAsync(Reference(store, link), new MockContent(Old), stamp, Cancel)
                .Bounded();
            Assert.Equal(Theirs, File.ReadAllText(other));
        }

        await end.CancelAsync();
        await flips.Bounded();
    }

    /// <summary>
    /// A program that synchronizes the folder takes up every other name at once, and can hold the file. The
    /// first moves fail, so that the names stay for a while.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Other_programs_see_one_temporary_file_and_the_database(bool isNew)
    {
        var path = isNew ? Path.Combine(Home, "new.kdbx") : FilePath;
        var store = Store(new HeldTarget(3));
        var stamp = isNew ? null : await StampAsync(store);
        var seen = new List<(SaveStep Step, string[] Names)>();
        store.Step = step => seen.Add((step, [.. Left().Except(["mock.kdbx"])]));

        Is<SaveResult.Saved>(
            await store.SaveAsync(Reference(store, path), new MockContent(New), stamp, Cancel)
        );

        Assert.Equal(isNew ? 1 : 4, seen.Count(each => each.Step == SaveStep.ComparedAgain));
        Assert.All(seen, each =>
        {
            if (each.Step >= SaveStep.Moved)
            {
                Assert.Equal(isNew ? ["new.kdbx"] : [], each.Names);
                return;
            }
            var name = Assert.Single(each.Names);
            Assert.StartsWith("~", name, StringComparison.Ordinal);
            Assert.EndsWith(".tmp", name, StringComparison.Ordinal);
        });
    }

    /// <summary>The user takes rights away while the save runs.</summary>
    [Fact]
    public async Task Rights_that_change_late_are_kept()
    {
        UnixMode.SkipUnlessKept(Home);
        const UnixFileMode mine = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        UnixMode.Set(FilePath, mine | UnixFileMode.GroupRead);
        var store = Store();
        store.Step = step =>
        {
            if (step == SaveStep.RightsCopied)
            {
                UnixMode.Set(FilePath, mine);
            }
        };

        Saved(store, await SaveAsync(store));

        Assert.Equal(mine, UnixMode.Of(FilePath));
    }

    /// <summary>The rights are copied once more after the last look, which must not lengthen the gap.</summary>
    [Fact]
    public async Task A_change_while_the_rights_are_copied_is_not_replaced()
    {
        var os = new LateChange(() => File.WriteAllText(FilePath, Theirs));

        Assert.Equal(new SaveResult.Changed(false), await SaveAsync(Store(os)));

        Assert.Equal(Theirs, File.ReadAllText(FilePath));
        Assert.Equal(["mock.kdbx"], Left());
    }

    /// <summary>The names have to be on the drive before the step that relies on them.</summary>
    [Fact]
    public async Task The_folders_are_flushed_around_the_move()
    {
        var os = new Recorder();
        var store = Store(os);

        Is<SaveResult.Saved>(await SaveAsync(store));

        // The first three are the names of the folders the save created.
        var folder = store.BackupFolder(Reference(store));
        Assert.Equal(
            [
                BackupRoot,
                Path.GetDirectoryName(BackupRoot)!,
                Folder.Path,
                folder,
                BackupRoot,
                "replace",
                Home,
            ],
            os.Calls
        );
    }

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
            typeof(LocalSaveFaultTests),
            nameof(Reaches_the_size_limit),
            1024,
            [(FolderVariable, Folder.Path), (StepVariable, size)]
        );

        Assert.True(code == 0, $"{code} {text}");
        Assert.Contains(error, File.ReadAllText(Folder.File("result")), StringComparison.Ordinal);
        Assert.Equal(Large, File.ReadAllText(FilePath));
        Assert.Equal(["mock.kdbx"], Left());
    }

    [Fact]
    public async Task A_backup_that_fails_stops_the_save()
    {
        // A file in the place of the folder.
        Directory.CreateDirectory(Path.GetDirectoryName(BackupRoot)!);
        File.WriteAllText(BackupRoot, "");
        var store = Store();

        var result = Is<SaveResult.Failed>(await SaveAsync(store));

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(SaveError.BackupFailed, result.Error);
        }
        Assert.Equal(Old, File.ReadAllText(FilePath));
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
            typeof(LocalSaveFaultTests),
            nameof(Dies),
            (FolderVariable, Folder.Path),
            (StepVariable, name.ToString()),
            // Its own temporary folder, which nothing deletes after the kill, goes with this one.
            ("TMPDIR", Folder.Path),
            ("TEMP", Folder.Path),
            ("TMP", Folder.Path),
            // The pipes of the runtime would stay as well.
            ("DOTNET_EnableDiagnostics", "0")
        );

        Assert.True(code != 0, text);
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

    private static void FailOnce(LocalStore store, SaveStepName name, Func<Exception> failure)
    {
        var isDone = false;
        store.Step = step =>
        {
            if (step == (SaveStep)name && !isDone)
            {
                isDone = true;
                throw failure();
            }
        };
    }

    private void Interfere(Interference interference, DateTime written)
    {
        switch (interference)
        {
            case Interference.Writes:
                File.WriteAllText(FilePath, Theirs);
                break;
            case Interference.WritesUnnoticeably:
                File.WriteAllText(FilePath, Theirs);
                File.SetLastWriteTimeUtc(FilePath, written);
                break;
            case Interference.Replaces:
                var other = Folder.File("other");
                File.WriteAllText(other, Theirs);
                File.Move(other, FilePath, overwrite: true);
                break;
            case Interference.Deletes:
                File.Delete(FilePath);
                break;
            default:
                File.Move(FilePath, Path.Combine(Home, "renamed.kdbx"));
                break;
        }
    }

    private void Saved(LocalStore store, SaveResult? result)
    {
        if (result is not null)
        {
            Is<SaveResult.Saved>(result);
        }
        Assert.Equal(New, File.ReadAllText(FilePath));
        Assert.Equal([Old], Backups(store));
        Assert.Equal(["mock.kdbx"], Left());
    }

    private void NotSaved(LocalStore store)
    {
        Assert.Equal(Old, File.ReadAllText(FilePath));
        Assert.Empty(Backups(store));
        Assert.Equal(["mock.kdbx"], Left());
    }

    /// <summary>Another program holds the database during the first moves.</summary>
    private sealed class HeldTarget(int refusals, IOException? failure = null) : PassThroughTraits
    {
        private int _left = refusals;

        internal int Refused { get; private set; }

        public override void ReplaceFile(string source, string target, TimeSpan patience)
        {
            if (_left > 0)
            {
                _left--;
                Refused++;
                throw failure ?? Held();
            }
            base.ReplaceFile(source, target, patience);
        }
    }

    /// <summary>Another program acts during the second copy of the rights.</summary>
    private sealed class LateChange(Action change) : PassThroughTraits
    {
        private int _copies;

        public override void CopyAccess(string source, string target)
        {
            base.CopyAccess(source, target);
            if (++_copies == 2)
            {
                change();
            }
        }
    }

    /// <summary>Notes the flushes and the replacement in their order.</summary>
    private sealed class Recorder : PassThroughTraits
    {
        internal List<string> Calls { get; } = [];

        public override void FlushFolder(string folder)
        {
            Calls.Add(folder);
            base.FlushFolder(folder);
        }

        public override void ReplaceFile(string source, string target, TimeSpan patience)
        {
            Calls.Add("replace");
            base.ReplaceFile(source, target, patience);
        }
    }

    /// <summary>What another program does with the file.</summary>
    public enum Interference
    {
        Writes,

        /// <summary>With the same length and time.</summary>
        WritesUnnoticeably,
        Replaces,
        Deletes,
        Renames,
    }

    /// <summary>The steps, public for the names of the cases.</summary>
    public enum SaveStepName
    {
        Created = SaveStep.Created,
        Written = SaveStep.Written,
        Flushed = SaveStep.Flushed,
        Checked = SaveStep.Checked,
        Closed = SaveStep.Closed,
        Compared = SaveStep.Compared,
        BackedUp = SaveStep.BackedUp,
        RightsCopied = SaveStep.RightsCopied,
        Protected = SaveStep.Protected,
        ComparedAgain = SaveStep.ComparedAgain,
        Moved = SaveStep.Moved,
        Pruned = SaveStep.Pruned,
    }

    /// <summary>Every step but the gap, with every interference.</summary>
    public static TheoryData<SaveStepName, Interference> Interferences
    {
        get
        {
            var data = new TheoryData<SaveStepName, Interference>();
            foreach (var step in Enum.GetValues<SaveStepName>())
            {
                foreach (var each in Enum.GetValues<Interference>())
                {
                    if (step != SaveStepName.ComparedAgain)
                    {
                        data.Add(step, each);
                    }
                }
            }
            return data;
        }
    }
}

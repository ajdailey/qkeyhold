using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>What can end a save, and what can happen to the file at the same moment.</summary>
public abstract class EndingTest : StoreTest
{
    /// <summary>What a second session saves.</summary>
    private protected const string Second = "second one";

    /// <summary>What ends the save.</summary>
    public enum Ending
    {
        Nothing,
        Fault,
        Cancel,
        Time,
    }

    /// <summary>What happens to the file at the same moment.</summary>
    public enum Happening
    {
        Nothing,
        IsTaken,
        IsWritten,

        /// <summary>The file is there, but every look fails.</summary>
        IsUnreadable,

        /// <summary>Another session saves, or waits for the turn in vain.</summary>
        IsSavedByOther,

        /// <summary>The backups are on another drive.</summary>
        DriveIsGone,

        /// <summary>The link the user chose leads to another file.</summary>
        LinkChanges,

        /// <summary>A link on the drive is gone together with it.</summary>
        DriveWithLinkIsGone,

        /// <summary>The move that was reported as a failure is made.</summary>
        IsMovedLate,
    }

    private protected string Other => Folder.File("other.kdbx");

    private string Away => Folder.File("away");

    private protected static bool IsGone(Happening what) =>
        what is Happening.DriveIsGone or Happening.DriveWithLinkIsGone;

    /// <summary>
    /// Whether a case can occur: Windows renames no folder with an open file. The time matters only from the
    /// backup on, and no fault follows the last step.
    /// </summary>
    private protected static bool IsPossible(SaveStep step, Ending ending, Happening what) =>
        (step >= SaveStep.Closed || !IsGone(what))
        && (step >= SaveStep.BackedUp || ending != Ending.Time)
        && (step != SaveStep.Pruned || ending != Ending.Fault);

    /// <summary>
    /// Runs a save in which both happen after a step. The chosen path is that of the user, the other one
    /// that of the file it leads to. Null when it was canceled.
    /// </summary>
    private protected async Task<SaveResult?> RunAsync(
        SaveStep at,
        bool isTried,
        Ending ending,
        Happening what,
        string chosen,
        string path,
        int backups,
        bool isNew
    )
    {
        File.WriteAllText(Other, Theirs);
        using var cancel = new CancellationTokenSource();
        var os = new HeldOnce(path, isTried);
        var store = Store(os, backups);
        var isDone = false;
        store.Step = now =>
        {
            if (now != at || isDone || isTried != os.IsTried)
            {
                return;
            }
            isDone = true;
            if (what == Happening.IsUnreadable)
            {
                os.IsUnreadable = true;
            }
            else if (what == Happening.IsSavedByOther)
            {
                Task.Run(() => SaveOtherAsync(path, backups, isNew), Cancel)
                    .GetAwaiter()
                    .GetResult();
            }
            else
            {
                Happen(what, chosen, path);
            }
            End(ending, cancel);
        };
        var stamp = isNew ? null : await StampAsync(store, chosen);
        SaveResult? result = null;
        try
        {
            result = await store
                .SaveAsync(Reference(store, chosen), new MockContent(New), stamp, cancel.Token)
                .Bounded();
        }
        catch (OperationCanceledException) when (ending == Ending.Cancel)
        {
            // Not saved.
        }
        Assert.True(isDone);
        Assert.Equal(Theirs, File.ReadAllText(Other));
        return result;
    }

    private async Task SaveOtherAsync(string path, int backups, bool isNew)
    {
        var store = StoreAt(BackupRoot, backups: backups);
        // It gives up at once when it has to wait.
        store.Clock = new ManualClock { Step = OsTraits.Patience };
        var stamp = isNew || !File.Exists(path) ? null : await StampAsync(store, path);
        await store.SaveAsync(Reference(store, path), new MockContent(Second), stamp, Cancel);
    }

    private void Happen(Happening what, string chosen, string path)
    {
        switch (what)
        {
            case Happening.IsTaken:
                File.Delete(path);
                break;
            case Happening.IsWritten:
                File.WriteAllText(path, Theirs);
                break;
            case Happening.DriveIsGone or Happening.DriveWithLinkIsGone:
                Directory.Move(Home, Away);
                break;
            case Happening.LinkChanges:
                File.Delete(chosen);
                Links.ToFile(chosen, Other);
                break;
            case Happening.IsMovedLate:
                var kept = Directory.GetFiles(Home, "~qkeyhold-unsaved-*").Single();
                File.Move(kept, path, overwrite: true);
                break;
            default:
                break;
        }
    }

    private void End(Ending ending, CancellationTokenSource cancel)
    {
        switch (ending)
        {
            case Ending.Fault:
                throw new IOException("mock", 5);
            case Ending.Cancel:
                cancel.Cancel();
                break;
            case Ending.Time:
                Clock.Now += OsTraits.Patience;
                break;
            default:
                break;
        }
    }

    /// <summary>The contents of the files with the name of a kept version, on a drive that is gone too.</summary>
    private protected string[] Kept() =>
        [
            .. new[] { Home, Away }
                .Where(Directory.Exists)
                .SelectMany(folder => Directory.GetFiles(folder, "*qkeyhold-unsaved-*"))
                .Select(File.ReadAllText),
        ];

    /// <summary>The backups by their files, also when the database is out of reach.</summary>
    private protected string[] BackupFiles() =>
        Directory.Exists(BackupRoot)
            ?
            [
                .. Directory
                    .GetFiles(BackupRoot, "*.kdbx", SearchOption.AllDirectories)
                    .Select(File.ReadAllText),
            ]
            : [];

    /// <summary>The first move onto the database is refused.</summary>
    private sealed class HeldOnce(string path, bool isHeld) : PassThroughTraits
    {
        internal bool IsTried { get; private set; }

        internal bool IsUnreadable { get; set; }

        public override FileStream OpenExisting(string file, FileAccess access, FileShare share) =>
            IsUnreadable && file == path
                ? throw new IOException("mock", 5)
                : base.OpenExisting(file, access, share);

        public override void ReplaceFile(string source, string target, TimeSpan patience)
        {
            Refuse(target);
            base.ReplaceFile(source, target, patience);
        }

        public override void MoveNewFile(string source, string target, TimeSpan patience)
        {
            Refuse(target);
            base.MoveNewFile(source, target, patience);
        }

        private void Refuse(string target)
        {
            if (isHeld && !IsTried && target == path)
            {
                IsTried = true;
                throw Held();
            }
        }
    }
}

using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>A drive whose moves fail, and the check that the new version survived it.</summary>
public abstract class InDoubtTest : StoreTest
{
    /// <summary>The file has the new version, and a later save in the folder does not take it away.</summary>
    protected async Task IsKeptAsync(string name)
    {
        var kept = Path.Combine(Home, name);
        Assert.Equal(New, File.ReadAllText(kept));
        File.SetLastWriteTimeUtc(kept, DateTime.UtcNow.AddYears(-1));
        File.WriteAllText(FilePath, Theirs);
        Is<SaveResult.Saved>(await SaveAsync(Store()));
        Assert.Equal(New, File.ReadAllText(kept));
    }

    /// <summary>Fails each move onto a database after an action.</summary>
    private protected sealed class FailingDrive(string path) : PassThroughTraits
    {
        /// <summary>Runs instead of the replacement.</summary>
        internal Action? Replacing { get; set; }

        /// <summary>Runs instead of the naming; null for the real one.</summary>
        internal Action<string>? Naming { get; init; }

        /// <summary>Runs instead of the rename of a kept file; null for the real one.</summary>
        internal Action<string, string>? Showing { get; init; }

        /// <summary>What an open of a path throws; null for the real one.</summary>
        internal Func<string, Exception?>? Opening { get; init; }

        /// <summary>Whether the folder answers; null for the real one.</summary>
        internal Func<bool>? HasFolder { get; init; }

        private int _copies;

        /// <summary>Runs before rights are copied, with the number of copies made.</summary>
        internal Action<int>? Copying { get; init; }

        /// <summary>Runs before a file is deleted.</summary>
        internal Action? Deleting { get; init; }

        public override void ReplaceFile(string source, string target, TimeSpan patience)
        {
            Replacing?.Invoke();
            throw new IOException("mock", 5);
        }

        public override void MoveNewFile(string source, string target, TimeSpan patience)
        {
            if (target == path && Naming is not null)
            {
                Naming(source);
                throw new IOException("mock", 5);
            }
            base.MoveNewFile(source, target, patience);
        }

        public override void MoveFile(string source, string target, TimeSpan patience)
        {
            if (
                Showing is not null
                && Path.GetFileName(target)
                    .StartsWith("qkeyhold-unsaved-", StringComparison.Ordinal)
            )
            {
                Showing(source, target);
                throw new IOException("mock", 5);
            }
            base.MoveFile(source, target, patience);
        }

        public override FileStream OpenExisting(string path, FileAccess access, FileShare share) =>
            Opening?.Invoke(path) is { } failure
                ? throw failure
                : base.OpenExisting(path, access, share);

        public override string? FolderId(string folder) =>
            HasFolder?.Invoke() == false ? null : base.FolderId(folder);

        public override void CopyAccess(string source, string target)
        {
            Copying?.Invoke(_copies);
            base.CopyAccess(source, target);
            _copies++;
        }

        public override void DeleteFile(string path, TimeSpan patience)
        {
            Deleting?.Invoke();
            base.DeleteFile(path, patience);
        }
    }
}

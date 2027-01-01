using QKeyhold.Core.Util.Os;

namespace QKeyhold.Testing;

/// <summary>The current system, of which a test changes a part.</summary>
internal abstract class PassThroughTraits : OsTraits
{
    /// <summary>What a file that another program holds gives on this system.</summary>
    internal static IOException Held() =>
        new("mock held file", OperatingSystem.IsWindows() ? unchecked((int)0x80070020) : 11);

    public override DesktopSource DesktopSource => Current.DesktopSource;

    public override IReadOnlyList<ClipboardMark> ClipboardMarks => Current.ClipboardMarks;

    public override FileShare SingleWriter => Current.SingleWriter;

    public override FileShare Reader => Current.Reader;

    public override string UserSettings(Func<string, string?> environment, string home) => home;

    public override bool IsFileName(string name) => Current.IsFileName(name);

    public override FileStream OpenExisting(string path, FileAccess access, FileShare share) =>
        Current.OpenExisting(path, access, share);

    public override void RequireRegularFile(FileStream file) => Current.RequireRegularFile(file);

    public override bool CanBeHeld(Exception failure) => Current.CanBeHeld(failure);

    public override bool IsDiskFull(Exception failure) => Current.IsDiskFull(failure);

    public override bool IsTaken(Exception failure) => Current.IsTaken(failure);

    public override void MoveFile(string source, string target, TimeSpan patience) =>
        Current.MoveFile(source, target, patience);

    public override void ReplaceFile(string source, string target, TimeSpan patience) =>
        Current.ReplaceFile(source, target, patience);

    public override void MoveNewFile(string source, string target, TimeSpan patience) =>
        Current.MoveNewFile(source, target, patience);

    public override void FlushFolder(string folder) => Current.FlushFolder(folder);

    public override string? FolderId(string folder) => Current.FolderId(folder);

    public override string? FileId(string path) => Current.FileId(path);

    public override bool IsOnNetwork(string path) => Current.IsOnNetwork(path);

    protected override string? RealName(string path) => Current.RealPath(path);

    public override void MakeOwnerOnly(string path) => Current.MakeOwnerOnly(path);

    public override void CopyAccess(string source, string target) =>
        Current.CopyAccess(source, target);

    public override bool WatchHoldsDrive => Current.WatchHoldsDrive;

    public override bool CanWrite(string path) => Current.CanWrite(path);

    public override string DriveOf(string path) => Current.DriveOf(path);

    public override void DeleteFile(string path, TimeSpan patience) =>
        Current.DeleteFile(path, patience);

    public override void CreateOwnerOnlyFolder(string path) => Current.CreateOwnerOnlyFolder(path);

    public override bool StoresAccess(string folder) => Current.StoresAccess(folder);

    public override FileStream OpenOwnerOnly(string path, FileStreamOptions options) =>
        Current.OpenOwnerOnly(path, options);

    public override void KeepHidden(string replaced, string path) =>
        Current.KeepHidden(replaced, path);

    public override FileStream CreateWithFolderAccess(string path, string replaced) =>
        Current.CreateWithFolderAccess(path, replaced);
}

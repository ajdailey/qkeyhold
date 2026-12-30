namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>The system, with something of the test before some of its calls. What it throws passes through.</summary>
internal sealed class HookedTraits : PassThroughTraits
{
    /// <summary>Gets source and target.</summary>
    internal Action<string, string>? BeforeMove { get; set; }

    internal Action<string>? BeforeDelete { get; set; }

    /// <summary>For files that are only read, and for their existence.</summary>
    internal Action<string>? BeforeOpen { get; set; }

    /// <summary>For the files of the program itself, a lock file among them.</summary>
    internal Action<string>? BeforeOwnerOnly { get; set; }

    internal Action<string>? BeforeFolderId { get; set; }

    internal Action<string>? BeforeFileId { get; set; }

    /// <summary>Which failures another try can end.</summary>
    internal Func<Exception, bool> Holds { get; set; } = Current.CanBeHeld;

    internal Func<string, bool> Network { get; set; } = Current.IsOnNetwork;

    /// <summary>Whether the drive gives numbers of files.</summary>
    internal bool HasNumbers { get; set; } = true;

    public override void MoveFile(string source, string target, TimeSpan patience)
    {
        BeforeMove?.Invoke(source, target);
        base.MoveFile(source, target, patience);
    }

    public override void DeleteFile(string path, TimeSpan patience)
    {
        BeforeDelete?.Invoke(path);
        base.DeleteFile(path, patience);
    }

    public override FileStream OpenExisting(string path, FileAccess access, FileShare share)
    {
        BeforeOpen?.Invoke(path);
        return base.OpenExisting(path, access, share);
    }

    public override FileStream OpenOwnerOnly(string path, FileStreamOptions options)
    {
        BeforeOwnerOnly?.Invoke(path);
        return base.OpenOwnerOnly(path, options);
    }

    public override string? FolderId(string folder)
    {
        BeforeFolderId?.Invoke(folder);
        return base.FolderId(folder);
    }

    public override string? FileId(string path)
    {
        BeforeFileId?.Invoke(path);
        return base.FileId(path) is not { } id ? null
            : HasNumbers ? id
            : "";
    }

    public override bool CanBeHeld(Exception failure) => Holds(failure);

    public override bool IsOnNetwork(string path) => Network(path);
}

namespace QKeyhold.Core.Util.Os;

/// <summary>macOS: the user's Application Support folder.</summary>
public sealed class MacTraits : UnixTraits
{
    /// <inheritdoc/>
    public override DesktopSource DesktopSource => DesktopSource.Workspace;

    /// <inheritdoc/>
    public override IReadOnlyList<ClipboardMark> ClipboardMarks { get; } =
    [new("org.nspasteboard.ConcealedType", "1"u8.ToArray())];

    /// <inheritdoc/>
    public override BusyCursor BusyCursor => BusyCursor.Wait;

    /// <inheritdoc/>
    public override bool HasApplicationMenu => true;

    /// <inheritdoc/>
    public override bool HasCommandKey => true;

    /// <inheritdoc/>
    public override bool DeadKeysNeedInputMethod => true;

    /// <summary>CLOCK_MONOTONIC, which on macOS goes on in a sleep.</summary>
    public override TimeProvider Clock => field ??= SleepClock.Create(6);

    /// <inheritdoc/>
    public override string? KeepOutOfDumps() => CoreFile.Limit(0);

    /// <inheritdoc/>
    protected override ISecureInput SecureInput => new MacSecureInput();

    private static readonly MacFile _files = new();

    private protected override UnixFile Files => _files;

    /// <summary>
    /// The mode is there from the start. The access list the file gets from its folder counts beside it and
    /// goes right after, while the file is empty. An account on that list that opens the file before keeps it
    /// open and reads what is written later.
    /// </summary>
    /// <param name="path">A path that nothing has.</param>
    /// <param name="options">How to open it.</param>
    private protected override FileStream CreateOwnerOnly(string path, FileStreamOptions options)
    {
        var file = base.CreateOwnerOnly(path, options);
        try
        {
            _files.RemoveList(file.SafeFileHandle);
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    private protected override Func<string, bool> ShareList() =>
        new MacMounts(MacMounts.Read(MacFile.Mounts())).IsShare;

    private protected override bool IsOpenDrive(UnixStatus folder) =>
        MacMounts.IsOpenDrive(MacMounts.Read(MacFile.Mounts()), folder.Device);

    /// <inheritdoc/>
    /// <remarks>
    /// A file or folder whose content is only in the cloud counts as on another computer. The next name is not
    /// asked for then: that would fetch the list of the folder.
    /// </remarks>
    private protected override string? LinkOf(string path) =>
        MacFile.StatusOfName(path) is not { } status ? null
        : MacFile.IsAbsent(status) ? throw new IOException("The content is not on this computer.")
        : base.LinkOf(path);

    private protected override void CreateFolder(string path)
    {
        base.CreateFolder(path);
        _files.RemoveList(path);
    }

    /// <inheritdoc/>
    public override void MakeOwnerOnly(string path)
    {
        base.MakeOwnerOnly(path);
        _files.RemoveList(path);
    }

    /// <inheritdoc/>
    public override string UserSettings(Func<string, string?> environment, string home) =>
        Path.Combine(home, "Library", "Application Support", "QKeyhold");
}

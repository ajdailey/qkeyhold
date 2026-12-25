namespace QKeyhold.Core.Util.Os;

/// <summary>macOS: the user's Application Support folder.</summary>
public sealed class MacTraits : UnixTraits
{
    /// <inheritdoc/>
    public override BusyCursor BusyCursor => BusyCursor.Wait;

    /// <inheritdoc/>
    public override bool HasApplicationMenu => true;

    /// <inheritdoc/>
    public override bool HasCommandKey => true;

    private static readonly MacFile _files = new();

    private protected override UnixFile Files => _files;

    /// <summary>
    /// Takes the access list from what it creates: the entries it gets from its folder count beside the
    /// mode. Between the two calls the file is empty.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="options">How to open it.</param>
    public override FileStream OpenOwnerOnly(string path, FileStreamOptions options)
    {
        var isNew = !File.Exists(path);
        var file = base.OpenOwnerOnly(path, options);
        try
        {
            if (isNew)
            {
                _files.RemoveList(path);
            }
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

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

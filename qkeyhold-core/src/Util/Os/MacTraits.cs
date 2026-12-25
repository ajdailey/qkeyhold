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

    /// <inheritdoc/>
    public override string UserSettings(Func<string, string?> environment, string home) =>
        Path.Combine(home, "Library", "Application Support", "QKeyhold");
}

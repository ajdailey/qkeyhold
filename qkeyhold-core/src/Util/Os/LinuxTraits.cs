namespace QKeyhold.Core.Util.Os;

/// <summary>Linux: the XDG configuration folder.</summary>
public sealed class LinuxTraits : UnixTraits
{
    /// <inheritdoc/>
    public override string? LoadAhead(string name) =>
        LinuxLibrary.Load(name + ".so", LinuxLibrary.Folders(), this);

    /// <inheritdoc/>
    public override string UserSettings(Func<string, string?> environment, string home)
    {
        var xdg = environment("XDG_CONFIG_HOME");
        // The XDG specification has a relative value ignored.
        var root = xdg is not null && xdg.StartsWith('/') ? xdg : Path.Combine(home, ".config");
        return Path.Combine(root, "qkeyhold");
    }
}

namespace QKeyhold.Core.Util.Os;

/// <summary>Linux: the XDG configuration folder.</summary>
public sealed class LinuxTraits : UnixTraits
{
    /// <inheritdoc/>
    public override IReadOnlyList<ClipboardMark> ClipboardMarks { get; } =
    [new("x-kde-passwordManagerHint", "secret"u8.ToArray())];

    /// <summary>
    /// One byte, not none: the kernel hands the memory to the crash service of the system at a limit of 0,
    /// and at 1 it gives up.
    /// </summary>
    public override string? KeepOutOfDumps() => CoreFile.Limit(1);

    /// <inheritdoc/>
    public override string? LoadAhead(string name) =>
        LinuxLibrary.Load(name + ".so", LinuxLibrary.Folders(), this);

    /// <summary>CLOCK_BOOTTIME.</summary>
    public override TimeProvider Clock => field ??= SleepClock.Create(7);

    /// <inheritdoc/>
    public override IReadOnlyList<string> RefuseRemoteBuses() =>
        LocalBus.Refuse(Environment.GetEnvironmentVariable, (name, value) =>
        {
            Environment.SetEnvironmentVariable(name, value);
            // The environment of .NET is a copy.
            _ = UnixCalls.SetVariable(UnixCalls.Name(name), UnixCalls.Name(value), 1);
        });

    /// <inheritdoc/>
    public override string UserSettings(Func<string, string?> environment, string home)
    {
        var xdg = environment("XDG_CONFIG_HOME");
        // The XDG specification has a relative value ignored.
        var root = xdg is not null && xdg.StartsWith('/') ? xdg : Path.Combine(home, ".config");
        return Path.Combine(root, "qkeyhold");
    }
}

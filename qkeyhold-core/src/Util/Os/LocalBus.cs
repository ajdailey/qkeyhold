namespace QKeyhold.Core.Util.Os;

/// <summary>Tells the addresses of message buses on this computer from those on another one.</summary>
public static class LocalBus
{
    /// <summary>The value that gives a library no bus. Without a value some start one.</summary>
    internal const string None = "disabled:";

    /// <summary>What the toolkit and its libraries read.</summary>
    private static readonly string[] _variables =
    [
        "DBUS_SESSION_BUS_ADDRESS",
        "DBUS_SYSTEM_BUS_ADDRESS",
        "AT_SPI_BUS_ADDRESS",
    ];

    /// <summary>Returns the first address of a list that is a socket on this computer, or null.</summary>
    /// <param name="address">The addresses, separated by semicolons.</param>
    public static string? Of(string? address) =>
        address
            ?.Split(';')
            .FirstOrDefault(each => each.StartsWith("unix:", StringComparison.Ordinal));

    /// <summary>Changes each variable with an address that is none of this computer.</summary>
    /// <param name="read">Reads a variable.</param>
    /// <param name="write">Changes one.</param>
    /// <returns>The names of those it changed.</returns>
    internal static IReadOnlyList<string> Refuse(
        Func<string, string?> read,
        Action<string, string> write
    )
    {
        var changed = new List<string>();
        foreach (var name in _variables)
        {
            if (
                read(name) is { Length: > 0 } value
                && value != None
                && Array.Exists(value.Split(';'), IsOther)
            )
            {
                write(name, Of(value) ?? None);
                changed.Add(name);
            }
        }
        return changed;

        static bool IsOther(string each) =>
            each.Length > 0 && !each.StartsWith("unix:", StringComparison.Ordinal);
    }
}

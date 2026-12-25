using System.Globalization;

namespace QKeyhold.Tool;

/// <summary>A command line the tool accepts.</summary>
internal sealed record ToolArguments
{
    internal const string Usage = """
        qkeyhold-tool info FILE
            Show the settings in the unencrypted header.
        qkeyhold-tool check FILE [options]
            Open the database and count what it holds. No entry data is shown.

          --key-file PATH    Use this key file
          --password-fd N    Read the first line of this file descriptor as the password
          --no-password      The database has no password; needs --key-file
          --any-cost         Derive the key whatever time and memory the file asks for

        Without --password-fd or --no-password, the tool asks for the password.
        Exit status: 0 read, 1 not read, 2 command line not accepted.
        """;

    /// <summary>True for <c>check</c>, false for <c>info</c>.</summary>
    internal bool IsCheck { get; private init; }

    /// <summary>The database as the user wrote it.</summary>
    internal string File { get; private init; } = "";

    /// <summary>The key file as the user wrote it, or null.</summary>
    internal string? KeyFile { get; private set; }

    /// <summary>The descriptor with the password, or null.</summary>
    internal int? PasswordDescriptor { get; private set; }

    /// <summary>True when the database has no password.</summary>
    internal bool HasNoPassword { get; private set; }

    /// <summary>True to derive the key whatever it costs.</summary>
    internal bool AcceptsAnyCost { get; private set; }

    /// <summary>
    /// Reads the arguments. Returns null when they are not accepted; the caller shows
    /// <see cref="Usage"/> and never the arguments, because one can be a password by mistake.
    /// </summary>
    internal static ToolArguments? Parse(IReadOnlyList<string> arguments)
    {
        if (
            arguments.Count < 2
            || arguments[0] is not ("info" or "check")
            || arguments[1].StartsWith('-')
        )
        {
            return null;
        }
        var parsed = new ToolArguments { IsCheck = arguments[0] == "check", File = arguments[1] };
        for (var i = 2; i < arguments.Count; i++)
        {
            var value = i + 1 < arguments.Count ? arguments[i + 1] : null;
            switch (arguments[i])
            {
                case "--key-file" when value is not null && parsed.KeyFile is null:
                    parsed.KeyFile = value;
                    i++;
                    break;
                case "--password-fd"
                    when parsed.PasswordDescriptor is null
                        && int.TryParse(
                            value,
                            NumberStyles.None,
                            CultureInfo.InvariantCulture,
                            out var descriptor
                        ):
                    parsed.PasswordDescriptor = descriptor;
                    i++;
                    break;
                case "--no-password":
                    parsed.HasNoPassword = true;
                    break;
                case "--any-cost":
                    parsed.AcceptsAnyCost = true;
                    break;
                default:
                    return null;
            }
        }
        var isValid = parsed.IsCheck
            ? !parsed.HasNoPassword
                || (parsed.PasswordDescriptor is null && parsed.KeyFile is not null)
            : arguments.Count == 2;
        return isValid ? parsed : null;
    }
}

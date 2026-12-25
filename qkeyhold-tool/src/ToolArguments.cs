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
        qkeyhold-tool rewrite FILE TARGET [options]
            Open the database and write it to a new file. For mock databases only.

          --key-file PATH    Use this key file
          --password-fd N    Read the first line of this file descriptor as the password
          --no-password      The database has no password; needs --key-file
          --any-cost         Derive the key whatever time and memory the file asks for
          --convert          rewrite: write a KDBX 3.1 database as KDBX 4

        Without --password-fd or --no-password, the tool asks for the password.
        Exit status: 0 done, 1 not read or not written, 2 command line not accepted.
        """;

    /// <summary>The command.</summary>
    internal ToolCommand Command { get; private init; }

    /// <summary>The database as the user wrote it.</summary>
    internal string File { get; private init; } = "";

    /// <summary>The new file of <c>rewrite</c> as the user wrote it, or empty.</summary>
    internal string Target { get; private init; } = "";

    /// <summary>The key file as the user wrote it, or null.</summary>
    internal string? KeyFile { get; private set; }

    /// <summary>The descriptor with the password, or null.</summary>
    internal int? PasswordDescriptor { get; private set; }

    /// <summary>True when the database has no password.</summary>
    internal bool HasNoPassword { get; private set; }

    /// <summary>True to derive the key whatever it costs.</summary>
    internal bool AcceptsAnyCost { get; private set; }

    /// <summary>True to write KDBX 3.1 as KDBX 4.</summary>
    internal bool Converts { get; private set; }

    /// <summary>
    /// Reads the arguments. Returns null when they are not accepted; the caller shows
    /// <see cref="Usage"/> and never the arguments, because one can be a password by mistake.
    /// </summary>
    internal static ToolArguments? Parse(IReadOnlyList<string> arguments)
    {
        ToolCommand? command = (arguments.Count > 0 ? arguments[0] : null) switch
        {
            "info" => ToolCommand.Info,
            "check" => ToolCommand.Check,
            "rewrite" => ToolCommand.Rewrite,
            _ => null,
        };
        // The command and its files, which stand before the options.
        var fixedCount = command == ToolCommand.Rewrite ? 3 : 2;
        if (
            command is null
            || arguments.Count < fixedCount
            || arguments.Take(fixedCount).Any(each => each.StartsWith('-'))
        )
        {
            return null;
        }
        var parsed = new ToolArguments
        {
            Command = command.Value,
            File = arguments[1],
            Target = command == ToolCommand.Rewrite ? arguments[2] : "",
        };
        for (var i = fixedCount; i < arguments.Count; i++)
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
                case "--convert" when command == ToolCommand.Rewrite:
                    parsed.Converts = true;
                    break;
                default:
                    return null;
            }
        }
        var isValid =
            command == ToolCommand.Info
                ? arguments.Count == fixedCount
                : !parsed.HasNoPassword
                    || (parsed.PasswordDescriptor is null && parsed.KeyFile is not null);
        return isValid ? parsed : null;
    }
}

/// <summary>What the tool does.</summary>
internal enum ToolCommand
{
    /// <summary>Shows the header.</summary>
    Info,

    /// <summary>Opens the database.</summary>
    Check,

    /// <summary>Opens the database and writes it to a new file.</summary>
    Rewrite,
}

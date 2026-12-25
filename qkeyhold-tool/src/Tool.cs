using System.Globalization;
using QKeyhold.Core.Databases;
using QKeyhold.Core.IO;
using QKeyhold.Core.Security;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Tool;

/// <summary>Runs one command. It shows settings and counts, and never a name or a value.</summary>
/// <param name="reader">Reads the database.</param>
/// <param name="passwords">Gives the password.</param>
/// <param name="output">Receives the result.</param>
/// <param name="error">Receives an error.</param>
internal sealed class Tool(
    IDatabaseReader reader,
    IPasswordSource passwords,
    TextWriter output,
    TextWriter error
)
{
    internal const int Success = 0;
    internal const int NotRead = 1;
    internal const int UsageError = 2;

    /// <summary>A key file is small. A larger one is most likely another file by mistake.</summary>
    internal const long LongestKeyFile = 64 << 20;

    private static readonly KeyDerivationLimits _anyCost = new(
        ulong.MaxValue,
        ulong.MaxValue,
        ulong.MaxValue,
        uint.MaxValue
    );

    /// <summary>Runs a command line and returns the exit status.</summary>
    /// <param name="arguments">The arguments.</param>
    /// <param name="folder">What a relative path starts from.</param>
    internal int Run(IReadOnlyList<string> arguments, string folder)
    {
        if (arguments is ["-h" or "--help"])
        {
            WriteUsage(output);
            return Success;
        }
        var parsed = ToolArguments.Parse(arguments);
        if (parsed is null)
        {
            WriteUsage(error);
            return UsageError;
        }
        try
        {
            using var file = Open(parsed.File, folder);
            return parsed.IsCheck ? Check(file, parsed, folder) : Inspect(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Only messages of the tool itself: another one can hold a path.
            error.WriteLine(
                e is ToolException ? e.Message : $"Cannot read a file: {e.GetType().Name}"
            );
            return NotRead;
        }
    }

    /// <summary>Writes the usage with the line ends of the writer, as every other line has.</summary>
    private static void WriteUsage(TextWriter target) =>
        target.WriteLine(ToolArguments.Usage.ReplaceLineEndings(target.NewLine));

    private int Inspect(Stream file)
    {
        switch (reader.Inspect(file, CancellationToken.None))
        {
            case InspectResult.Header(var header):
                Describe(header);
                return Success;
            case InspectResult.Refused(var reason):
                return Refuse(reason);
            default:
                throw new InvalidOperationException("Unknown result.");
        }
    }

    private int Check(Stream file, ToolArguments arguments, string folder)
    {
        using var credentials = Credentials(arguments, folder);
        var result = reader.Open(
            file,
            credentials,
            arguments.AcceptsAnyCost ? _anyCost : KeyDerivationLimits.Default,
            CancellationToken.None
        );
        switch (result)
        {
            case OpenResult.Opened(var database):
                using (database)
                {
                    Describe(database.Header);
                    Describe(database);
                }
                return Success;
            case OpenResult.OverLimit(var cost, _):
                error.WriteLine($"Over the limit: {Describe(cost)}. Use --any-cost to go on.");
                return NotRead;
            case OpenResult.Refused(var reason):
                return Refuse(reason);
            default:
                throw new InvalidOperationException("Unknown result.");
        }
    }

    private DatabaseCredentials Credentials(ToolArguments arguments, string folder)
    {
        using var keyFile = arguments.KeyFile is { } path ? ReadKeyFile(path, folder) : null;
        var password =
            arguments.HasNoPassword ? null
            : arguments.PasswordDescriptor is { } descriptor ? passwords.Read(descriptor)
            : passwords.Ask();
#pragma warning disable CA2000 // The credentials dispose their parts.
        return new DatabaseCredentials(
            password,
            keyFile is null ? null : new SecretBytes(keyFile.Span)
        );
#pragma warning restore CA2000
    }

    private static SecretBytes ReadKeyFile(string path, string folder)
    {
        using var file = Open(path, folder);
        if (!file.CanSeek || file.Length > LongestKeyFile)
        {
            throw new ToolException("The key file is too large or no regular file.");
        }
        using var content = new SecretBytes((int)file.Length);
        file.ReadExactly(content.Span);
        // A device has the length 0 and bytes nevertheless.
        return file.ReadByte() < 0
            ? new SecretBytes(content.Span)
            : throw new ToolException("The key file is too large or no regular file.");
    }

    private static FileStream Open(string path, string folder) =>
        new(
            ConfiguredPath.Resolve(path, folder, PathKind.File, OsTraits.Current),
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            // The reader asks for blocks; a buffer would keep part of a key file.
            bufferSize: 0
        );

    private int Refuse(DatabaseError reason)
    {
        error.WriteLine($"Not read: {reason}");
        return NotRead;
    }

    private void Describe(DatabaseHeader header)
    {
        output.WriteLine($"Format:         KDBX {header.Major}.{header.Minor}");
        output.WriteLine($"Cipher:         {header.Cipher}");
        output.WriteLine($"Compressed:     {(header.IsCompressed ? "yes" : "no")}");
        output.WriteLine($"Key derivation: {Describe(header.KeyDerivation)}");
    }

    private void Describe(IOpenDatabase database)
    {
        var contents = database.Contents;
        output.WriteLine($"Groups:         {contents.Groups}");
        output.WriteLine($"Entries:        {contents.Entries}");
        output.WriteLine($"History:        {contents.HistoryEntries}");
        output.WriteLine($"Attachments:    {contents.Attachments}");
        output.WriteLine(
            "Read only:      "
                + (
                    database.ReadOnlyReasons.Count == 0
                        ? "no"
                        : string.Join(", ", database.ReadOnlyReasons)
                )
        );
    }

    private static string Describe(KeyDerivationCost cost) =>
        cost.Function == KeyDerivationFunction.AesKdf
            ? string.Create(CultureInfo.InvariantCulture, $"{cost.Function}, {cost.Passes} rounds")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{cost.Function}, {cost.Passes} passes, {cost.Memory / 1024} KiB, {cost.Lanes} lanes"
            );
}

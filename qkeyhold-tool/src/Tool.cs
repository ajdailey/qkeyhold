using System.Globalization;
using QKeyhold.Core.Databases;
using QKeyhold.Core.IO;
using QKeyhold.Core.Security;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Tool;

/// <summary>Runs one command. It shows settings and counts, and never a name or a value.</summary>
/// <param name="reader">Reads the database.</param>
/// <param name="writer">Writes it.</param>
/// <param name="passwords">Gives the password.</param>
/// <param name="output">Receives the result.</param>
/// <param name="error">Receives an error.</param>
internal sealed class Tool(
    IDatabaseReader reader,
    IDatabaseWriter writer,
    IPasswordSource passwords,
    TextWriter output,
    TextWriter error
)
{
    internal const int Success = 0;
    internal const int Failure = 1;
    internal const int UsageError = 2;

    /// <summary>A key file is small. A larger one is most likely another file by mistake.</summary>
    internal const long LongestKeyFile = 64 << 20;

    private static readonly KeyDerivationLimits _anyCost = new(
        ulong.MaxValue,
        ulong.MaxValue,
        ulong.MaxValue,
        uint.MaxValue
    );

    private volatile bool _isWriting;

    /// <summary>
    /// True while there can be a part of a target. A program that ends then must cancel the run and
    /// wait for it, or the part stays.
    /// </summary>
    internal bool IsWriting => _isWriting;

    /// <summary>Runs a command line and returns the exit status.</summary>
    /// <param name="arguments">The arguments.</param>
    /// <param name="folder">What a relative path starts from.</param>
    /// <param name="cancel">Ends the writing of a target.</param>
    internal int Run(IReadOnlyList<string> arguments, string folder, CancellationToken cancel)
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
            return parsed.Command == ToolCommand.Info
                ? Inspect(file)
                : Open(file, parsed, folder, cancel);
        }
        catch (OperationCanceledException)
        {
            error.WriteLine("Canceled.");
            return Failure;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Only messages of the tool itself: another one can hold a path.
            error.WriteLine(
                e is ToolException ? e.Message : $"Cannot read or write a file: {e.GetType().Name}"
            );
            return Failure;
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

    /// <summary>Opens the database for <c>check</c> and <c>rewrite</c>.</summary>
    private int Open(Stream file, ToolArguments arguments, string folder, CancellationToken cancel)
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
            case OpenResult.Opened(var database, var key):
                using (database)
                using (key)
                {
                    if (arguments.Command == ToolCommand.Rewrite)
                    {
                        return Rewrite(database, key, arguments, folder, cancel);
                    }
                    Describe(database.Header);
                    Describe(database);
                }
                return Success;
            case OpenResult.OverLimit(var cost, _):
                error.WriteLine($"Over the limit: {Describe(cost)}. Use --any-cost to go on.");
                return Failure;
            case OpenResult.Refused(var reason):
                return Refuse(reason);
            default:
                throw new InvalidOperationException("Unknown result.");
        }
    }

    /// <summary>
    /// Writes the database to a file that must not exist. After a failure the file is deleted again.
    /// </summary>
    private int Rewrite(
        IOpenDatabase database,
        DerivedKey key,
        ToolArguments arguments,
        string folder,
        CancellationToken cancel
    )
    {
        var os = OsTraits.Current;
        var path = ConfiguredPath.Resolve(arguments.Target, folder, PathKind.FileOrMissing, os);
        WriteResult result;
        _isWriting = true;
        try
        {
            using var target = Create(path, os);
            result = Write(database, target, path, key, arguments.Converts, cancel);
            if (result is not WriteResult.Written)
            {
                Remove(target, path);
            }
        }
        finally
        {
            _isWriting = false;
        }
        switch (result)
        {
            case WriteResult.Written(var header, var newer):
                Describe(header);
                output.WriteLine(
                    $"Needs KDBX 4.1: {(newer.Count == 0 ? "no" : string.Join(", ", newer))}"
                );
                return Success;
            case WriteResult.Refused(var reason):
                error.WriteLine($"Not written: {reason}");
                return Failure;
            default:
                throw new InvalidOperationException("Unknown result.");
        }
    }

    private WriteResult Write(
        IOpenDatabase database,
        FileStream target,
        string path,
        DerivedKey key,
        bool converts,
        CancellationToken cancel
    )
    {
        var isDone = false;
        try
        {
            var result = writer.Write(database, target, key, converts, cancel);
            isDone = true;
            return result;
        }
        catch (ArgumentOutOfRangeException)
        {
            // What .NET throws when the system limits the size of a file.
            throw new ToolException("The target is larger than the system allows.");
        }
        finally
        {
            if (!isDone)
            {
                Remove(target, path);
            }
        }
    }

    /// <summary>
    /// Empties the file through its handle and deletes only an empty file: another program can have put
    /// a file of its own under the name, and .NET has no way to delete the file a handle has open.
    /// </summary>
    private static void Remove(FileStream target, string path)
    {
        target.SetLength(0);
        target.Dispose();
        var left = new FileInfo(path);
        if (left.Exists && left.Length == 0)
        {
            OsTraits.Current.DeleteFile(path, OsTraits.Patience);
        }
    }

    private static FileStream Create(string path, OsTraits os)
    {
        try
        {
            return os.OpenOwnerOnly(
                path,
                new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.None,
                    // Nothing is left to write in Dispose, which could fail before the delete.
                    BufferSize = 0,
                }
            );
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ToolException("The target cannot be created, or it exists already.");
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
        return Failure;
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

using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Logging;

/// <summary>
/// Writes the error that ends the program to a crash file, and ends the program. .NET would print the error to
/// standard error, and on Windows into the event log, with its message, which can quote a private text. So the
/// program ends before that, with the text of <see cref="FailureText"/>, by <see cref="OsTraits.EndAfterError"/>.
/// </summary>
/// <param name="heading">The first line of a crash file, such as the program's version.</param>
/// <param name="os">Creates the file for the user's account only, and ends the program.</param>
public sealed class UnhandledErrors(string heading, OsTraits os)
{
    /// <summary>The log folder; null, the default, writes no file.</summary>
    public string? Folder { get; set; }

    /// <summary>What a test does with the text in place of the end; null, the default, ends the program.</summary>
    internal Action<string>? End { private get; init; }

    /// <summary>Handles each error that nobody catches, until the process ends.</summary>
    public void Register() =>
        AppDomain.CurrentDomain.UnhandledException += (_, crash) => Handle(crash.ExceptionObject);

    /// <summary>Writes the file and ends the program.</summary>
    /// <param name="error">The error.</param>
    internal void Handle(object error)
    {
        var text = Describe(error);
        if (Folder is { } folder)
        {
            Write(folder, text);
        }
        if (End is { } end)
        {
            end(text);
            return;
        }
        os.EndAfterError(text);
    }

    /// <summary>An error that leaves the handler would be reported by the system, with the memory.</summary>
    private void Write(string folder, string text)
    {
        try
        {
            CrashLog.Write(folder, os, heading, text);
        }
        catch (Exception)
        {
            // For example without memory. The program ends with the text alone.
        }
    }

    private static string Describe(object error)
    {
        try
        {
            return error is Exception exception
                ? FailureText.Of(exception)
                : $"{error.GetType().FullName}";
        }
        catch (Exception)
        {
            // For example without memory. The program must not end with the text of .NET then.
            return "An error that cannot be described";
        }
    }
}

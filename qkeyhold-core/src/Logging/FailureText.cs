using System.Globalization;
using System.Text;

namespace QKeyhold.Core.Logging;

/// <summary>
/// Describes a failure of code that handles private texts, by type, number and place. The message of an
/// exception can quote what the code had at hand, so it is left out.
/// </summary>
public static class FailureText
{
    /// <summary>The most exceptions of one failure that are described.</summary>
    private const int _most = 10;

    /// <summary>Makes what a log takes in place of an exception, and writes without its message.</summary>
    /// <param name="failure">The exception.</param>
    public static Exception Quiet(Exception failure) => new QuietException(failure);

    /// <summary>Describes an exception and those it holds.</summary>
    /// <param name="failure">The exception.</param>
    public static string Of(Exception failure)
    {
        var text = new StringBuilder();
        var left = new Queue<Exception>([failure]);
        for (var i = 0; i < _most && left.TryDequeue(out var each); i++)
        {
            text.Append(i == 0 ? "" : "\nCaused by ")
                .Append(
                    CultureInfo.InvariantCulture,
                    $"{each.GetType().FullName} (0x{each.HResult:X8})"
                );
            if (Trace(each) is { } trace)
            {
                text.Append('\n').Append(trace);
            }
            var inner =
                each is AggregateException many ? many.InnerExceptions
                : each.InnerException is { } one ? [one]
                : (IEnumerable<Exception>)[];
            foreach (var next in inner)
            {
                left.Enqueue(next);
            }
        }
        return text.ToString();
    }

    private static string? Trace(Exception failure)
    {
        try
        {
            return failure.StackTrace;
        }
        catch (Exception)
        {
            // A type can have its own, which fails.
            return null;
        }
    }

    /// <summary>Never thrown.</summary>
    private sealed class QuietException(Exception failure) : Exception
    {
        public override string Message => failure.GetType().Name;

        public override string ToString() => Of(failure);
    }
}

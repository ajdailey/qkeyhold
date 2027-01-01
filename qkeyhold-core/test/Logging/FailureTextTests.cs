using QKeyhold.Core.Logging;

namespace QKeyhold.Core.Tests.Logging;

public sealed class FailureTextTests
{
    [Fact]
    public void Type_number_and_place_of_each_exception_show_without_a_message()
    {
        var failure = Caught(
            new AggregateException("mock-a", new IOException("mock-b", 11), Inner())
        );

        var (text, logged) = (FailureText.Of(failure), FailureText.Quiet(failure).ToString());

        Assert.Equal(text, logged);
        Assert.DoesNotContain("mock-", text, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "mock-",
            FailureText.Quiet(failure).Message,
            StringComparison.Ordinal
        );
        Assert.StartsWith("System.AggregateException (0x80131500)", text, StringComparison.Ordinal);
        Assert.Contains(
            "Caused by System.IO.IOException (0x0000000B)",
            text,
            StringComparison.Ordinal
        );
        Assert.Contains("Caused by System.FormatException", text, StringComparison.Ordinal);
        Assert.Contains(nameof(Caught), text, StringComparison.Ordinal);

        static Exception Inner() =>
            new InvalidOperationException("mock-c", new FormatException("mock-d"));
    }

    private static Exception Caught(Exception failure)
    {
        try
        {
            throw failure;
        }
        catch (Exception e)
        {
            return e;
        }
    }
}

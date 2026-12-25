namespace QKeyhold.Core.Tests;

public sealed class TestSettingsTests
{
    [Theory]
    [InlineData(null, 30)]
    [InlineData("", 30)]
    [InlineData("1", 1)]
    [InlineData("3600", 3600)]
    [InlineData("0", null)]
    [InlineData("-5", null)]
    [InlineData("3601", null)]
    [InlineData("99999999999", null)]
    [InlineData("1 s", null)]
    public void A_wait_is_a_number_in_range(string? text, int? expected)
    {
        // A name of its own, as the other tests read the real one meanwhile.
        const string name = "QKEYHOLD_TEST_SETTINGS_TESTS";
        Environment.SetEnvironmentVariable(name, text);
        try
        {
            if (expected is { } number)
            {
                Assert.Equal(number, TestSettings.Number(name, 30, 1, 3600));
            }
            else
            {
                Assert.Throws<InvalidOperationException>(() =>
                    TestSettings.Number(name, 30, 1, 3600)
                );
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }
}

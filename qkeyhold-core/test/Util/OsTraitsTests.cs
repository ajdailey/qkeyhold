using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

public sealed class OsTraitsTests
{
    [Fact]
    public void Only_macOS_has_Cmd_and_an_application_menu()
    {
        Assert.Equal([false, false, true], All.Select(os => os.HasCommandKey));
        Assert.Equal([false, false, true], All.Select(os => os.HasApplicationMenu));
    }

    [Theory]
    [InlineData("notes.txt", true, true)]
    [InlineData(".profile", true, true)]
    [InlineData("a..b", true, true)]
    [InlineData("caf\u00e9 \u6f22", true, true)]
    [InlineData("COM", true, true)]
    [InlineData("COM10", true, true)]
    [InlineData("console.log", true, true)]
    [InlineData("", false, false)]
    [InlineData(".", false, false)]
    [InlineData("..", false, false)]
    [InlineData("a/b", false, false)]
    [InlineData("/etc", false, false)]
    [InlineData("a\0b", false, false)]
    [InlineData("a\\b", true, false)]
    [InlineData("C:", true, false)]
    [InlineData("C:notes", true, false)]
    [InlineData("notes.txt:stream", true, false)]
    [InlineData("notes.", true, false)]
    [InlineData("notes ", true, false)]
    [InlineData(".. ", true, false)]
    [InlineData("a\nb", true, false)]
    [InlineData("what?", true, false)]
    [InlineData("NUL", true, false)]
    [InlineData("nul.txt", true, false)]
    [InlineData("Con .tar.gz", true, false)]
    [InlineData("com1.log", true, false)]
    [InlineData("LPT\u00b2", true, false)]
    [InlineData("CONIN$", true, false)]
    public void A_plain_name_is_one_step_and_no_device(string name, bool unix, bool windows)
    {
        Assert.Equal(unix, new LinuxTraits().IsFileName(name));
        Assert.Equal(unix, new MacTraits().IsFileName(name));
        Assert.Equal(windows, new WindowsTraits().IsFileName(name));
    }

    private static OsTraits[] All => [new WindowsTraits(), new LinuxTraits(), new MacTraits()];
}

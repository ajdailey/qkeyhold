using QKeyhold.App.Config;

namespace QKeyhold.App.Tests.Config;

public sealed class SettingsTextTests
{
    [Theory]
    [InlineData("/home/mock/a=b #c.kdbx", "/home/mock/a=b #c.kdbx")]
    [InlineData("C:\\mock\\100%.kdbx", "C:\\mock\\100%0025.kdbx")]
    [InlineData("/a\nui.theme=dark", "/a%000Aui.theme=dark")]
    [InlineData(" /a ", "%0020/a%0020")]
    [InlineData("/\U0001F600\u00e9", "/\U0001F600\u00e9")]
    [InlineData("", "")]
    public void A_text_comes_back_from_one_line(string text, string expected)
    {
        var value = SettingsText.Write(text);

        Assert.Equal(expected, value);
        Assert.Equal(value, value.Trim());
        Assert.Equal(text, SettingsText.Read(value));
    }

    /// <summary>Built here, because an attribute stores UTF-8, which has no half pairs.</summary>
    [Fact]
    public void Half_a_surrogate_pair_comes_back()
    {
        var text = "a" + '\ude00' + '\ud83d' + "b";

        Assert.Equal("a%DE00%D83Db", SettingsText.Write(text));
        Assert.Equal(text, SettingsText.Read(SettingsText.Write(text)));
    }

    [Theory]
    [InlineData("%")]
    [InlineData("a%002")]
    [InlineData("%00zz")]
    [InlineData("%+012")]
    public void A_value_nobody_writes_is_no_text(string value) =>
        Assert.Null(SettingsText.Read(value));
}

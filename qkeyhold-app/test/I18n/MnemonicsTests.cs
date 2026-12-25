using QKeyhold.App.I18n;

namespace QKeyhold.App.Tests.I18n;

public sealed class MnemonicsTests
{
    [Theory]
    [InlineData("_File", 'F', "File")]
    [InlineData("Show _Log", 'L', "Show Log")]
    [InlineData("Cancel", null, "Cancel")]
    [InlineData("a__b", null, "a_b")]
    [InlineData("a__b _c", 'C', "a_b c")]
    [InlineData("end_", null, "end_")]
    public void A_label_has_a_key_and_a_text(string label, char? key, string plain)
    {
        Assert.Equal(key, Mnemonics.Key(label));
        Assert.Equal(plain, Mnemonics.Plain(label));
    }
}

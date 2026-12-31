using System.Collections;
using System.Globalization;
using System.Resources;
using QKeyhold.App.I18n;

namespace QKeyhold.App.Tests.I18n;

public sealed class MessagesTests
{
    [Fact]
    public void The_enum_and_the_resource_file_name_the_same_entries()
    {
        var resources = new ResourceManager(
            "QKeyhold.App.I18n.Messages",
            typeof(Messages).Assembly
        );
        var entries = resources
            .GetResourceSet(CultureInfo.InvariantCulture, true, false)!
            .Cast<DictionaryEntry>()
            .Select(entry => (string)entry.Key)
            .Order(StringComparer.Ordinal);

        Assert.Equal(Enum.GetNames<UiText>().Order(StringComparer.Ordinal), entries);
    }

    [Theory]
    [InlineData(UiText.NoticeLogFileFailed)]
    [InlineData(UiText.NoticeFolderFailed)]
    [InlineData(UiText.NoticeNotSaved)]
    [InlineData(UiText.NoticeNotCopied)]
    public void A_notice_names_the_log_as_the_menu_does(UiText notice)
    {
        var (menu, item) = (Messages.Get(UiText.MenuHelp), Messages.Get(UiText.CommandShowLog));

        Assert.EndsWith(
            $"see {Mnemonics.Plain(menu)} > {Mnemonics.Plain(item)}.",
            Messages.Get(notice),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Format_fills_the_placeholder() =>
        Assert.Equal("QKeyhold 1.2.3", Messages.Format(UiText.DetailsVersion, "1.2.3"));
}

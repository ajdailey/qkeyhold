using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using QKeyhold.App.About;
using QKeyhold.App.Command;
using QKeyhold.App.I18n;

namespace QKeyhold.Ui.Tests;

/// <summary>A clipboard that fails, and handlers that throw.</summary>
public sealed class DesktopTests : IDisposable
{
    private readonly WindowFixture _fixture = new();

    private MainWindow Window => _fixture.Window;

    private string? Notice => Window.FindControl<TextBlock>("NoticeText")!.Text;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_copy_that_fails_is_reported_and_logged(bool missing)
    {
        var failures = 0;
        Break(missing);

        Window.CopyText("text", () => failures++);

        await Wait.Until(() => failures == 1);
        Assert.Contains("The UI task copy failed", Assert.Single(_fixture.Log), Ordinal);
    }

    [AvaloniaFact]
    public async Task The_copy_buttons_of_the_dialogs_tell_the_user_too()
    {
        Break();
        Window.ShowText("title", "text", atEnd: false);
        var text = Assert.IsType<TextWindow>(Assert.Single(Window.OwnedWindows));

        WindowFixture.Click(text.FindControl<Button>("CopyButton")!);

        await Wait.Until(() => Notice == Messages.Get(UiText.NoticeNotCopied));
        text.Close();
        Window.ShowNotice("");
        _fixture.Choose(CommandId.About);
        await Wait.Until(() => Window.OwnedWindows.Count == 1);
        var about = Assert.IsType<AboutDialog>(Window.OwnedWindows[0]);

        WindowFixture.Click(about.FindControl<Button>("CopyButton")!);

        await Wait.Until(() => Notice == Messages.Get(UiText.NoticeNotCopied));
        about.Close();
    }

    /// <summary>The headless platform opens no page.</summary>
    [AvaloniaFact]
    public async Task A_link_in_About_that_opens_nothing_tells_the_user()
    {
        _fixture.Choose(CommandId.About);
        await Wait.Until(() => Window.OwnedWindows.Count == 1);
        var about = Assert.IsType<AboutDialog>(Window.OwnedWindows[0]);

        WindowFixture.Click(about.FindControl<Button>("ProjectLink")!);

        await Wait.Until(() =>
            Notice == Messages.Format(UiText.NoticeNotOpened, AboutInfo.ProjectPage)
        );
        about.Close();
    }

    [AvaloniaFact]
    public async Task A_copy_reaches_the_clipboard()
    {
        Window.CopyText("mock text", () => Assert.Fail("reported"));

        await Wait.Until(async () => await _fixture.Clipboard.TryGetTextAsync() == "mock text");
        Assert.Empty(_fixture.Log);
    }

    private const StringComparison Ordinal = StringComparison.Ordinal;

    private void Break(bool missing = false) =>
        Window.Desktop.Clipboard = () =>
            missing ? null : throw new InvalidOperationException("mock clipboard");
}

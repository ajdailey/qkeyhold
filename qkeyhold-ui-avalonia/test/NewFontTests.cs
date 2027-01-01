using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Ui.Tests;

/// <summary>
/// The start of the program after a font was installed. Linux then reads the fonts itself, and newer versions
/// load a library for it that the toolkit has too.
/// </summary>
public sealed class NewFontTests
{
    private const string _fonts = "/usr/share/fonts";

    /// <summary>In a process of its own, which has no list of the fonts yet.</summary>
    [AvaloniaFact(Explicit = true)]
    public void Draws()
    {
        var window = new Window { Content = new TextBlock { Text = "mock \u05d0 \u4e2d" } };
        window.Show();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        Assert.NotNull(window.CaptureRenderedFrame());
        window.Close();
    }

    [Fact]
    public async Task A_font_the_system_has_not_read_yet_does_not_end_the_program()
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux() && Directory.Exists(_fonts),
            "Only Linux reads the fonts in the program."
        );
        using var folder = new TemporaryFolder();
        var settings = folder.File("fonts.conf");
        await File.WriteAllTextAsync(
            settings,
            // The rules of the system name the font for what asks for none.
            $"""
            <fontconfig>
              <dir>{_fonts}</dir>
              <include ignore_missing="yes">/etc/fonts/conf.d</include>
              <cachedir>{folder.File("cache")}</cachedir>
            </fontconfig>
            """,
            TestContext.Current.CancellationToken
        );

        var (code, text) = await ChildTest.RunAsync(
            typeof(NewFontTests),
            nameof(Draws),
            ("FONTCONFIG_FILE", settings)
        );

        Assert.True(code == 0, text);
        Assert.Contains("Failed: 0", text, StringComparison.Ordinal);
        Assert.NotEmpty(Directory.GetFiles(folder.File("cache")));
    }

    [Fact]
    public void A_library_that_is_missing_is_told_and_ends_nothing()
    {
        var reason = OsTraits.Current.LoadAhead("libmock-missing");

        Assert.Equal(OperatingSystem.IsLinux(), reason is not null);
        Assert.Contains(
            "libmock-missing.so",
            reason ?? "libmock-missing.so",
            StringComparison.Ordinal
        );
    }
}

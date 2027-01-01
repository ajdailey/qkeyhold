using Avalonia;
using Avalonia.Headless;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui.Tests;

[assembly: AvaloniaTestApplication(typeof(HeadlessApplication))]

namespace QKeyhold.Ui.Tests;

/// <summary>The application of the tests. It draws for real, so a test can look at pixels.</summary>
public static class HeadlessApplication
{
    public static AppBuilder BuildAvaloniaApp()
    {
        // As the program does.
        Assert.Null(OsTraits.Current.LoadAhead(QKeyholdApplication.TextLibrary));
        return AppBuilder
            .Configure<QKeyholdApplication>()
            .UseSkia()
            .UseHarfBuzz()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}

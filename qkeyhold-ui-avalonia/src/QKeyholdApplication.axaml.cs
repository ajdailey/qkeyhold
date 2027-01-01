using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Ui;

/// <summary>The Avalonia application: themes, and the main window the launcher composes.</summary>
public sealed partial class QKeyholdApplication : Application
{
    /// <summary>
    /// The library of the toolkit that places the letters. Linux has one too, which it loads when it reads a
    /// font that is new: <c>OsTraits.LoadAhead</c> has to come first, or the program crashes.
    /// </summary>
    public const string TextLibrary = "libHarfBuzzSharp";

    private readonly Func<Window>? _mainWindow;

    /// <summary>Creates the application without a window, for the designer and tests.</summary>
    public QKeyholdApplication() { }

    /// <summary>Creates the application.</summary>
    /// <param name="mainWindow">Composes the main window, once the toolkit is ready.</param>
    /// <param name="keyboard">
    /// Shows that typed passwords are kept from other programs. The caller ends it after the UI loop.
    /// </param>
    public QKeyholdApplication(Func<Window> mainWindow, SecureKeyboardUse keyboard)
    {
        ArgumentNullException.ThrowIfNull(keyboard);
        _mainWindow = mainWindow;
    }

    /// <inheritdoc/>
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <inheritdoc/>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = _mainWindow?.Invoke();
        }
        base.OnFrameworkInitializationCompleted();
    }
}

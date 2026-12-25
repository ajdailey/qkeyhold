using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace QKeyhold.Ui;

/// <summary>The Avalonia application: themes, and the main window the launcher composes.</summary>
public sealed partial class QKeyholdApplication : Application
{
    private readonly Func<Window>? _mainWindow;

    /// <summary>Creates the application without a window, for the designer and tests.</summary>
    public QKeyholdApplication() { }

    /// <summary>Creates the application.</summary>
    /// <param name="mainWindow">Composes the main window, once the toolkit is ready.</param>
    public QKeyholdApplication(Func<Window> mainWindow) => _mainWindow = mainWindow;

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

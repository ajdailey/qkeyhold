using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Ui.Platform;

/// <summary>The clipboard, the file manager and the browser. For the UI thread.</summary>
/// <param name="window">Gives access to them.</param>
/// <param name="tasks">Runs the calls and logs their failures.</param>
internal sealed class Desktop(TopLevel window, UiTasks tasks)
{
    /// <summary>Returns the clipboard, or null where the system lacks one.</summary>
    internal Func<IClipboard?> Clipboard { get; set; } = () => window.Clipboard;

    /// <summary>Returns the clipboard of X11 for a text selected with the mouse, or null.</summary>
    internal Func<IClipboard?> Selection { get; set; } =
        () => window.TryGetClipboard(ClipboardType.PrimarySelection);

    /// <summary>What takes a marked text back, or null where <see cref="Clipboard"/> does.</summary>
    internal IMarkedClipboard? Marked { get; set; }

    /// <summary>Puts text on the clipboard.</summary>
    internal void CopyText(string text, Action failed) =>
        tasks.Start(
            "copy",
            () =>
                Clipboard()?.SetTextAsync(text)
                ?? throw new InvalidOperationException("The system has no clipboard."),
            failed
        );

    /// <summary>Opens a folder in the file manager.</summary>
    internal void OpenFolder(string folder, Action failed) =>
        Launch(
            folder,
            launcher => launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder)),
            failed
        );

    /// <summary>Opens a page in the browser.</summary>
    internal void OpenPage(Uri page, Action failed) =>
        Launch(page.ToString(), launcher => launcher.LaunchUriAsync(page), failed);

    private void Launch(string target, Func<ILauncher, Task<bool>> launch, Action failed) =>
        tasks.Start(
            "launch",
            async () =>
            {
                if (!await launch(window.Launcher))
                {
                    throw new InvalidOperationException($"No application opened {target}.");
                }
            },
            failed
        );
}

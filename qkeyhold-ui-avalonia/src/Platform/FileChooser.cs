using Avalonia.Controls;
using Avalonia.Platform.Storage;
using QKeyhold.App.I18n;
using QKeyhold.App.View;

namespace QKeyhold.Ui.Platform;

/// <summary>The system's window to choose a file. For the UI thread.</summary>
/// <param name="window">The window it belongs to.</param>
/// <param name="tasks">Runs the call and logs its failure.</param>
/// <param name="opening">Called before the system's window opens.</param>
internal sealed class FileChooser(TopLevel window, UiTasks tasks, Action opening)
{
    private bool _isOpen;

    /// <summary>Whether the answer of the window that is open counts no more.</summary>
    private bool _isDropped;

    /// <summary>Returns the access to files; a test has its own.</summary>
    internal Func<IStorageProvider> Storage { get; set; } = () => window.StorageProvider;

    /// <summary>Lets the user choose a file. A second call while the window is open does nothing.</summary>
    /// <param name="choice">What for.</param>
    /// <param name="chosen">Called with the full path; not after Cancel.</param>
    /// <param name="failed">Called with what to tell the user when there is no path.</param>
    internal void Choose(FileChoice choice, Action<string> chosen, Action<UiText> failed)
    {
        if (_isOpen)
        {
            return;
        }
        (_isOpen, _isDropped) = (true, false);
        string? path = null;
        tasks.Start(
            "choose-file",
            async () =>
            {
                try
                {
                    opening();
                    var files = await Storage().OpenFilePickerAsync(Options(choice));
                    if (files.Count == 0)
                    {
                        return;
                    }
                    path = files[0].TryGetLocalPath();
                    foreach (var file in files)
                    {
                        file.Dispose();
                    }
                }
                finally
                {
                    _isOpen = false;
                }
                if (_isDropped)
                {
                    failed(UiText.NoticeChoiceDropped);
                }
                else if (path is null)
                {
                    failed(UiText.NoticeNotAPlace);
                }
                else
                {
                    chosen(path);
                }
            },
            () => failed(path is null ? UiText.NoticeNoFileChooser : UiText.OpenFailed)
        );
    }

    /// <summary>
    /// Ends the choice that runs. The toolkit cannot close the window of the system, so a file the user
    /// chooses there is not taken.
    /// </summary>
    internal void Drop() => _isDropped = _isOpen;

    private static FilePickerOpenOptions Options(FileChoice choice)
    {
        var all = new FilePickerFileType(Messages.Get(UiText.FilesAll)) { Patterns = ["*"] };
        return choice == FileChoice.KeyFile
            ? new() { Title = Messages.Get(UiText.ChooseKeyFileTitle) }
            : new()
            {
                Title = Messages.Get(UiText.ChooseDatabaseTitle),
                FileTypeFilter =
                [
                    new(Messages.Get(UiText.FilesDatabase)) { Patterns = ["*.kdbx"] },
                    all,
                ],
            };
    }
}

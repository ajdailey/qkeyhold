using QKeyhold.App.About;
using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.View;

namespace QKeyhold.App.Tests;

/// <summary>Records what a controller shows.</summary>
internal sealed class FakeMainView : IMainView
{
    public event Action<CommandId>? CommandChosen;

    public event EventHandler? Closed;

    public event Action? CloseRequested;

    /// <summary>True for a clipboard that takes nothing.</summary>
    internal bool CannotCopy { get; set; }

    public string Toolkit => "Fake 1.0";

    internal string? Title { get; private set; }

    internal ThemeMode? Theme { get; private set; }

    internal Dictionary<CommandId, bool> Marks { get; } = [];

    internal List<bool> Busy { get; } = [];

    internal string? Notice { get; private set; }

    internal bool WarningMarker { get; private set; }

    internal AboutInfo? About { get; private set; }

    internal string? Licenses { get; private set; }

    internal string? Text { get; private set; }

    internal string? Copied { get; private set; }

    internal string? Folder { get; private set; }

    internal Uri? Page { get; private set; }

    internal bool LaunchFails { get; set; }

    internal bool IsClosed { get; private set; }

    public void SetTitle(string title) => Title = title;

    public void SetTheme(ThemeMode mode) => Theme = mode;

    public void SetMark(CommandId command, bool marked) => Marks[command] = marked;

    public void SetBusy(bool busy) => Busy.Add(busy);

    public void ShowNotice(string message) => Notice = message;

    public void ShowWarningMarker(bool shown) => WarningMarker = shown;

    public void ShowAbout(AboutInfo about, string licenses) =>
        (About, Licenses) = (about, licenses);

    public void ShowText(string title, string text, bool atEnd) => Text = text;

    public void CopyText(string text, Action failed)
    {
        if (CannotCopy)
        {
            failed();
            return;
        }
        Copied = text;
    }

    public void OpenFolder(string folder, Action failed)
    {
        Folder = folder;
        FailIfAsked(failed);
    }

    public void OpenPage(Uri page, Action failed)
    {
        Page = page;
        FailIfAsked(failed);
    }

    /// <summary>Runs right before the window closes.</summary>
    internal Action? Closing { get; set; }

    public void CloseNow()
    {
        Closing?.Invoke();
        IsClosed = true;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    internal void RequestClose() => CloseRequested?.Invoke();

    internal void Choose(CommandId command) => CommandChosen?.Invoke(command);

    private void FailIfAsked(Action failed)
    {
        if (LaunchFails)
        {
            failed();
        }
    }
}

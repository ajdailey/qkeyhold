using QKeyhold.App.Command;
using QKeyhold.App.Config;
using QKeyhold.App.View;

namespace QKeyhold.App.Tests.Databases;

/// <summary>Records tabs, recent files and layout.</summary>
internal sealed class FakeDatabasesView : IDatabasesView
{
    public event Action<int>? RecentChosen;

    public event Action<IDatabaseView>? TabSelected;

    public event Action<IDatabaseView>? TabCloseRequested;

    public event Action<LayoutSettings>? LayoutChanged;

    public event Action? Minimized;

    internal List<FakeDatabaseView> Tabs { get; } = [];

    internal FakeDatabaseView? Selected { get; private set; }

    internal IReadOnlyList<RecentFile> Recent { get; private set; } = [];

    internal LayoutSettings? Layout { get; private set; }

    internal Dictionary<CommandId, bool> Enabled { get; } = [];

    /// <summary>The file the user chooses next, or null for Cancel.</summary>
    internal string? Choice { get; set; }

    internal string? Overlay { get; private set; }

    internal bool IsFailure { get; private set; }

    /// <summary>Whether the message was taken away without fading.</summary>
    internal bool? IsGoneAtOnce { get; private set; }

    internal int Dropped { get; private set; }

    public void DropChoice() => Dropped++;

    public void ShowOverlay(string text, bool isFailure) =>
        (Overlay, IsFailure, IsGoneAtOnce) = (text, isFailure, null);

    public void HideOverlay(bool atOnce)
    {
        if (Overlay is not null)
        {
            (Overlay, IsGoneAtOnce) = (null, atOnce);
        }
    }

    internal FileChoice? Asked { get; private set; }

    public IDatabaseView AddTab()
    {
        var tab = new FakeDatabaseView();
        Tabs.Add(tab);
        return tab;
    }

    public void RemoveTab(IDatabaseView tab)
    {
        Tabs.Remove((FakeDatabaseView)tab);
        if (Selected == tab)
        {
            Selected = null;
        }
    }

    public void SelectTab(IDatabaseView tab) => Selected = (FakeDatabaseView)tab;

    public void ShowRecent(IReadOnlyList<RecentFile> files) => Recent = files;

    public void SetLayout(LayoutSettings layout) => Layout = layout;

    public void SetEnabled(CommandId command, bool enabled) => Enabled[command] = enabled;

    public void ChooseFile(FileChoice choice, Action<string> chosen)
    {
        Asked = choice;
        if (Choice is { } path)
        {
            chosen(path);
        }
    }

    internal void ChooseRecent(int index) => RecentChosen?.Invoke(index);

    internal void Click(FakeDatabaseView tab)
    {
        Selected = tab;
        TabSelected?.Invoke(tab);
    }

    internal void RequestClose(FakeDatabaseView tab) => TabCloseRequested?.Invoke(tab);

    internal void Minimize() => Minimized?.Invoke();

    internal void ChangeLayout(LayoutSettings layout) => LayoutChanged?.Invoke(layout);
}

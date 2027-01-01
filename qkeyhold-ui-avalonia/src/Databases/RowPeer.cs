using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.VisualTree;

namespace QKeyhold.Ui.Databases;

/// <summary>A list or tree for a screen reader: the lines on the screen.</summary>
internal sealed class RowPanelPeer(RowPanel owner)
    : ControlAutomationPeer(owner),
        ISelectionProvider
{
    public bool CanSelectMultiple => false;

    public bool IsSelectionRequired => false;

    public IReadOnlyList<AutomationPeer> GetSelection() =>
        [.. owner.Lines.Where(line => line.IsSelected).Select(GetOrCreate)];

    protected override AutomationControlType GetAutomationControlTypeCore() =>
        owner is GroupTree ? AutomationControlType.Tree : AutomationControlType.List;
}

/// <summary>A line for a screen reader. It keeps no text: each question reads the line.</summary>
internal sealed class RowPeer(RowView owner)
    : ControlAutomationPeer(owner),
        ISelectionItemProvider,
        IExpandCollapseProvider
{
    public bool IsSelected => owner.IsSelected;

    public ISelectionProvider? SelectionContainer =>
        List is { } list ? GetOrCreate(list).GetProvider<ISelectionProvider>() : null;

    public ExpandCollapseState ExpandCollapseState =>
        owner is not GroupLine { HasGroups: true } group ? ExpandCollapseState.LeafNode
        : group.IsExpanded ? ExpandCollapseState.Expanded
        : ExpandCollapseState.Collapsed;

    public bool ShowsMenu => false;

    private RowPanel? List => owner.GetVisualParent() as RowPanel;

    public void Select() => Do(list => list.Choose(owner.Index));

    public void AddToSelection() => Select();

    /// <summary>One row is always selected once the user chose one.</summary>
    public void RemoveFromSelection() { }

    public void Expand() => Toggle(ExpandCollapseState.Collapsed);

    public void Collapse() => Toggle(ExpandCollapseState.Expanded);

    protected override string? GetNameCore() => owner.Spoken;

    protected override int GetPositionInSetCore() => owner.Index + 1;

    protected override int GetSizeOfSetCore() => List?.Count ?? 0;

    protected override AutomationControlType GetAutomationControlTypeCore() =>
        owner is GroupLine ? AutomationControlType.TreeItem : AutomationControlType.ListItem;

    /// <summary>The name has every cell.</summary>
    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() => null;

    protected override object? GetProviderCore(Type providerType) =>
        providerType == typeof(IExpandCollapseProvider) && owner is not GroupLine
            ? null
            : base.GetProviderCore(providerType);

    private void Toggle(ExpandCollapseState from)
    {
        if (ExpandCollapseState == from)
        {
            Do(list => (list as GroupTree)?.Toggle(owner.Index));
        }
    }

    /// <summary>A screen reader can hold a line that shows nothing any more.</summary>
    private void Do(Action<RowPanel> action)
    {
        EnsureEnabled();
        if (owner.Index >= 0 && List is { } list)
        {
            action(list);
        }
    }
}

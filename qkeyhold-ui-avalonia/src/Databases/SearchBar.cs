using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Ui.Icons;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// The field for the search with its two choices, and the line with the result. The field is a text box of
/// the toolkit, which keeps what was typed in strings; <see cref="Clear"/> drops them.
/// </summary>
internal sealed class SearchBar : StackPanel
{
    /// <summary>Below this width the word for the regular expression is short.</summary>
    private const double _narrow = 480;

    /// <summary>With less room than this for the field, its choices go under it.</summary>
    private const double _smallestField = 100;

    private readonly TextBlock _result = new()
    {
        TextWrapping = TextWrapping.Wrap,
        IsVisible = false,
        Margin = new Thickness(0, 6, 0, 0),
    };

    /// <summary>True while the program changes the field itself.</summary>
    private bool _isClearing;

    /// <summary>Creates an empty bar.</summary>
    internal SearchBar()
    {
        Margin = new Thickness(10, 6);
        Box = new TextBox
        {
            MaxLength = SearchForm.LongestText,
            // The steps to undo would keep the texts after a lock.
            IsUndoEnabled = false,
            PlaceholderText = Messages.Get(UiText.SearchTitle),
            InnerLeftContent = new IconView(16, Signs.Search)
            {
                Margin = new Thickness(8, 0, 0, 0),
            },
        };
        AutomationProperties.SetName(Box, Messages.Get(UiText.SearchTitle));
        Where = new ComboBox
        {
            ItemsSource = new[]
            {
                Messages.Get(UiText.SearchAllGroups),
                Messages.Get(UiText.SearchThisGroup),
            },
            SelectedIndex = 0,
        };
        AutomationProperties.SetName(Where, Messages.Get(UiText.SearchWhere));
        Pattern = new CheckBox { Content = Messages.Get(UiText.SearchPattern), MinWidth = 0 };
        AutomationProperties.SetName(Pattern, Messages.Get(UiText.SearchPattern));
        ToolTip.SetTip(Pattern, Messages.Get(UiText.SearchPattern));
        _result.Classes.Add("secondary");
        AutomationProperties.SetLiveSetting(_result, AutomationLiveSetting.Polite);
        PlaceChoices(isStacked: false);
        Children.Add(
            new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
                RowDefinitions = new RowDefinitions("Auto,Auto"),
                // In the order of the Tab key.
                Children = { Box, Where, Pattern },
            }
        );
        Children.Add(_result);
        // The event for the text comes later, when a lock can have cleared it.
        Box.PropertyChanged += (_, change) =>
        {
            if (change.Property == TextBox.TextProperty)
            {
                Tell();
            }
        };
        Where.SelectionChanged += (_, _) => TellChoice();
        Pattern.IsCheckedChanged += (_, _) => TellChoice();
    }

    /// <summary>Raised when the user changes the text or a choice beside a text.</summary>
    internal event Action<SearchForm>? Changed;

    /// <summary>Raised when the user goes on to the entries.</summary>
    internal event Action? Left;

    /// <summary>The field.</summary>
    internal TextBox Box { get; }

    /// <summary>All groups or the selected one.</summary>
    internal ComboBox Where { get; }

    /// <summary>Whether the text is a regular expression.</summary>
    internal CheckBox Pattern { get; }

    /// <summary>The line with the result.</summary>
    internal string? Result => _result.Text;

    /// <summary>Whether something is typed.</summary>
    internal bool HasText => !string.IsNullOrEmpty(Box.Text);

    /// <summary>Shows what came of a search.</summary>
    /// <param name="text">The line, or null for none.</param>
    internal void ShowResult(string? text) =>
        (_result.Text, _result.IsVisible) = (text, text is not null);

    /// <summary>Drops the text and the result, without an event. The choices stay.</summary>
    internal void Clear()
    {
        _isClearing = true;
        try
        {
            Box.Clear();
        }
        finally
        {
            _isClearing = false;
        }
        ShowResult(null);
    }

    /// <summary>Ends the search as Escape does.</summary>
    internal void Cancel() => Box.Clear();

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        Pattern.Content = Messages.Get(
            availableSize.Width < _narrow ? UiText.SearchPatternShort : UiText.SearchPattern
        );
        // How wide the choices are differs with the font.
        Where.Measure(Size.Infinity);
        Pattern.Measure(Size.Infinity);
        PlaceChoices(
            availableSize.Width - Where.DesiredSize.Width - Pattern.DesiredSize.Width
                < _smallestField
        );
        return base.MeasureOverride(availableSize);
    }

    /// <summary>Puts the choices beside the field, or under it.</summary>
    private void PlaceChoices(bool isStacked)
    {
        Grid.SetColumnSpan(Box, isStacked ? 4 : 2);
        Grid.SetRow(Where, isStacked ? 1 : 0);
        Grid.SetColumn(Where, isStacked ? 0 : 2);
        Where.Margin = isStacked ? new Thickness(0, 6, 8, 0) : new Thickness(8, 0);
        Grid.SetRow(Pattern, isStacked ? 1 : 0);
        Grid.SetColumn(Pattern, isStacked ? 1 : 3);
        Pattern.Margin = isStacked ? new Thickness(0, 6, 0, 0) : default;
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || !Box.IsFocused)
        {
            return;
        }
        if (e.Key == Key.Escape && HasText)
        {
            e.Handled = true;
            Cancel();
        }
        else if (e.Key is Key.Down or Key.Enter)
        {
            e.Handled = true;
            Left?.Invoke();
        }
    }

    private void TellChoice()
    {
        if (HasText)
        {
            Tell();
        }
    }

    private void Tell()
    {
        if (!_isClearing)
        {
            Changed?.Invoke(
                new SearchForm(Box.Text ?? "", Pattern.IsChecked == true, Where.SelectedIndex == 1)
            );
        }
    }
}

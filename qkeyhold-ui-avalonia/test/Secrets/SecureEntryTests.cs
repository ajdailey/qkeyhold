using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>When a secret field keeps the typed keys from other programs.</summary>
public sealed class SecureEntryTests : IDisposable
{
    private readonly SecretFieldFixture _fixture = new();

    private int Count => _fixture.Input.Count;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public async Task It_follows_the_focus()
    {
        await Active();
        Assert.Equal(1, Count);

        _fixture.Press(PhysicalKey.Tab);
        Assert.False(_fixture.Field.IsFocused);
        Assert.Equal(0, Count);

        _fixture.Field.Focus();
        Assert.Equal(1, Count);
        _fixture.Field.IsEnabled = false;
        Assert.Equal(0, Count);
        _fixture.Field.IsEnabled = true;
        _fixture.Field.Focus();
        Assert.Equal(1, Count);
        _fixture.Field.IsVisible = false;
        _fixture.Window.UpdateLayout();
        Assert.Equal(0, Count);
    }

    [AvaloniaFact]
    public async Task It_is_off_while_the_window_is_not_active()
    {
        await Active();
        Deactivate();
        Assert.True(_fixture.Field.IsFocused);
        Assert.Equal(0, Count);

        _fixture.Window.Activate();
        await Active();
        Assert.Equal(1, Count);

        // The window that is left tells nothing any more.
        _fixture.Panel.Children.Remove(_fixture.Field);
        Deactivate();
        Assert.Equal((0, 4), (Count, _fixture.Input.Calls));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task It_ends_with_the_field_and_the_window(bool close)
    {
        await Active();
        if (close)
        {
            _fixture.Window.Close();
        }
        else
        {
            _fixture.Panel.Children.Remove(_fixture.Field);
        }

        Assert.Equal((0, 2), (Count, _fixture.Input.Calls));
    }

    [AvaloniaFact]
    public async Task A_handler_that_fails_does_not_leave_it_on()
    {
        await Active();
        _fixture.Field.LostFocus += (_, _) => throw new InvalidOperationException("broken");

        Assert.Equal(1, Count);

        Assert.Throws<InvalidOperationException>(() => _fixture.Other.Focus());
        Assert.Equal(0, Count);
    }

    [AvaloniaFact]
    public async Task A_field_whose_text_cannot_be_cleared_does_not_leave_it_on()
    {
        await Active();
        _fixture.Type("mock");
        EventHandler broken = (_, _) => throw new InvalidOperationException("broken");
        _fixture.Field.Changed += broken;
        Assert.Equal(1, Count);

        using var failures = new LateFailures();
        _fixture.Panel.Children.Remove(_fixture.Field);

        Assert.Equal(0, Count);
        await Wait.Until(() => failures.Count == 1);
        _fixture.Field.Changed -= broken;
    }

    /// <summary>A popup of the system is never active itself.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task In_a_popup_it_follows_the_window(bool nested)
    {
        await Active();
        _fixture.Panel.Children.Remove(_fixture.Field);
        using var outer = BareTopLevel.CreatePopup(_fixture.Window);
        using var inner = BareTopLevel.CreatePopup(outer);
        var popup = nested ? inner : outer;
        popup.Content = _fixture.Field;
        popup.Show();
        _fixture.Field.Focus();

        Assert.Equal((true, false), (_fixture.Field.IsFocused, popup.IsActive));
        Assert.Equal(1, Count);
        Deactivate();
        Assert.Equal(0, Count);
        _fixture.Window.Activate();
        await Active();
        _fixture.Field.Focus();
        Assert.Equal(1, Count);
        popup.Content = null;
        Assert.Equal(0, Count);
        Assert.Empty(_fixture.KeyboardFailures);
    }

    [AvaloniaFact]
    public void A_field_in_no_window_is_told_once()
    {
        _fixture.Panel.Children.Remove(_fixture.Field);
        Assert.Empty(_fixture.KeyboardFailures);
        using var top = new BareTopLevel(_fixture.Field);
        _fixture.Field.Focus();
        Assert.True(_fixture.Field.IsFocused);

        Assert.Equal(0, Count);
        Assert.Single(_fixture.KeyboardFailures);
        top.Root.Content = null;
        top.Root.Content = _fixture.Field;
        top.Root.UpdateLayout();
        _fixture.Field.Focus();
        Assert.Single(_fixture.KeyboardFailures);
    }

    [AvaloniaFact]
    public async Task Typing_goes_on_without_it()
    {
        await Active();
        _fixture.Other.Focus();
        _fixture.Input.Result = () => throw new DllNotFoundException("mock");

        _fixture.Field.Focus();
        _fixture.Type("mock");

        Assert.Equal("mock", _fixture.Taken());
        Assert.Equal([nameof(DllNotFoundException)], _fixture.KeyboardFailures);
    }

    private Task Active() => Wait.Until(() => _fixture.Window.IsActive);

    /// <summary>The system's message, which the headless platform does not send.</summary>
    private void Deactivate()
    {
        typeof(WindowBase)
            .GetMethod("HandleDeactivated", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(_fixture.Window, null);
        Assert.False(_fixture.Window.IsActive);
    }
}

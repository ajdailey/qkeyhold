using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using MouseButton = Avalonia.Input.MouseButton;

namespace QKeyhold.Ui.Tests;

/// <summary>Who gets Alt: a control that reads it, or the menus.</summary>
public sealed class AltTapTests : IDisposable
{
    private readonly AltWindow _window = new();

    public AltTapTests() => _window.Show();

    public void Dispose() => _window.Close();

    [AvaloniaFact]
    public void A_tap_of_Alt_is_reported_once_and_reaches_no_other_handler()
    {
        Tap();

        Assert.Equal(1, _window.Taps);
        Assert.Empty(_window.Reader.Keys);
        Tap();
        Assert.Equal(2, _window.Taps);
    }

    [AvaloniaFact]
    public void Alt_with_a_letter_goes_to_the_control_and_opens_no_menu()
    {
        _window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        _window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Alt);
        _window.KeyReleaseQwerty(PhysicalKey.F, RawInputModifiers.Alt);
        _window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);

        Assert.Equal([Key.F], _window.Reader.Keys);
        Assert.Equal(0, _window.Taps);
    }

    [AvaloniaTheory]
    [InlineData("right")]
    [InlineData("click")]
    [InlineData("wheel")]
    [InlineData("key")]
    [InlineData("shift")]
    [InlineData("focus")]
    public void Alt_with_anything_else_is_no_tap(string what)
    {
        var place = new Point(100, 100);
        var alt = what == "right" ? PhysicalKey.AltRight : PhysicalKey.AltLeft;

        _window.KeyPressQwerty(alt, RawInputModifiers.None);
        switch (what)
        {
            case "click":
                _window.MouseDown(place, MouseButton.Left, RawInputModifiers.Alt);
                _window.MouseUp(place, MouseButton.Left, RawInputModifiers.Alt);
                break;
            case "wheel":
                _window.MouseWheel(place, new(0, 1), RawInputModifiers.Alt);
                break;
            case "key":
                _window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
                break;
            case "shift":
                _window.KeyPressQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.Alt);
                break;
            case "focus":
                _window.Other.Focus();
                _window.Reader.Focus();
                break;
        }
        // The key repeats while it is held.
        _window.KeyPressQwerty(alt, RawInputModifiers.Alt);
        _window.KeyReleaseQwerty(alt, RawInputModifiers.None);

        Assert.Equal(0, _window.Taps);
        Tap();
        Assert.Equal(1, _window.Taps);
    }

    [AvaloniaFact]
    public void Another_control_leaves_Alt_to_the_toolkit()
    {
        _window.Other.Focus();

        Tap();

        Assert.Equal(0, _window.Taps);
        Assert.Equal([Key.LeftAlt], _window.Other.Keys);
    }

    private void Tap()
    {
        _window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        _window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
    }

    /// <summary>A control that records the keys it gets.</summary>
    private sealed class KeyReader : Border
    {
        internal KeyReader()
        {
            Focusable = true;
            Height = 200;
        }

        internal List<Key> Keys { get; } = [];

        protected override void OnKeyDown(KeyEventArgs e)
        {
            Keys.Add(e.Key);
            e.Handled = true;
        }
    }

    /// <summary>A window with a control that reads Alt and one that does not.</summary>
    private sealed class AltWindow : Window
    {
        private readonly AltTap _tap;

        static AltWindow()
        {
            KeyDownEvent.AddClassHandler<AltWindow>(
                (window, e) => window._tap.Down(e),
                RoutingStrategies.Tunnel
            );
            KeyUpEvent.AddClassHandler<AltWindow>(
                (window, e) => window._tap.Up(e),
                RoutingStrategies.Tunnel
            );
        }

        internal AltWindow()
        {
            Width = 400;
            Height = 400;
            Content = new StackPanel { Children = { Reader, Other } };
            _tap = new AltTap(this, () => Reader.IsFocused, () => Taps++);
            Opened += (_, _) => Reader.Focus();
        }

        internal KeyReader Reader { get; } = new();

        internal KeyReader Other { get; } = new();

        internal int Taps { get; private set; }
    }
}

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>
/// A repeat that is taken does not reach the input method of macOS, which would offer accents.
/// </summary>
public sealed class SecretHeldKeyTests : IDisposable
{
    private readonly SecretFieldFixture _mac = new(new MacTraits());
    private bool _taken;

    public SecretHeldKeyTests() => Listen(_mac);

    public void Dispose() => _mac.Dispose();

    [AvaloniaFact]
    public void Only_the_repeats_of_a_text_key_are_taken()
    {
        Assert.False(Press(PhysicalKey.E));
        Assert.True(Press(PhysicalKey.E));
        Assert.True(Press(PhysicalKey.E));
        Assert.False(Press(PhysicalKey.A));
        Assert.False(Press(PhysicalKey.E));

        Release(PhysicalKey.E);
        Assert.False(Press(PhysicalKey.E));
        // The field takes Backspace itself.
        Assert.True(Press(PhysicalKey.Backspace));
        Assert.False(Press(PhysicalKey.E));
    }

    [AvaloniaFact]
    public void Enter_and_shortcuts_repeat()
    {
        Assert.False(Press(PhysicalKey.Enter));
        Assert.False(Press(PhysicalKey.Enter));
        Assert.False(Press(PhysicalKey.W, RawInputModifiers.Meta));
        Assert.False(Press(PhysicalKey.W, RawInputModifiers.Meta));
    }

    /// <summary>macOS tells no release of a key while Cmd is down.</summary>
    [AvaloniaFact]
    public void A_key_whose_release_was_not_told_is_not_lost()
    {
        Press(PhysicalKey.E);
        Press(PhysicalKey.MetaLeft);
        Release(PhysicalKey.MetaLeft);
        Assert.False(Press(PhysicalKey.E));

        // Cmd+W, and then a "w".
        Press(PhysicalKey.MetaLeft);
        Press(PhysicalKey.W, RawInputModifiers.Meta);
        Release(PhysicalKey.MetaLeft);
        Assert.False(Press(PhysicalKey.W));

        _mac.Other.Focus();
        _mac.Field.Focus();
        Assert.False(Press(PhysicalKey.E));
    }

    /// <summary>With fast typing the letter before is released while the next one is held.</summary>
    [AvaloniaFact]
    public void The_release_of_an_earlier_key_does_not_end_the_repeats()
    {
        Press(PhysicalKey.A);
        Press(PhysicalKey.E);
        Release(PhysicalKey.A);

        Assert.True(Press(PhysicalKey.E));
    }

    /// <summary>A key can miss its release with no other key and no change of the focus.</summary>
    [AvaloniaFact]
    public void A_press_that_comes_too_late_for_a_repeat_is_a_new_one()
    {
        var clock = new Clock();
        var line = new Border { Focusable = true };
        _ = new SecretHeldKey(line, new(line), new(new()), clock);
        _mac.Panel.Children.Add(line);
        line.Focus();
        Assert.True(line.IsFocused);
        Assert.False(Press(PhysicalKey.E));

        // The time counts from the last repeat.
        for (var repeat = 0; repeat < 3; repeat++)
        {
            clock.Now += TimeSpan.FromSeconds(1.8);
            Assert.True(Press(PhysicalKey.E));
        }

        clock.Now += TimeSpan.FromSeconds(2.1);
        Assert.False(Press(PhysicalKey.E));
        Assert.True(Press(PhysicalKey.E));
    }

    [AvaloniaFact]
    public void A_dead_key_gets_its_letter()
    {
        var method = Client();
        Press(PhysicalKey.E);
        method.SetPreeditText("mock");
        Assert.False(Press(PhysicalKey.E));

        method.SetPreeditText(null);
        Assert.True(Press(PhysicalKey.E));
    }

    /// <summary>The toolkit marks a key that can start a composition, before the method has it.</summary>
    [AvaloniaFact]
    public void An_input_method_that_composes_gets_its_keys()
    {
        for (var repeat = 0; repeat < 3; repeat++)
        {
            var press = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.ImeProcessed,
                PhysicalKey = PhysicalKey.E,
                KeySymbol = "e",
            };
            _mac.Field.RaiseEvent(press);

            Assert.False(press.Handled);
        }
    }

    [AvaloniaFact]
    public void The_switch_gets_its_keys()
    {
        SecretFieldFixture.Part<Avalonia.Controls.Primitives.ToggleButton>(_mac.Field).Focus();
        Press(PhysicalKey.E);

        Assert.False(Press(PhysicalKey.E));
    }

    [AvaloniaFact]
    public void Elsewhere_every_repeat_is_typed()
    {
        using var linux = new SecretFieldFixture();
        Listen(linux);
        linux.Press(PhysicalKey.E);
        linux.Press(PhysicalKey.E);

        Assert.False(_taken);
    }

    private sealed class Clock : TimeProvider
    {
        internal TimeSpan Now { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;
    }

    private void Listen(SecretFieldFixture fixture) =>
        fixture.Window.AddHandler(
            InputElement.KeyDownEvent,
            (_, e) => _taken = e.Handled,
            RoutingStrategies.Bubble,
            handledEventsToo: true
        );

    private bool Press(PhysicalKey key, RawInputModifiers held = RawInputModifiers.None)
    {
        _taken = false;
        _mac.Press(key, held);
        return _taken;
    }

    private void Release(PhysicalKey key) =>
        _mac.Window.KeyReleaseQwerty(key, RawInputModifiers.None);

    private Avalonia.Input.TextInput.TextInputMethodClient Client()
    {
        var request = new Avalonia.Input.TextInput.TextInputMethodClientRequestedEventArgs
        {
            RoutedEvent = InputElement.TextInputMethodClientRequestedEvent,
        };
        _mac.Field.RaiseEvent(request);
        return request.Client!;
    }
}

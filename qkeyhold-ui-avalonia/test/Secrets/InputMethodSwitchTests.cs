using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>
/// That the toolkit turns the system's input method off for a secret field, whatever had the focus
/// before it.
/// </summary>
public sealed class InputMethodSwitchTests : IDisposable
{
    private readonly List<Window> _windows = [];

    public void Dispose() => _windows.ForEach(window => window.Close());

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task It_is_off_for_a_field_that_is_first_in_the_window(bool xim)
    {
        var model = Model(xim);
        var field = Create();
        var window = Show(model, field);
        field.Focus();
        // The platform tells later that the window is active, as X11 does.
        Assert.Equal((true, false), (field.IsFocused, window.IsActive));
        await Off(model, window);

        Assert.Equal("off", model.Calls[^1]);
    }

    [AvaloniaFact]
    public async Task It_is_off_in_a_second_window_and_after_a_change_of_the_language()
    {
        var model = new InputMethodModel.Windows();
        var first = Create();
        var firstWindow = Show(model, first);
        first.Focus();
        await Off(model, firstWindow);

        var second = Create();
        var secondWindow = Show(model, second);
        second.Focus();
        await Off(model, secondWindow);
        model.ChangeLanguage();

        Assert.False(model.IsOn(Platform(secondWindow)));
        Assert.False(model.IsOn(Platform(firstWindow)));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_text_box_beside_it_has_the_input_method(bool xim)
    {
        var model = Model(xim);
        var (field, other, box) = (Create(), Create(), new TextBox());
        var window = Show(model, new StackPanel { Children = { field, other, box } });
        field.Focus();
        await Off(model, window);

        box.Focus();
        await Wait.Until(() => model.IsOn(Platform(window)));
        other.Focus();
        await Off(model, window);
        field.Focus();
        await Off(model, window);
    }

    [AvaloniaFact]
    public async Task The_method_that_dead_keys_need_stays_on()
    {
        var model = new InputMethodModel.Windows();
        var field = Create(new MacTraits());
        var window = Show(model, field);
        field.Focus();
        await Wait.Until(() => window.IsActive);

        Assert.Equal(["on"], model.Calls);
        SecretFieldFixture.Part<Avalonia.Controls.Primitives.ToggleButton>(field).Focus();
        Assert.Equal(["on", "reset", "off"], model.Calls);
    }

    private static InputMethodModel Model(bool xim) =>
        xim ? new InputMethodModel.Xim() : new InputMethodModel.Windows();

    private static SecretField Create(OsTraits? os = null) =>
        new(os ?? new LinuxTraits(), new SecureKeyboard(new FakeSecureInput()));

    private static object Platform(Window window) => BareTopLevel.Platform(window);

    private static Task Off(InputMethodModel model, Window window) =>
        Wait.Until(() => window.IsActive && !model.IsOn(Platform(window)));

    private Window Show(InputMethodModel model, Control content)
    {
        var window = model.CreateWindow();
        _windows.Add(window);
        window.Content = content;
        window.Show();
        return window;
    }
}

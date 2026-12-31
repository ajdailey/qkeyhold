using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Styling;
using Avalonia.VisualTree;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>A window with two secret fields, the first with the focus.</summary>
internal sealed class SecretFieldFixture : IDisposable
{
    private readonly SecureKeyboardUse _use;

    internal SecretFieldFixture(OsTraits? os = null)
    {
        Keyboard = new SecureKeyboard(Input);
        _use = Keyboard.Start(KeyboardFailures.Add);
        Field = new SecretField(os ?? new LinuxTraits(), Keyboard)
        {
            Texts = new SecretTexts("Show", "Paste", "Shown.", "Caps."),
        };
        Panel = new StackPanel
        {
            Margin = new Thickness(10),
            Spacing = 10,
            Children =
            {
                new Label { Content = "_Mock", Target = Field },
                Field,
                Other,
            },
        };
        Window = new Window
        {
            Width = 300,
            Height = 200,
            Content = Panel,
        };
        Field.Changed += (_, _) => Changes++;
        Field.Refused += (_, e) => Refusals.Add(e.Reason);
        Window.Show();
        Field.Focus();
        Window.UpdateLayout();
    }

    /// <summary>The system's switch, which only counts.</summary>
    internal FakeSecureInput Input { get; } = new();

    internal SecureKeyboard Keyboard { get; }

    internal List<string> KeyboardFailures { get; } = [];

    internal SecretBuffers Buffers { get; } = new();

    internal Window Window { get; }

    internal StackPanel Panel { get; }

    internal SecretField Field { get; }

    internal SecretField Other { get; } = new();

    internal int Changes { get; private set; }

    internal List<SecretRefusal> Refusals { get; } = [];

    internal SecretPresenter Line => Part<SecretPresenter>(Field);

    /// <summary>The input method client the field gives to the toolkit, or null.</summary>
    internal TextInputMethodClient? Client
    {
        get
        {
            var request = new TextInputMethodClientRequestedEventArgs
            {
                RoutedEvent = InputElement.TextInputMethodClientRequestedEvent,
            };
            Field.RaiseEvent(request);
            return request.Client;
        }
    }

    public void Dispose()
    {
        Window.Close();
        _use.Dispose();
        Buffers.Dispose();
        Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
    }

    internal static T Part<T>(Visual root)
        where T : Visual => root.GetVisualDescendants().OfType<T>().First();

    /// <summary>Types one character at a time, as a keyboard does.</summary>
    internal void Type(string text)
    {
        foreach (var letter in text)
        {
            Window.KeyTextInput(letter.ToString());
        }
    }

    internal void Press(PhysicalKey key, RawInputModifiers held = RawInputModifiers.None) =>
        Window.KeyPressQwerty(key, held);

    /// <summary>Takes the text and gives it as a string, which only a test may.</summary>
    internal string Taken()
    {
        using var secret = Field.Take();
        return secret.Span.ToString();
    }

    /// <summary>The place in the window of a distance from the start of the text.</summary>
    internal Point At(double left) =>
        Line.TranslatePoint(new Point(left, Line.Bounds.Height / 2), Window)!.Value;
}

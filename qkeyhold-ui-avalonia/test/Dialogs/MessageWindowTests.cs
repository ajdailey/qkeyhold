using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QKeyhold.Ui.Dialogs;

namespace QKeyhold.Ui.Tests;

public sealed class MessageWindowTests
{
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Escape)]
    public void It_shows_the_message_and_a_key_closes_it(PhysicalKey key)
    {
        var window = new MessageWindow("title", "mock reason");
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Show();
        try
        {
            Assert.Equal("title", window.Title);
            // It blocks no other window.
            Assert.True(window.CanMinimize);
            Assert.Equal("mock reason", window.FindControl<SelectableTextBlock>("Body")!.Text);

            window.KeyPressQwerty(key, RawInputModifiers.None);

            Assert.True(closed);
        }
        finally
        {
            window.Close();
        }
    }
}

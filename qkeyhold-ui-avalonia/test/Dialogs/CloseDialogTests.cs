using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QKeyhold.Ui.Dialogs;

namespace QKeyhold.Ui.Tests.Dialogs;

public sealed class CloseDialogTests
{
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Escape)]
    public void Enter_and_Escape_keep_the_window_open(PhysicalKey key) =>
        Assert.False(Answer(dialog => dialog.KeyPressQwerty(key, RawInputModifiers.None)));

    [AvaloniaFact]
    public void Only_the_close_button_closes_the_window() =>
        Assert.True(
            Answer(dialog => WindowFixture.Click(dialog.FindControl<Button>("CloseButton")!))
        );

    private static bool? Answer(Action<CloseDialog> act)
    {
        bool? answer = null;
        var dialog = new CloseDialog("mock question", close => answer = close);
        dialog.Show();
        dialog.UpdateLayout();
        AccessKeys.CheckControls(dialog);
        act(dialog);
        return answer;
    }
}

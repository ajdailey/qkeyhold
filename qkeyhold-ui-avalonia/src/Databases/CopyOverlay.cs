using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// A short text over the middle of the window. It takes no clicks, no keys and no focus, and a screen reader
/// tells it once. The toolkit does not know whether the user asks the system for less motion, so it fades for all.
/// </summary>
internal sealed class CopyOverlay : Border
{
    private static readonly TimeSpan _fade = TimeSpan.FromMilliseconds(250);

    private readonly UiTasks _tasks;
    private readonly TextBlock _text = new()
    {
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center,
    };
    private CancellationTokenSource? _fading;

    /// <summary>Creates it without a text.</summary>
    /// <param name="tasks">Runs the fading.</param>
    internal CopyOverlay(UiTasks tasks)
    {
        _tasks = tasks;
        Child = _text;
        Classes.Add("overlay");
        (IsHitTestVisible, Focusable, IsVisible) = (false, false, false);
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        Margin = new Thickness(24);
        MaxWidth = 420;
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);
    }

    /// <summary>The text, or null.</summary>
    internal string? Text => _text.Text;

    /// <summary>Shows a text in place of the one before.</summary>
    /// <param name="text">The text.</param>
    /// <param name="isFailure">Whether it tells of a failure.</param>
    internal void Show(string text, bool isFailure)
    {
        // The same text again is told again.
        Hide();
        Classes.Set("failure", isFailure);
        IsVisible = true;
        _text.Text = text;
    }

    /// <summary>Takes the text away at once.</summary>
    internal void Hide()
    {
        _ = _fading?.CancelAsync();
        _fading = null;
        (IsVisible, Opacity, _text.Text) = (false, 1, null);
    }

    /// <summary>Lets the text fade.</summary>
    internal void Fade()
    {
        if (!IsVisible || _fading is not null)
        {
            return;
        }
        var fading = new CancellationTokenSource();
        _fading = fading;
        _tasks.Start(
            "fade",
            async () =>
            {
                var animation = new Animation
                {
                    Duration = _fade,
                    FillMode = FillMode.Forward,
                    Children =
                    {
                        new KeyFrame
                        {
                            Cue = new Cue(0),
                            Setters = { new Setter(OpacityProperty, 1.0) },
                        },
                        new KeyFrame
                        {
                            Cue = new Cue(1),
                            Setters = { new Setter(OpacityProperty, 0.0) },
                        },
                    },
                };
                await animation.RunAsync(this, fading.Token);
                if (_fading == fading)
                {
                    Hide();
                }
            },
            Hide
        );
    }
}

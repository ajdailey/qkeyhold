using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace QKeyhold.Ui.Icons;

/// <summary>Draws a picture of lines in the color of the text around it. A screen reader skips it.</summary>
internal sealed class IconView : Control
{
    /// <summary>The square the pictures are drawn for.</summary>
    private const double _grid = 24;

    static IconView() => AffectsRender<IconView>(TextElement.ForegroundProperty);

    /// <summary>Creates an icon.</summary>
    /// <param name="size">Its width and height.</param>
    /// <param name="picture">The picture, or null for none yet.</param>
    internal IconView(double size, Geometry? picture = null)
    {
        (Width, Height, Picture) = (size, size, picture);
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
    }

    /// <summary>The picture.</summary>
    internal Geometry? Picture
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                InvalidateVisual();
            }
        }
    }

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        if (Picture is not { } picture || TextElement.GetForeground(this) is not { } color)
        {
            return;
        }
        var pen = new Pen(color, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var scale = Matrix.CreateScale(Bounds.Width / _grid, Bounds.Height / _grid);
        using (context.PushTransform(scale))
        {
            context.DrawGeometry(null, pen, picture);
        }
    }
}

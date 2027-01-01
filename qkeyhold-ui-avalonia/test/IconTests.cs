using Avalonia;
using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using QKeyhold.App.View;
using QKeyhold.Ui.Icons;

namespace QKeyhold.Ui.Tests;

public sealed class IconTests
{
    [AvaloniaFact]
    public void Each_standard_icon_has_a_picture_of_its_own()
    {
        Assert.Equal(StandardIcon.Count, StandardIcons.Names.Count);
        Assert.Equal(StandardIcon.Count, StandardIcons.Names.Distinct().Count());
        foreach (var size in new[] { 16, 24, 32 })
        {
            var pictures = Enumerable
                .Range(0, StandardIcon.Count)
                .Select(number => Convert.ToHexString(Draw(number, size)))
                .ToList();

            Assert.DoesNotContain(Convert.ToHexString(Draw(null, size)), pictures);
            Assert.Equal(StandardIcon.Count, pictures.Distinct().Count());
        }
    }

    /// <summary>Key and folder, whose numbers the program uses itself.</summary>
    [AvaloniaFact]
    public void The_numbers_of_KeePass_are_kept()
    {
        Assert.Equal("key", StandardIcons.Names[StandardIcon.Key]);
        Assert.Equal("folder", StandardIcons.Names[StandardIcon.Folder]);
        Assert.Equal("trash", StandardIcons.Names[43]);
        Assert.Equal("penguin", StandardIcons.Names[62]);
        Assert.Equal("device-mobile", StandardIcons.Names[68]);
    }

    private static byte[] Draw(int? number, int size)
    {
        var icon = new IconView(size, number is { } each ? StandardIcons.Picture(each) : null);
        icon.SetValue(TextElement.ForegroundProperty, Brushes.Red);
        icon.Measure(new Size(size, size));
        icon.Arrange(new Rect(0, 0, size, size));
        using var bitmap = new RenderTargetBitmap(new PixelSize(size, size));
        bitmap.Render(icon);
        using var file = new MemoryStream();
        // The same picture gives the same file.
        bitmap.Save(file, new PngBitmapEncoderOptions());
        return file.ToArray();
    }
}

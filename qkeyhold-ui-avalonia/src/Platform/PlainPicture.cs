using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace QKeyhold.Ui.Platform;

/// <summary>
/// The icon of the program on a plain ground, in any size: what the system can show of a window without its
/// content.
/// </summary>
internal sealed class PlainPicture
{
    /// <summary>A light gray, on which the icon shows.</summary>
    private const uint _ground = 0xFFF2F2F2;

    /// <summary>The part of the shorter side that the icon can take.</summary>
    private const double _part = 0.6;

    /// <summary>The sides of the icons, the largest first.</summary>
    internal static readonly int[] Sides = [256, 128, 64, 48, 32, 24, 16];

    private readonly int[] _icon = [];
    private readonly int _side;

    /// <summary>Creates the picture.</summary>
    /// <param name="size">Width and height, above 0.</param>
    /// <param name="openIcon">Opens the icon of a side, a PNG.</param>
    internal PlainPicture(PixelSize size, Func<int, Stream> openIcon)
    {
        Size = size;
        _side = Sides.FirstOrDefault(side => side <= Math.Min(size.Width, size.Height) * _part);
        if (_side == 0)
        {
            return;
        }
        using var source = openIcon(_side);
        using var icon = new Bitmap(source);
        using var pixels = new WriteableBitmap(
            icon.PixelSize,
            icon.Dpi,
            PixelFormat.Bgra8888,
            AlphaFormat.Premul
        );
        using var buffer = pixels.Lock();
        icon.CopyPixels(buffer);
        _icon = new int[_side * _side];
        for (var y = 0; y < _side; y++)
        {
            var row = buffer.Address + (y * buffer.RowBytes);
            Marshal.Copy(row, _icon, y * _side, _side);
        }
    }

    /// <summary>Its width and height.</summary>
    internal PixelSize Size { get; }

    /// <summary>Returns a row of opaque pixels: blue in the lowest byte, then green, red and 255.</summary>
    /// <param name="y">Its place from the top.</param>
    internal int[] Row(int y)
    {
        var row = new int[Size.Width];
        Array.Fill(row, unchecked((int)_ground));
        var (left, top) = ((Size.Width - _side) / 2, (Size.Height - _side) / 2);
        if (y >= top && y < top + _side)
        {
            for (var x = 0; x < _side; x++)
            {
                row[left + x] = OnGround(unchecked((uint)_icon[((y - top) * _side) + x]));
            }
        }
        return row;
    }

    /// <summary>Puts a pixel, multiplied with its opacity, on the ground.</summary>
    private static int OnGround(uint pixel)
    {
        var rest = 255 - (pixel >> 24);
        var mixed = 0xFF000000;
        for (var shift = 0; shift < 24; shift += 8)
        {
            var part = ((pixel >> shift) & 0xFF) + (((_ground >> shift) & 0xFF) * rest / 255);
            mixed |= Math.Min(part, 255) << shift;
        }
        return unchecked((int)mixed);
    }
}

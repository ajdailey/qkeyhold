using System.Runtime.InteropServices;
using Avalonia.Controls;
using static QKeyhold.Ui.Platform.ObjectiveC;

namespace QKeyhold.Ui.Platform;

/// <summary>macOS: the picture of a window in the Dock, which is the icon of the program.</summary>
/// <param name="openIcon">Opens the icon of a side, a PNG.</param>
internal sealed class MacMinimizedPicture(Func<int, Stream> openIcon) : IMinimizedPicture
{
    /// <inheritdoc/>
    public void Set(Window window, Action minimizes) => Switch(window, isOn: true);

    /// <inheritdoc/>
    public void Switch(Window window, bool isOn)
    {
        var target = window.TryGetPlatformHandle() switch
        {
            { HandleDescriptor: "NSWindow" } own => own.Handle,
            { HandleDescriptor: "NSView", Handle: not 0 } view => Call(view.Handle, "window"),
            _ => 0,
        };
        if (target == 0)
        {
            throw new InvalidOperationException("No window of the system");
        }
        if (!isOn)
        {
            // Without one the system takes the last content.
            Send(target, Name("setMiniwindowImage:"), 0);
            return;
        }
        using var source = openIcon(PlainPicture.Sides[0]);
        using var image = new MemoryStream();
        source.CopyTo(image);
        var picture = Picture(image.ToArray());
        if (picture == 0)
        {
            throw new InvalidOperationException("No picture");
        }
        Send(target, Name("setMiniwindowImage:"), picture);
        // The window has it now.
        Call(picture, "release");
    }

    /// <summary>Makes a picture of the system, which the caller releases, or 0.</summary>
    private static nint Picture(byte[] image)
    {
        LoadAppKit();
        var bytes = Marshal.AllocCoTaskMem(image.Length);
        try
        {
            Marshal.Copy(image, 0, bytes, image.Length);
            // It copies the bytes.
            var data = Send(
                objc_getClass("NSData"),
                Name("dataWithBytes:length:"),
                bytes,
                image.Length
            );
            return Send(Call(objc_getClass("NSImage"), "alloc"), Name("initWithData:"), data);
        }
        finally
        {
            Marshal.FreeCoTaskMem(bytes);
        }
    }
}

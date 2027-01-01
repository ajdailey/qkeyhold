using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;
using QKeyhold.Core.Logging;

namespace QKeyhold.Ui.Platform;

/// <summary>
/// Windows: the previews of the taskbar and of Alt+Tab. The system asks the window for them in place of its own
/// picture, and gets a <see cref="PlainPicture"/>, whether the window is minimized or not.
/// </summary>
/// <param name="openIcon">Opens the icon of a side, a PNG.</param>
/// <param name="log">Receives failures, the first of each kind.</param>
internal sealed class WindowsMinimizedPicture(Func<int, Stream> openIcon, ILogger log)
    : IMinimizedPicture
{
    private const uint _thumbnail = 0x0323;
    private const uint _livePreview = 0x0326;
    private const uint _command = 0x0112;
    private const nint _minimize = 0xF020;

    /// <summary>The system uses the lowest four bits of a command itself.</summary>
    private const nint _commandBits = 0xFFF0;

    /// <summary>DWMWA_FORCE_ICONIC_REPRESENTATION and DWMWA_HAS_ICONIC_BITMAP.</summary>
    private const uint _forceIconic = 7;
    private const uint _hasBitmap = 10;

    /// <summary>The largest sides of a picture. A message can come from any program, with any size.</summary>
    private const int _largestThumbnail = 1024;
    private const int _largestPreview = 4096;

    /// <summary>The whole window, and before the call returns.</summary>
    private const uint _drawNow = 0x0001 | 0x0100;

    private readonly HashSet<uint> _failed = [];

    /// <summary>The windows with the answers, each once.</summary>
    private readonly ConditionalWeakTable<Window, object> _answering = [];

    /// <inheritdoc/>
    public void Set(Window window, Action minimizes)
    {
        // A window without a handle fails here, and gets no hook.
        _ = HandleOf(window);
        // The system asks as soon as it knows, so the answers come first. They stay after a failure, as the message
        // before the minimizing counts then.
        if (_answering.TryAdd(window, window))
        {
            Answer(window, minimizes);
        }
        Switch(window, isOn: true);
    }

    /// <inheritdoc/>
    public void Switch(Window window, bool isOn)
    {
        foreach (var attribute in new[] { _hasBitmap, _forceIconic })
        {
            var value = isOn ? 1 : 0;
            Check(DwmSetWindowAttribute(HandleOf(window), attribute, ref value, sizeof(int)));
        }
    }

    /// <summary>Answers the messages of the system to a window.</summary>
    private void Answer(Window window, Action minimizes) =>
        Win32Properties.AddWndProcHookCallback(
            window,
            (nint target, uint message, nint what, nint detail, ref bool isHandled) =>
            {
                if (message == _command && (what & _commandBits) == _minimize)
                {
                    // Also the last picture of the window itself has no password then.
                    Try(message, () =>
                    {
                        minimizes();
                        DrawNow(target);
                        // The system has the new content before it minimizes the window.
                        Check(DwmFlush());
                    });
                }
                else if (message is _thumbnail or _livePreview)
                {
                    isHandled = true;
                    Try(message, () => Answer(target, message, detail, PreviewSize(window)));
                }
                return 0;
            }
        );

    /// <summary>Draws a window before the call returns.</summary>
    /// <param name="window">The window. With 0 the system would draw the desktop.</param>
    internal static void DrawNow(nint window) => RedrawWindow(window, 0, 0, _drawNow);

    /// <summary>The size of a picture the system asks for.</summary>
    /// <param name="message">The number of the message.</param>
    /// <param name="detail">Its second parameter: the largest width, and below it the largest height.</param>
    /// <param name="window">The size of the window.</param>
    /// <returns>Null when nothing fits.</returns>
    internal static PixelSize? SizeOf(uint message, nint detail, PixelSize window)
    {
        var (size, largest) =
            message == _thumbnail
                ? (
                    new PixelSize((int)((detail >> 16) & 0xFFFF), (int)(detail & 0xFFFF)),
                    _largestThumbnail
                )
                : (window, _largestPreview);
        return size is { Width: > 0, Height: > 0 }
            ? new PixelSize(Math.Min(size.Width, largest), Math.Min(size.Height, largest))
            : null;
    }

    /// <summary>Makes a bitmap of the system. The caller disposes it.</summary>
    /// <param name="size">Its size, above 0 and bounded.</param>
    /// <param name="openIcon">Opens the icon of a side, a PNG.</param>
    internal static SafeHandle CreateBitmap(PixelSize size, Func<int, Stream> openIcon)
    {
        var picture = new PlainPicture(size, openIcon);
        var header = new BitmapHeader
        {
            Size = (uint)Marshal.SizeOf<BitmapHeader>(),
            Width = size.Width,
            // The first row is the one on top.
            Height = -size.Height,
            Planes = 1,
            BitsPerPixel = 32,
        };
        var bitmap = CreateDIBSection(0, ref header, 0, out var pixels, 0, 0);
        if (bitmap.IsInvalid || pixels == 0)
        {
            bitmap.Dispose();
            throw new InvalidOperationException("No bitmap");
        }
        for (var y = 0; y < size.Height; y++)
        {
            Marshal.Copy(picture.Row(y), 0, pixels + ((nint)y * size.Width * 4), size.Width);
        }
        return bitmap;
    }

    private void Answer(nint target, uint message, nint detail, PixelSize window)
    {
        if (SizeOf(message, detail, window) is not { } size)
        {
            return;
        }
        // The system copies it.
        using var bitmap = CreateBitmap(size, openIcon);
        Check(
            message == _thumbnail
                ? DwmSetIconicThumbnail(target, bitmap, 0)
                : DwmSetIconicLivePreviewBitmap(target, bitmap, 0, 0)
        );
    }

    /// <summary>The size of the content, which the toolkit keeps while the window is minimized.</summary>
    private static PixelSize PreviewSize(Window window) =>
        PixelSize.FromSize(window.ClientSize, window.RenderScaling);

    private static nint HandleOf(Window window) =>
        window.TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: not 0 and var handle }
            ? handle
            : throw new InvalidOperationException("No window of the system");

    private static void Check(int result)
    {
        if (result != 0)
        {
            throw new InvalidOperationException("The system refused") { HResult = result };
        }
    }

    /// <summary>An exception must not pass through the code of the system, which would end the program.</summary>
    private void Try(uint message, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            if (_failed.Add(message))
            {
                log.LogWarning(
                    FailureText.Quiet(e),
                    "The preview of the window failed at message {Message}",
                    message
                );
            }
        }
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RedrawWindow(nint window, nint area, nint region, uint flags);

    [DllImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmSetWindowAttribute(
        nint window,
        uint attribute,
        ref int value,
        uint size
    );

    [DllImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmSetIconicThumbnail(nint window, SafeHandle bitmap, uint flags);

    [DllImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmSetIconicLivePreviewBitmap(
        nint window,
        SafeHandle bitmap,
        nint place,
        uint flags
    );

    [DllImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmFlush();

    [DllImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern BitmapHandle CreateDIBSection(
        nint device,
        ref BitmapHeader header,
        uint usage,
        out nint pixels,
        nint section,
        uint offset
    );

    [DllImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint item);

    /// <summary>BITMAPINFOHEADER. Without a compression and a palette nothing follows it.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        internal uint Size;
        internal int Width;
        internal int Height;
        internal ushort Planes;
        internal ushort BitsPerPixel;
        internal uint Compression;
        internal uint ImageSize;
        internal int HorizontalDensity;
        internal int VerticalDensity;
        internal uint UsedColors;
        internal uint ImportantColors;
    }

    /// <summary>A bitmap, which is deleted at the dispose.</summary>
    private sealed class BitmapHandle() : SafeHandleZeroOrMinusOneIsInvalid(ownsHandle: true)
    {
        protected override bool ReleaseHandle() => DeleteObject(handle);
    }
}

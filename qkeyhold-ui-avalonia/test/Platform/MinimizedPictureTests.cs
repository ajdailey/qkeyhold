using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.App.Command;
using QKeyhold.App.I18n;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui.Platform;
using QKeyhold.Ui.Tests.Databases;

namespace QKeyhold.Ui.Tests.Platform;

/// <summary>What a minimized window shows. Only Windows and macOS show the pictures themselves.</summary>
public sealed class MinimizedPictureTests : IDisposable
{
    private const uint _thumbnail = 0x0323;
    private const uint _livePreview = 0x0326;

    /// <summary>The next test starts as the program does on Linux.</summary>
    public void Dispose()
    {
        MinimizedPicture.IsOn = true;
        MinimizedPicture.Use(null, NullLogger.Instance);
    }

    /// <summary>Also through the key and the button of the system, which change the state of the window alone.</summary>
    [AvaloniaFact]
    public async Task A_shown_password_is_hidden_once_the_window_is_minimized()
    {
        using var fixture = new DatabaseFixture();
        await fixture.Open(MockContent.Personal());
        fixture.Entries.Choose(0);
        await fixture.Details("nas.example.com");
        fixture.Run(CommandId.ShowPassword);
        await fixture.Details(Messages.Get(UiText.ButtonHide));

        fixture.Window.WindowState = WindowState.Minimized;

        var parts = fixture.Tab.Panes.Details.Parts!;
        Assert.DoesNotContain(Messages.Get(UiText.ButtonHide), Texts(parts));
        // The command shows it again, so the controller knows that it was hidden.
        fixture.Window.WindowState = WindowState.Normal;
        fixture.Run(CommandId.ShowPassword);
        await fixture.Details(Messages.Get(UiText.ButtonHide));

        static IEnumerable<string?> Texts(Visual root) =>
            Avalonia
                .VisualTree.VisualExtensions.GetVisualDescendants(root)
                .OfType<Button>()
                .Select(button => button.Content as string);
    }

    /// <summary>In every tab: one that is not selected shows again after a change of the tab.</summary>
    [AvaloniaFact]
    public async Task A_typed_password_that_shows_is_hidden_too()
    {
        using var fixture = new DatabaseFixture();
        await fixture.Choose(fixture.Write("mock.kdbx", MockContent.Personal()));
        var box = fixture.Tab.Form.Password.Box;
        fixture.Type("mock");
        box.IsShown = true;

        fixture.Window.WindowState = WindowState.Minimized;

        Assert.False(box.IsShown);
        // What was typed stays.
        using var typed = box.Take();
        Assert.Equal(4, typed.Span.Length);
    }

    /// <summary>Every kind of window of the program. One that is new is found here by itself.</summary>
    [AvaloniaFact]
    public void Each_window_that_opens_gets_the_picture()
    {
        var kinds = typeof(MainWindow)
            .Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(Window)) && !type.IsAbstract)
            .ToList();
        Assert.Contains(typeof(TextWindow), kinds);
        Assert.Contains(typeof(AboutDialog), kinds);
        var picture = Use(new FakePicture());

        foreach (var kind in kinds)
        {
            // Each has a constructor for the designer.
            var window = (Window)Activator.CreateInstance(kind)!;
            window.Show();
            Assert.Same(window, picture.Windows[^1]);
            Assert.Contains(window, picture.On);
            (window as MainWindow)?.CloseNow();
            window.Close();
        }

        Assert.Equal(kinds.Count, picture.Windows.Count);
    }

    /// <summary>The system shows no picture of a dialog before it has this one.</summary>
    [AvaloniaFact]
    public void A_dialog_has_it_before_it_shows()
    {
        var picture = Use(new FakePicture());
        var owner = new Window();
        owner.Show();
        var dialog = new Window();

        _ = dialog.ShowDialog(owner);

        Assert.Equal([owner, dialog], picture.Windows);
        Assert.All(picture.WereActive, Assert.False);
        owner.Close();
    }

    /// <summary>A system can make its window late.</summary>
    [AvaloniaFact]
    public void A_window_that_refuses_it_is_asked_again_once_it_is_open()
    {
        var picture = Use(new FakePicture { Failures = 1 });
        var window = new Window();

        window.Show();

        Assert.Equal([window, window], picture.Windows);
        window.Close();
    }

    /// <summary>On without a word of the program; nothing in it turns it off.</summary>
    [AvaloniaFact]
    public void The_switch_counts_for_open_windows_and_new_ones()
    {
        Assert.True(MinimizedPicture.IsOn);
        var picture = Use(new FakePicture());
        var (open, later, closed) = (new Window(), new Window(), new Window());
        open.Show();
        closed.Show();
        closed.Close();

        MinimizedPicture.IsOn = false;
        later.Show();
        Assert.Equal([closed], picture.On);
        MinimizedPicture.IsOn = true;

        Assert.Equal(
            [open, closed, later],
            picture.On.OrderBy(each => picture.Windows.IndexOf(each))
        );
        open.Close();
        later.Close();
    }

    [AvaloniaFact]
    public void Each_system_has_its_class()
    {
        Assert.IsType<MacMinimizedPicture>(Create(new MacTraits()));
        Assert.IsType<WindowsMinimizedPicture>(Create(new WindowsTraits()));
        Assert.Null(Create(new LinuxTraits()));

        static IMinimizedPicture? Create(OsTraits os) =>
            MinimizedPicture.Create(os, QKeyholdApplication.OpenIcon, NullLogger.Instance);
    }

    /// <summary>The windows of this test belong to neither system, which is such a failure.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_failure_is_logged_once_and_the_windows_open(bool isMac)
    {
        var log = new ListLog();
        OsTraits os = isMac ? new MacTraits() : new WindowsTraits();
        MinimizedPicture.Use(MinimizedPicture.Create(os, QKeyholdApplication.OpenIcon, log), log);

        for (var i = 0; i < 2; i++)
        {
            var window = new Window();
            window.Show();
            Assert.True(window.IsVisible);
            window.Close();
        }

        Assert.Contains("minimized window", Assert.Single(log.Lines), StringComparison.Ordinal);
    }

    /// <summary>The program asks for the class of the running system.</summary>
    [AvaloniaFact]
    public void The_application_uses_the_class_of_its_system()
    {
        var log = new ListLog();
        using var keyboard = OsTraits.Current.SecureKeyboard.Start(_ => { });
        var application = new QKeyholdApplication(() => new Window(), keyboard, log)
        {
            Os = new WindowsTraits(),
        };
        application.Initialize();

        application.OnFrameworkInitializationCompleted();

        var window = new Window();
        window.Show();
        Assert.Single(log.Lines);
        window.Close();
    }

    [Theory]
    [InlineData(_thumbnail, (200 << 16) | 120, 200, 120)]
    [InlineData(_thumbnail, 0xFFFF_FFFF, 1024, 1024)]
    [InlineData(_thumbnail, (1 << 16) | 0xFFFF, 1, 1024)]
    [InlineData(_thumbnail, 120, null, null)]
    [InlineData(_thumbnail, 200 << 16, null, null)]
    [InlineData(_thumbnail, 0, null, null)]
    [InlineData(_livePreview, 0, 1200, 9000)]
    public void The_size_is_bounded(uint message, long detail, int? width, int? height)
    {
        var size = WindowsMinimizedPicture.SizeOf(
            message,
            unchecked((nint)detail),
            new PixelSize(1200, 9000)
        );

        Assert.Equal(
            (width, height is { } limit ? Math.Min(limit, 4096) : null),
            (size?.Width, size?.Height)
        );
    }

    [Fact]
    public void A_window_without_a_size_gets_no_preview() =>
        Assert.Null(WindowsMinimizedPicture.SizeOf(_livePreview, 0, default));

    /// <summary>Every pixel is opaque, and the icon is in the middle where it fits.</summary>
    [AvaloniaTheory]
    [InlineData(1, 1, false)]
    [InlineData(20, 400, false)]
    [InlineData(27, 27, true)]
    [InlineData(200, 120, true)]
    [InlineData(1201, 767, true)]
    public void The_picture_is_the_icon_on_a_plain_ground(int width, int height, bool hasIcon)
    {
        var picture = new PlainPicture(new PixelSize(width, height), QKeyholdApplication.OpenIcon);

        var rows = Enumerable.Range(0, height).Select(picture.Row).ToList();

        Assert.All(rows, row => Assert.Equal(width, row.Length));
        var pixels = rows.SelectMany(row => row).ToList();
        Assert.All(pixels, pixel => Assert.Equal(0xFF, (pixel >> 24) & 0xFF));
        var ground = pixels[0];
        Assert.Equal(hasIcon, pixels.Any(pixel => pixel != ground));
        // The edges show that it is not cut.
        Assert.All(rows[0].Concat(rows[^1]), pixel => Assert.Equal(ground, pixel));
        Assert.All(rows, row => Assert.Equal((ground, ground), (row[0], row[^1])));
    }

    [AvaloniaFact]
    public void Windows_makes_and_deletes_the_bitmaps()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has such bitmaps");
        Make();
        var before = GetGuiResources(GetCurrentProcess(), 0);

        for (var i = 0; i < 500; i++)
        {
            Make();
        }

        Assert.InRange(GetGuiResources(GetCurrentProcess(), 0), 0u, before + 50);

        static void Make()
        {
            using var bitmap = WindowsMinimizedPicture.CreateBitmap(
                new PixelSize(200, 120),
                QKeyholdApplication.OpenIcon
            );
            Assert.False(bitmap.IsInvalid);
        }
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetGuiResources(nint process, uint kind);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetCurrentProcess();

    private static FakePicture Use(FakePicture picture)
    {
        MinimizedPicture.Use(picture, NullLogger.Instance);
        return picture;
    }

    private sealed class FakePicture : IMinimizedPicture
    {
        internal List<Window> Windows { get; } = [];

        /// <summary>Those whose previews show the picture.</summary>
        internal HashSet<Window> On { get; } = [];

        internal List<bool> WereActive { get; } = [];

        internal int Failures { get; set; }

        public void Set(Window window, Action minimizes)
        {
            Windows.Add(window);
            WereActive.Add(window.IsActive);
            if (Failures-- > 0)
            {
                throw new InvalidOperationException("mock");
            }
            Switch(window, isOn: true);
        }

        public void Switch(Window window, bool isOn) =>
            _ = isOn ? On.Add(window) : On.Remove(window);
    }

    private sealed class ListLog : ILogger
    {
        internal List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Lines.Add(formatter(state, exception));
    }
}

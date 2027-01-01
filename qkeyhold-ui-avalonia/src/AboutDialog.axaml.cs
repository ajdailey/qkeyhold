using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using QKeyhold.App.About;
using QKeyhold.App.I18n;
using QKeyhold.Ui.Dialogs;

namespace QKeyhold.Ui;

/// <summary>Help, About: the program, its environment and its license notices.</summary>
public sealed partial class AboutDialog : Window
{
    /// <summary>Creates the dialog without content, for the designer.</summary>
    public AboutDialog() => InitializeComponent();

    /// <summary>Creates the dialog; the caller shows it.</summary>
    /// <param name="about">What it shows.</param>
    /// <param name="licenses">The text behind the Licenses button.</param>
    /// <param name="copy">Puts text on the clipboard.</param>
    /// <param name="open">Opens a page in the browser.</param>
    /// <param name="tasks">Runs the window of the licenses.</param>
    internal AboutDialog(
        AboutInfo about,
        string licenses,
        Action<string> copy,
        Action<Uri> open,
        UiTasks tasks
    )
        : this()
    {
        Title = Messages.Get(UiText.AboutTitle);
        NameText.Text = Messages.Format(UiText.DetailsVersion, about.Version);
        SummaryText.Text = Messages.Get(UiText.AboutSummary);
        ProjectLink.Content = AboutInfo.ProjectPage.ToString();
        // Not through NavigateUri: that opens the page without a word when it fails.
        ProjectLink.Click += (_, _) => open(AboutInfo.ProjectPage);
        CopyrightText.Text = Messages.Get(UiText.AboutCopyright);
        LicenseText.Text = Messages.Get(UiText.AboutLicense);
        DetailsText.Text = about.Details();
        LicensesButton.Content = Messages.Get(UiText.ButtonLicenses);
        LicensesButton.Click += (_, _) =>
            tasks.Start("dialog", () =>
                Modal.Open(
                    new TextWindow(
                        Messages.Get(UiText.LicensesTitle),
                        licenses,
                        atEnd: false,
                        copy
                    ),
                    this
                )
            );
        CopyButton.Content = Messages.Get(UiText.ButtonCopyDetails);
        CopyButton.Click += (_, _) => copy(about.Details());
        OkButton.Content = Messages.Get(UiText.ButtonOk);
        OkButton.Click += (_, _) => Close();
        ActualThemeVariantChanged += (_, _) => ShowLogo();
        ShowLogo();
    }

    private void ShowLogo()
    {
        var name = ActualThemeVariant == ThemeVariant.Dark ? "qkeyhold-256" : "qkeyhold-light-256";
        using var png = AssetLoader.Open(
            new Uri($"avares://QKeyhold.Ui.Avalonia/icons/{name}.png")
        );
        Logo.Source = new Bitmap(png);
    }
}

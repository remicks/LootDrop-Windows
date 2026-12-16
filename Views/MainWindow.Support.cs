using System;
using System.Diagnostics;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Threading;
using LootDrop.Services;

namespace LootDrop.Views;

public partial class MainWindow
{
    private void OpenSearchableHelp()
    {
        NavigateTo("help");
        Dispatcher.UIThread.Post(() => { if (currentSection == "help") HelpSearchBox.Focus(); }, DispatcherPriority.Loaded);
    }

    private void SearchHelp_Click(object? sender, RoutedEventArgs e) => OpenSearchableHelp();

    private void OpenHelpAbout_Click(object? sender, RoutedEventArgs e)
    {
        NavigateTo("settings");
        SelectSettingsCategory("about");
        SettingsCategoryTitle.Focus();
    }

    private void OpenSupportLink_Click(object? sender, RoutedEventArgs e)
    {
        const string project = "https://github.com/remicks/LootDrop-Windows";
        if (sender is not Button { Tag: string tag }) return;
        var url = tag switch { "notes" => project + "/releases", "source" => project, "issue" => project + "/issues", _ => null };
        if (url == null) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); SupportLinkStatus.Text = ""; }
        catch (Exception) { SupportLinkStatus.Text = "Could not open your browser. Visit " + url + "."; }
    }

    /// <summary>Gives a dialog the window's palette, font and light or dark variant, as the update confirmation does.</summary>
    private void ApplyDialogTheme(Window dialog)
    {
        dialog.RequestedThemeVariant = RequestedThemeVariant;
        dialog.FontFamily = FontFamily;
        if (Resources["AppBackgroundBrush"] is Avalonia.Media.IBrush background) dialog.Background = background;
        if (Resources["PrimaryTextBrush"] is Avalonia.Media.IBrush text) dialog.Foreground = text;
    }

    // Construct from a fixed allowlist, never by reading or parsing logs, paths, libraries or error messages.
    public static string RedactedDiagnostics(Version version, bool installed, bool portable, bool includeTester) =>
        $"LootDrop Windows {version.ToString(3)}\nCopy type: {CopyKind(installed, portable)}\nUpdate channel: " +
        (includeTester ? "Tester releases included" : "Stable releases only");

    private async void PreviewDiagnostics_Click(object? sender, RoutedEventArgs e)
    {
        var text = RedactedDiagnostics(UpdateService.CurrentVersion, IsInstalledCopy, _backgroundWork && AppPaths.IsPortable, includePrereleases);
        var close = new Button { Content = "Close", IsCancel = true };
        var copy = new Button { Content = "Copy diagnostics" };
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        Avalonia.Automation.AutomationProperties.SetLiveSetting(status, Avalonia.Automation.AutomationLiveSetting.Polite);
        var preview = new TextBox { Text = text, AcceptsReturn = true, IsReadOnly = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MinHeight = 100 };
        Avalonia.Automation.AutomationProperties.SetName(preview, "Redacted diagnostic summary");
        var dialog = new Window { Title = "Review diagnostics", Width = 550, Height = 330, MinWidth = 340, MinHeight = 270,
            Icon = Icon, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        ApplyDialogTheme(dialog);
        close.Click += (_, _) => dialog.Close();
        copy.Click += async (_, _) =>
        {
            try
            {
                if (TopLevel.GetTopLevel(dialog)?.Clipboard is not { } clipboard) { status.Text = "Clipboard unavailable. Select and copy the summary manually."; return; }
                await clipboard.SetTextAsync(text);
                status.Text = "Copied. Nothing was sent.";
            }
            catch (Exception) { status.Text = "Could not copy. Select and copy the summary manually."; }
        };
        dialog.Content = new ScrollViewer { Content = new StackPanel { Margin = new Thickness(18), Spacing = 12, Children =
        {
            new TextBlock { Text = "Only the app version, copy type and update channel are included. No collections, file paths or logs.", TextWrapping = Avalonia.Media.TextWrapping.Wrap },
            preview,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { close, copy } },
            status
        }}};
        await dialog.ShowDialog(this);
    }

    private async void ResetAppearance_Click(object? sender, RoutedEventArgs e)
    {
        var no = new Button { Content = "Cancel", IsDefault = true, IsCancel = true };
        var yes = new Button { Content = "Restore defaults" };
        // Sized to its text, so large fonts or Windows text scaling don't clip it.
        var dialog = new Window { Title = "Restore appearance defaults", Width = 470, SizeToContent = SizeToContent.Height, Icon = Icon,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        ApplyDialogTheme(dialog);
        no.Click += (_, _) => dialog.Close(false); yes.Click += (_, _) => dialog.Close(true);
        dialog.Content = new StackPanel { Margin = new Thickness(18), Spacing = 14, Children =
        {
            new TextBlock { Text = "Restore the default font, active theme, icon, background and display settings? Your saved themes, collection and startup settings stay as they are.", TextWrapping = Avalonia.Media.TextWrapping.Wrap },
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { no, yes } }
        }};
        if (await dialog.ShowDialog<bool>(this)) RestoreAppearanceDefaults();
    }

    private void RestoreAppearanceDefaults()
    {
        var defaults = new LibraryState();
        _updatingFont = updatingSettingsControls = true;
        try
        {
            _fontKey = defaults.AppFontKey;
            FontChoiceBox.SelectedItem = FontCatalog.Resolve(_fontKey);
            ApplyAppFont();
            preferredIcon = defaults.AppIconKey;
            AppIconBox.SelectedItem = AppIconCatalog.Choices.First(choice => choice.Key == preferredIcon);
            backgroundImagePath = "";
            WindowOpacitySlider.Value = defaults.WindowOpacityPercent;
            WallpaperDimSlider.Value = defaults.WallpaperDimPercent;
            LowGraphicsCheck.IsChecked = defaults.LowGraphicsMode;
            RendererBox.SelectedIndex = defaults.ForceSoftwareRendering ? 1 : 0;
            themeMode = defaults.ThemeMode;
            ApplyTheme(defaults.ThemeName, defaults.CustomAccentHex, save: false);
            ApplyBackgroundImage();
        }
        finally { _updatingFont = updatingSettingsControls = false; }
        AppearancePreferencesChanged(); // Applies and saves exactly the defaults picked above.
    }
}

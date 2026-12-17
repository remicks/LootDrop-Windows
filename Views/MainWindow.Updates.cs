using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LootDrop.Services;

namespace LootDrop.Views;
public partial class MainWindow
{
    private UpdateService _updateService = new();
    private UpdateRelease? _availableUpdate;
    private CancellationTokenSource? _updateWork;
    private bool completedReleaseCheck;
    private void InitializeUpdates()
    {
        RefreshReleaseDetails();
        IncludePrereleasesCheck.PropertyChanged += (_,e) =>
        {
            if(e.Property!=CheckBox.IsCheckedProperty) return;
            _updateWork?.Cancel(); ClearUpdateResult(); RefreshInstallAvailability();
            UpdateStatusText.Text = "Channel changed. Check for app updates to refresh.";
        };
        Closed += (_,_) => _updateWork?.Cancel();
    }
    private void ClearUpdateResult()
    {
        _availableUpdate=null;NavUpdateButton.IsVisible=false;UpdatePackages.ItemsSource=null;UpdateNotesText.Text="";DownloadUpdateButton.IsEnabled=false;ReleaseNotesButton.IsEnabled=false;InstallUpdateButton.IsEnabled=false;
        completedReleaseCheck = false;
        (Application.Current as App)?.SetUpdateMenu(null);
        RefreshReleaseDetails();
    }
    public static string CopyKind(bool installed, bool portable) => installed ? "Installed" : portable ? "Portable" : "Unpacked";

    private void RefreshReleaseDetails()
    {
        InstalledVersionText.Text = $"Current version: {UpdateService.CurrentVersionText} · {CopyKind(IsInstalledCopy, _backgroundWork && AppPaths.IsPortable)}";
        AboutVersionText.Text = InstalledVersionText.Text;
        AvailableVersionText.Text = "Available version: " + (_availableUpdate == null ? (completedReleaseCheck ? "none on this channel" : "not known") : _availableUpdate.Tag + (_availableUpdate.Prerelease ? " (tester prerelease)" : ""));
        ChannelStatusText.Text = "Channel: " + (IncludePrereleasesCheck.IsChecked == true ? "Tester releases included" : "Stable releases only");
        LastCheckedText.Text = "Last checked: " + (lastUpdateCheckUtc is { } checkedAt ? checkedAt.ToLocalTime().ToString("g") : "not yet");
    }

    public async Task CheckForUpdatesAsync()
    {
        if(_updateWork!=null) return;
        ClearUpdateResult();_updateWork=new CancellationTokenSource();var checkedOk=false;
        CheckUpdatesButton.IsEnabled=false;IncludePrereleasesCheck.IsEnabled=false;CancelUpdateButton.IsEnabled=true;
        UpdateStatusText.Text="Checking public releases on GitHub…";
        try
        {
            var release=await _updateService.CheckAsync(IncludePrereleasesCheck.IsChecked==true,_updateWork.Token);
            _updateWork.Token.ThrowIfCancellationRequested();
            checkedOk = completedReleaseCheck = true;
            if(release==null) { UpdateStatusText.Text = IncludePrereleasesCheck.IsChecked == true ? "No supported release found." : "No stable release found. Turn on Include tester prereleases to see test builds."; return; }
            _availableUpdate=release;ReleaseNotesButton.IsEnabled=true;UpdateNotesText.Text=release.Notes;
            if(!UpdateService.IsNewer(release,UpdateService.CurrentVersion))
            { UpdateStatusText.Text = "You’re up to date on this channel."; return; }
            if (release.ManualMigration)
            {
                UpdateStatusText.Text = $"Manual update required: LootDrop {release.Tag} has moved to Degenerate Apps.";
                return;
            }
            UpdateStatusText.Text = $"Update available: {release.Tag}{(release.Prerelease ? " (tester prerelease)" : "")}.";
            UpdatePackages.ItemsSource=release.Assets.Select(a=>a.Name).ToArray();UpdatePackages.SelectedIndex=release.Assets.Count>0?0:-1;
            DownloadUpdateButton.IsEnabled = release.Signed && release.Assets.Count > 0;
            if(release.Assets.Count==0) UpdateStatusText.Text+=" No supported package with a SHA256 digest is available; see the release page.";
        }
        catch(OperationCanceledException){ClearUpdateResult();UpdateStatusText.Text="Update check cancelled or timed out. Try again when connected.";}
        catch(Exception){ClearUpdateResult();UpdateStatusText.Text="Could not check updates. GitHub may be unavailable, rate-limited, or returned unsupported data. Try again later.";}
        finally{_updateWork.Dispose();_updateWork=null;CheckUpdatesButton.IsEnabled=true;IncludePrereleasesCheck.IsEnabled=true;CancelUpdateButton.IsEnabled=false;RefreshInstallAvailability();UpdateCheckFinished(checkedOk);}
    }
    private async void CheckUpdates_Click(object? sender,RoutedEventArgs e)=>await CheckForUpdatesAsync();
    private void CancelUpdate_Click(object? sender,RoutedEventArgs e)=>_updateWork?.Cancel();
    private async void DownloadUpdate_Click(object? sender,RoutedEventArgs e)
    {
        if (_updateWork == null && _availableUpdate is { ManualMigration: true } migration)
        {
            var package = UpdateService.ManualMigrationPackage(migration, IsInstalledCopy);
            if (package is null || !UpdateService.IsNewer(migration, UpdateService.CurrentVersion)) return;
            try
            {
                OpenUpdateAddress(package.Url);
                UpdateStatusText.Text = "Opened the official download in your browser. Nothing was run.";
            }
            catch (Exception)
            {
                UpdateStatusText.Text = "Could not open the download. Try Release notes.";
            }
            return;
        }
        if(_updateWork!=null || _availableUpdate is not { Signed: true } || !UpdateService.IsNewer(_availableUpdate,UpdateService.CurrentVersion) || UpdatePackages.SelectedItem is not string selected) return;
        var release=_availableUpdate;var asset=release.Assets.SingleOrDefault(a=>a.Name==selected);if(asset==null)return;
        _updateWork=new CancellationTokenSource();CheckUpdatesButton.IsEnabled=false;IncludePrereleasesCheck.IsEnabled=false;DownloadUpdateButton.IsEnabled=false;CancelUpdateButton.IsEnabled=true;
        try
        {
            var folders=await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions {Title="Save the update package — choose a local folder",AllowMultiple=false});
            if(folders.Count==0){UpdateStatusText.Text="Download cancelled. Nothing was installed.";return;}
            _updateWork.Token.ThrowIfCancellationRequested();
            var folder=folders[0].TryGetLocalPath() ?? throw new InvalidOperationException();
            var progress=new Progress<int>(p=> {if(_updateWork!=null)UpdateStatusText.Text=$"Downloading {asset.Name}: {p}% · Will verify SHA256 before saving.";});
            var path=await _updateService.DownloadAsync(release,asset,folder,_updateWork.Token,progress);
            UpdateStatusText.Text="Saved: " + path + "\nIts signed checksum and SHA-256 match the release. LootDrop has no Authenticode certificate, so Windows may say Unknown publisher. Close LootDrop before manually installing/updating; back up your library first. Nothing was launched.";
        }
        catch(OperationCanceledException){UpdateStatusText.Text="Download cancelled or timed out. The incomplete file was removed.";}
        catch(Exception){UpdateStatusText.Text="Download failed. Choose a writable local folder without an existing copy; check your connection and try again. Integrity failures are never installed.";}
        finally{_updateWork.Dispose();_updateWork=null;CheckUpdatesButton.IsEnabled=true;IncludePrereleasesCheck.IsEnabled=true;CancelUpdateButton.IsEnabled=false;RefreshInstallAvailability();}
    }
    internal Action<string>? OpenUpdateAddressOverride { get; set; }
    private void OpenUpdateAddress(string url)
    {
        if (OpenUpdateAddressOverride is { } open) open(url);
        else Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    }

    private void UpdateReleaseNotes_Click(object? sender,RoutedEventArgs e)
    {
        if(_availableUpdate==null)return;
        // Reconstruct the fixed repository address rather than launching arbitrary metadata.
        var url=UpdateService.OfficialReleasePage(_availableUpdate);
        try{OpenUpdateAddress(url);}catch(Exception){UpdateStatusText.Text="Could not open the release page. Visit github.com/remicks/LootDrop-Windows/releases manually.";}
    }
}

using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PlayerPlus.Core;
using PlayerPlus.Core.Diagnostics;
using PlayerPlus.Core.Updates;

namespace PlayerPlus.App.Views;

public partial class AboutWindow : Window
{
    private static readonly string LicensesFolder = Path.Combine(AppContext.BaseDirectory, "Licenses");
    private string? downloadUrl;
    private bool checking;

    internal AboutWindow()
    {
        InitializeComponent();
        VersionText.Text = AppInfo.Commit is { Length: >= 7 } commit ? $"Version {AppInfo.Version} ({commit[..7]})" : $"Version {AppInfo.Version}";
        Libraries.ItemsSource = ThirdParty.Libraries;
        LogPath.Text = ErrorLog.File;
        LogPath.ToolTip = ErrorLog.File;
        if (!File.Exists(ErrorLog.File))
        {
            BtnErrorLog.Content = "No errors logged";
            BtnErrorLog.IsEnabled = false;
        }

        BtnSource.Click += (_, _) => Open(AppInfo.RepositoryUrl);
        BtnLicense.Click += (_, _) => Open(Path.Combine(LicensesFolder, "Player+-GPLv3.txt"));
        BtnLicenses.Click += (_, _) => Open(LicensesFolder);
        BtnErrorLog.Click += (_, _) => FileActions.ShowInFolder([ErrorLog.File]);
        CheckUpdates.Click += async (_, _) => await OnCheck();
        BtnClose.Click += (_, _) => Close();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            Close();
            e.Handled = true;
        };
    }

    private void OnLibraryClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string url }) Open(url);
    }

    private async Task OnCheck()
    {
        if (downloadUrl != null)
        {
            Open(downloadUrl);
            return;
        }
        if (checking) return;
        checking = true;
        UpdateAction.Text = "";
        UpdateText.Text = "Checking…";
        var result = await Fetch();
        checking = false;
        UpdateAction.Text = "Check again";
        UpdateText.Text = result.State switch
        {
            UpdateState.UpToDate => $"You have the latest version ({AppInfo.Version}).",
            UpdateState.Available => $"Version {result.Latest} is out, you have {AppInfo.Version}.",
            UpdateState.NoReleases => "No releases on GitHub yet.",
            _ => "Couldn't reach GitHub. Check the connection and try again.",
        };
        if (result.State != UpdateState.Available) return;
        downloadUrl = result.Url;
        UpdateAction.Text = "Download";
    }

    private static async Task<UpdateResult> Fetch()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            // GitHub refuses requests without one
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"PlayerPlus/{AppInfo.Version}");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.GetAsync(UpdateCheck.LatestReleaseApi);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return new UpdateResult(UpdateState.NoReleases);
            if (!response.IsSuccessStatusCode) return new UpdateResult(UpdateState.Failed);
            return UpdateCheck.Read(await response.Content.ReadAsStringAsync(), AppInfo.Version);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            return new UpdateResult(UpdateState.Failed);
        }
    }

    private static void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
        }
    }
}

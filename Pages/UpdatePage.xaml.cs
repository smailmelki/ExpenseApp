using System.Globalization;
using System.Net;
using System.Text.Json;
using ExpenseApp.Classes;
using ExpenseApp.Resources.languag;

namespace ExpenseApp.Pages;

public partial class UpdatePage : ContentPage
{
    private const string LastCheckedPrefKey = "expenseapp_last_update_check_utc";

    private readonly bool _isArabic;
    private UpdateCheckResult? _latestResult;
    private string? _downloadedApkPath;
    private string _releaseUrl = UpdateCheckerLogic.DefaultReleasesPageUrl;
    private CancellationTokenSource? _operationCts;
    private bool _isDownloading;

    public UpdatePage()
    {
        InitializeComponent();
        _isArabic = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ar", StringComparison.OrdinalIgnoreCase);
        FlowDirection = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft
            ? FlowDirection.RightToLeft
            : FlowDirection.LeftToRight;

        lblInstalledVersion.Text = string.Format(
            AppResource.lblInstalledVersion,
            AppInfo.Current.VersionString,
            AppInfo.Current.BuildString);

        RefreshLastCheckedLabel();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        CancelActiveOperation();
    }

    private async void btnCheckUpdate_Clicked(object sender, EventArgs e)
    {
        if (_isDownloading)
            return;

        CancelActiveOperation();
        _operationCts = new CancellationTokenSource();

        SetCheckingState(true);
        try
        {
            int.TryParse(AppInfo.Current.BuildString, out int currentBuild);
            var result = await UpdateCheckerLogic.CheckAsync(
                currentVersion: AppInfo.Current.VersionString,
                currentVersionCode: currentBuild > 0 ? currentBuild : null,
                appKey: UpdateCheckerLogic.ExpenseAppKey,
                cancellationToken: _operationCts.Token);

            _latestResult = result;
            _releaseUrl = result.ReleaseUrl;
            _downloadedApkPath = null;

            SaveLastCheckedTimestamp();

            switch (result.Status)
            {
                case UpdateCheckStatus.UpdateAvailable:
                    lblStatus.Text = string.Format(AppResource.msgUpdateAvailable, result.LatestVersion);
                    SetBadge(AppResource.lblUpdateAvailableBadge, "#E3F2FD", "#1565C0", "#1A334D", "#90CAF9");
                    PopulateReleaseDetails(result);

                    if (AppUpdateInstaller.SupportsInAppInstall && !string.IsNullOrWhiteSpace(result.ApkDownloadUrl))
                    {
                        btnPrimaryAction.Text = AppResource.btnDownloadAndInstall;
                        btnPrimaryAction.IsVisible = true;
                        btnOpenReleasePage.Text = AppResource.btnOpenReleasePage;
                        btnOpenReleasePage.IsVisible = true;
                    }
                    else
                    {
                        btnPrimaryAction.Text = string.IsNullOrWhiteSpace(result.ApkDownloadUrl)
                            ? AppResource.btnOpenReleasePage
                            : AppResource.btnDownloadInBrowser;
                        btnPrimaryAction.IsVisible = true;
                        btnOpenReleasePage.IsVisible = !string.IsNullOrWhiteSpace(result.ApkDownloadUrl);
                    }
                    break;

                case UpdateCheckStatus.UpToDate:
                    lblStatus.Text = string.Format(AppResource.msgUpdateUpToDate, AppInfo.Current.VersionString);
                    SetBadge(AppResource.lblUpdateUpToDateBadge, "#E8F5E9", "#2E7D32", "#1B3A20", "#A5D6A7");
                    cardReleaseDetails.IsVisible = false;
                    btnPrimaryAction.IsVisible = false;
                    btnOpenReleasePage.IsVisible = false;
                    break;

                case UpdateCheckStatus.ManifestNotFound:
                    lblStatus.Text = AppResource.msgUpdateManifestNotFound;
                    ShowNoReleasesState();
                    break;

                case UpdateCheckStatus.AppNotFound:
                    lblStatus.Text = AppResource.msgUpdateAppNotFound;
                    ShowNoReleasesState();
                    break;

                default:
                    lblStatus.Text = AppResource.msgUpdateInvalidVersion;
                    ShowNoReleasesState();
                    break;
            }
        }
        catch (OperationCanceledException) when (_operationCts?.IsCancellationRequested == true)
        {
            SetBadge(AppResource.lblUpdateCancelledBadge, "#F5F5F5", "#616161", "#333333", "#BDBDBD");
            lblStatus.Text = AppResource.msgUpdateCancelled;
        }
        catch (TaskCanceledException)
        {
            SetBadge(AppResource.lblUpdateErrorBadge, "#FCE8E6", "#B3261E", "#4A2020", "#F2B8B5");
            lblStatus.Text = AppResource.msgUpdateTimeout;
        }
        catch (OperationCanceledException)
        {
            SetBadge(AppResource.lblUpdateCancelledBadge, "#F5F5F5", "#616161", "#333333", "#BDBDBD");
            lblStatus.Text = AppResource.msgUpdateCancelled;
        }
        catch (JsonException)
        {
            SetBadge(AppResource.lblUpdateErrorBadge, "#FCE8E6", "#B3261E", "#4A2020", "#F2B8B5");
            lblStatus.Text = AppResource.msgUpdateInvalidJson;
            btnOpenReleasePage.Text = AppResource.btnOpenReleasePage;
            btnOpenReleasePage.IsVisible = true;
        }
        catch (HttpRequestException ex)
        {
            SetBadge(AppResource.lblUpdateErrorBadge, "#FCE8E6", "#B3261E", "#4A2020", "#F2B8B5");
            lblStatus.Text = ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
                ? AppResource.msgUpdateRateLimited
                : AppResource.msgUpdateNetworkError;
            btnOpenReleasePage.Text = AppResource.btnOpenReleasePage;
            btnOpenReleasePage.IsVisible = true;
        }
        catch
        {
            SetBadge(AppResource.lblUpdateErrorBadge, "#FCE8E6", "#B3261E", "#4A2020", "#F2B8B5");
            lblStatus.Text = AppResource.msgUpdateUnexpectedError;
        }
        finally
        {
            SetCheckingState(false);
        }
    }

    private async void btnPrimaryAction_Clicked(object sender, EventArgs e)
    {
        if (_latestResult is null)
            return;

        if (!AppUpdateInstaller.SupportsInAppInstall || string.IsNullOrWhiteSpace(_latestResult.ApkDownloadUrl))
        {
            string targetUrl = UpdateCheckerLogic.IsSafeHttpsUrl(_latestResult.ApkDownloadUrl)
                ? _latestResult.ApkDownloadUrl!
                : _releaseUrl;
            await Launcher.OpenAsync(targetUrl);
            return;
        }

        if (!string.IsNullOrWhiteSpace(_downloadedApkPath) && File.Exists(_downloadedApkPath))
        {
            if (await UpdateCheckerLogic.VerifyFileSha256Async(_downloadedApkPath, _latestResult.ApkSha256))
            {
                await LaunchApkInstallAsync(_downloadedApkPath);
                return;
            }

            _downloadedApkPath = null;
            SetBadge(AppResource.lblUpdateErrorBadge, "#FCE8E6", "#B3261E", "#4A2020", "#F2B8B5");
            lblStatus.Text = AppResource.msgUpdateVerificationFailed;
            btnPrimaryAction.Text = AppResource.btnRetryUpdate;
            return;
        }

        await DownloadAndInstallApkAsync(_latestResult);
    }

    private async Task DownloadAndInstallApkAsync(UpdateCheckResult release)
    {
        if (string.IsNullOrWhiteSpace(release.ApkDownloadUrl))
            return;

        if (string.IsNullOrWhiteSpace(UpdateCheckerLogic.NormalizeSha256(release.ApkSha256)))
        {
            SetBadge(AppResource.lblUpdateErrorBadge, "#FCE8E6", "#B3261E", "#4A2020", "#F2B8B5");
            lblStatus.Text = AppResource.msgUpdateMissingChecksum;
            return;
        }

        CancelActiveOperation();
        _operationCts = new CancellationTokenSource();
        _isDownloading = true;

        btnCheckUpdate.IsEnabled = false;
        btnPrimaryAction.IsVisible = false;
        panelDownloadProgress.IsVisible = true;
        pbDownload.Progress = 0;
        lblDownloadPercent.Text = "0%";
        lblDownloadProgress.Text = AppResource.msgUpdatePreparingDownload;
        SetBadge(AppResource.lblUpdateDownloadingBadge, "#E3F2FD", "#1565C0", "#1A334D", "#90CAF9");

        var progress = new Progress<UpdateDownloadProgress>(p =>
        {
            if (p.Fraction is double fraction)
            {
                pbDownload.Progress = fraction;
                lblDownloadPercent.Text = $"{(int)(fraction * 100)}%";
                lblDownloadProgress.Text =
                    $"{UpdateCheckerLogic.FormatBytes(p.BytesReceived, _isArabic)} / {UpdateCheckerLogic.FormatBytes(p.TotalBytes!.Value, _isArabic)}";
            }
            else
            {
                lblDownloadPercent.Text = "...";
                lblDownloadProgress.Text = string.Format(
                    AppResource.msgUpdateDownloadedBytes,
                    UpdateCheckerLogic.FormatBytes(p.BytesReceived, _isArabic));
            }
        });

        try
        {
            _downloadedApkPath = await UpdateCheckerLogic.DownloadApkAsync(
                downloadUrl: release.ApkDownloadUrl,
                destinationDirectory: AppUpdateInstaller.UpdatesCacheDirectory,
                fileName: release.ApkFileName,
                expectedSizeBytes: release.ApkSizeBytes,
                expectedSha256: release.ApkSha256,
                currentVersion: AppInfo.Current.VersionString,
                progress: progress,
                cancellationToken: _operationCts.Token);

            panelDownloadProgress.IsVisible = false;
            SetBadge(AppResource.lblUpdateReadyBadge, "#E8F5E9", "#2E7D32", "#1B3A20", "#A5D6A7");
            lblStatus.Text = AppResource.msgUpdateDownloadComplete;

            btnPrimaryAction.Text = AppResource.btnInstallNow;
            btnPrimaryAction.IsVisible = true;

            await LaunchApkInstallAsync(_downloadedApkPath);
        }
        catch (OperationCanceledException)
        {
            panelDownloadProgress.IsVisible = false;
            SetBadge(AppResource.lblUpdateCancelledBadge, "#FFF8E1", "#8D6E00", "#3B3010", "#FFE082");
            lblStatus.Text = AppResource.msgUpdateCancelled;
            btnPrimaryAction.Text = AppResource.btnRetryUpdate;
            btnPrimaryAction.IsVisible = true;
        }
        catch (InvalidDataException)
        {
            panelDownloadProgress.IsVisible = false;
            SetBadge(AppResource.lblUpdateErrorBadge, "#FCE8E6", "#B3261E", "#4A2020", "#F2B8B5");
            lblStatus.Text = AppResource.msgUpdateVerificationFailed;
            btnPrimaryAction.Text = AppResource.btnRetryUpdate;
            btnPrimaryAction.IsVisible = true;
        }
        catch
        {
            panelDownloadProgress.IsVisible = false;
            SetBadge(AppResource.lblUpdateErrorBadge, "#FCE8E6", "#B3261E", "#4A2020", "#F2B8B5");
            lblStatus.Text = AppResource.msgUpdateDownloadFailed;
            btnPrimaryAction.Text = AppResource.btnRetryUpdate;
            btnPrimaryAction.IsVisible = true;
        }
        finally
        {
            _isDownloading = false;
            btnCheckUpdate.IsEnabled = true;
        }
    }

    private async Task LaunchApkInstallAsync(string apkPath)
    {
        var result = AppUpdateInstaller.TryInstallApk(apkPath);
        switch (result.Status)
        {
            case InstallLaunchStatus.Launched:
                lblStatus.Text = AppResource.msgUpdateInstallerLaunched;
                break;

            case InstallLaunchStatus.RequiresInstallPermission:
                bool openSettings = await DisplayAlertAsync(
                    AppResource.msgUpdateInstallPermissionTitle,
                    AppResource.msgUpdateInstallPermissionBody,
                    AppResource.btnOpenSettings,
                    AppResource.btnLater);

                if (openSettings)
                {
                    AppUpdateInstaller.OpenUnknownAppSourcesSettings();
                    lblStatus.Text = AppResource.msgUpdateReturnAfterPermission;
                }
                break;

            default:
                lblStatus.Text = result.ErrorMessage ?? AppResource.msgUpdateInstallFailed;
                break;
        }
    }

    private void btnCancelDownload_Clicked(object sender, EventArgs e)
    {
        CancelActiveOperation();
    }

    private async void btnOpenReleasePage_Clicked(object sender, EventArgs e)
    {
        string url = UpdateCheckerLogic.IsSafeHttpsUrl(_releaseUrl)
            ? _releaseUrl
            : UpdateCheckerLogic.DefaultReleasesPageUrl;
        await Launcher.OpenAsync(url);
    }

    private void ShowNoReleasesState()
    {
        SetBadge(AppResource.lblUpdateNoReleasesBadge, "#FFF8E1", "#8D6E00", "#3B3010", "#FFE082");
        cardReleaseDetails.IsVisible = false;
        btnPrimaryAction.IsVisible = false;
        btnOpenReleasePage.Text = AppResource.btnOpenReleasePage;
        btnOpenReleasePage.IsVisible = true;
    }

    private void PopulateReleaseDetails(UpdateCheckResult result)
    {
        lblReleaseTitle.Text = string.IsNullOrWhiteSpace(result.ReleaseName)
            ? $"v{result.LatestVersion}"
            : result.ReleaseName;

        var metaParts = new List<string>
        {
            string.Format(AppResource.lblUpdateTagMeta, result.LatestVersion)
        };

        if (result.ApkSizeBytes is > 0)
        {
            metaParts.Add(string.Format(
                AppResource.lblUpdateSizeMeta,
                UpdateCheckerLogic.FormatBytes(result.ApkSizeBytes.Value, _isArabic)));
        }

        if (result.PublishedAt is DateTimeOffset published)
        {
            metaParts.Add(string.Format(
                AppResource.lblUpdateDateMeta,
                $"{published.ToLocalTime():yyyy-MM-dd}"));
        }

        lblReleaseMeta.Text = string.Join("  •  ", metaParts);
        lblReleaseNotes.Text = string.IsNullOrWhiteSpace(result.ReleaseNotes)
            ? AppResource.lblUpdateDefaultNotes
            : result.ReleaseNotes;

        cardReleaseDetails.IsVisible = true;
    }

    private void SetCheckingState(bool isChecking)
    {
        btnCheckUpdate.IsEnabled = !isChecking;
        panelChecking.IsVisible = isChecking;
        actChecking.IsRunning = isChecking;

        if (isChecking)
        {
            btnPrimaryAction.IsVisible = false;
            btnOpenReleasePage.IsVisible = false;
            cardReleaseDetails.IsVisible = false;
            panelDownloadProgress.IsVisible = false;
            lblStatus.Text = AppResource.msgUpdateChecking;
            SetBadge(AppResource.lblUpdateCheckingBadge, "#E3F2FD", "#1565C0", "#1A334D", "#90CAF9");
        }
    }

    private void SetBadge(string text, string lightBg, string lightFg, string darkBg, string darkFg)
    {
        lblStatusBadge.Text = text;
        bool isDark = Application.Current?.UserAppTheme switch
        {
            AppTheme.Dark => true,
            AppTheme.Light => false,
            _ => Application.Current?.RequestedTheme == AppTheme.Dark
        };
        badgeStatus.BackgroundColor = Color.FromArgb(isDark ? darkBg : lightBg);
        lblStatusBadge.TextColor = Color.FromArgb(isDark ? darkFg : lightFg);
    }

    private void SaveLastCheckedTimestamp()
    {
        Preferences.Default.Set(LastCheckedPrefKey, DateTime.UtcNow.ToString("O"));
        RefreshLastCheckedLabel();
    }

    private void RefreshLastCheckedLabel()
    {
        string raw = Preferences.Default.Get(LastCheckedPrefKey, string.Empty);
        if (DateTime.TryParse(raw, null, DateTimeStyles.RoundtripKind, out var utc))
        {
            var local = utc.ToLocalTime();
            lblLastChecked.Text = string.Format(AppResource.lblUpdateLastChecked, $"{local:yyyy-MM-dd HH:mm}");
        }
        else
        {
            lblLastChecked.Text = AppResource.lblUpdateNeverChecked;
        }
    }

    private void CancelActiveOperation()
    {
        if (_operationCts is null)
            return;

        try
        {
            _operationCts.Cancel();
        }
        catch
        {
            // Ignore already-disposed CTS
        }
        finally
        {
            _operationCts.Dispose();
            _operationCts = null;
        }
    }
}

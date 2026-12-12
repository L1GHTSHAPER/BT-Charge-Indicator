using BTChargeIndicator.Localization;
using BTChargeIndicator.Services;

namespace BTChargeIndicator.UI;

internal sealed partial class TrayApplicationContext
{
    private void CancelPendingUpdate()
    {
        _pendingUpdate?.Dispose();
        _pendingUpdate = null;
        ReplaceContextMenu();
    }

    private async Task CheckForUpdatesIfNeededAsync()
    {
        if (!_settings.CheckForUpdatesAutomatically ||
            _settings.LastUpdateCheckUtc is DateTimeOffset lastCheck &&
            DateTimeOffset.UtcNow - lastCheck < TimeSpan.FromHours(24)) return;
        await CheckForUpdatesAsync(showResult: false);
    }

    private async Task CheckForUpdatesAsync(bool showResult)
    {
        if (_isCheckingUpdates || _pendingUpdate is not null || _isExiting) return;
        _isCheckingUpdates = true;
        ReplaceContextMenu();
        var token = _updateCancellation.Token;
        var downloading = false;
        try
        {
            var release = await _updateService.GetLatestReleaseAsync(token);
            if (_isExiting || (!showResult && !_settings.CheckForUpdatesAutomatically)) return;
            _settings.LastUpdateCheckUtc = DateTimeOffset.UtcNow;
            SaveSettings();
            if (release is null || !UpdateService.IsNewerThanCurrent(release))
            {
                _availableRelease = null;
                if (showResult)
                    MessageBox.Show(AppText.Get("UpToDate"), AppText.Get("UpdateTitle"),
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _availableRelease = release;
            var portable = release.Asset is not null && PendingUpdate.CanInstall;
            if (showResult)
            {
                var answer = MessageBox.Show(AppText.Format(portable ? "InstallPrompt" : "UpdatePrompt", release.Tag),
                    AppText.Get("UpdateTitle"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (_isExiting || answer != DialogResult.Yes) return;
                if (!portable) { OpenUrl(release.Url); return; }
            }

            if (portable && (showResult || _settings.InstallUpdatesAutomatically))
            {
                downloading = true;
                var staged = await _updateService.DownloadAsync(release, token);
                if (_isExiting || (!showResult && !_settings.InstallUpdatesAutomatically))
                {
                    staged.Dispose();
                    return;
                }
                _pendingUpdate = staged;
            }

            var title = AppText.Get("UpdateAvailableTitle");
            var body = AppText.Format(_pendingUpdate is null ? "UpdateAvailableBody" : "InstallReady", release.Tag);
            if (!DesktopNotificationService.TryShow(title, body, AppText.Get("OpenPage"), release.Url))
                _notifyIcon.ShowBalloonTip(5000, title, body, ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            if (_isExiting) return;
            AppLogger.Error("Update request failed.", ex);
            if (downloading)
            {
                _notifyIcon.ShowBalloonTip(5000, AppText.Get("UpdateTitle"), AppText.Get("InstallFailed"), ToolTipIcon.Warning);
                if (showResult && _availableRelease is not null) OpenUrl(_availableRelease.Url);
            }
            else if (showResult)
                MessageBox.Show(AppText.Format("UpdateCheckError", ex.Message), AppText.Get("UpdateTitle"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _isCheckingUpdates = false;
            if (!_isExiting) ReplaceContextMenu();
        }
    }
}

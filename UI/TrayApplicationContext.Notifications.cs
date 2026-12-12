using BTChargeIndicator.Localization;
using BTChargeIndicator.Models;
using BTChargeIndicator.Services;

namespace BTChargeIndicator.UI;

internal sealed partial class TrayApplicationContext
{
    private void ShowBatteryNotifications()
    {
        ShowLowBatteryNotificationIfNeeded();
        if (!_settings.FullChargeNotifications || _connectionNotifications.IsBusy || QuietMode) return;

        var messages = new List<string>();
        foreach (var device in GetVisibleDevices())
        {
            var parts = _fullCharge.Take(GetDeviceKey(device));
            if (parts == ChargedPart.None || !IsCurrent(device) || device.IsConnected != true) continue;
            var labels = new List<string>();
            if (parts.HasFlag(ChargedPart.Left)) labels.Add(AppText.Get("LeftBud"));
            if (parts.HasFlag(ChargedPart.Right)) labels.Add(AppText.Get("RightBud"));
            if (parts.HasFlag(ChargedPart.Case)) labels.Add(AppText.Get("BatteryCase"));
            var suffix = labels.Count > 0 ? " · " + string.Join(", ", labels) : "";
            messages.Add($"{GetDisplayName(device)}{suffix} · 100%");
        }
        if (messages.Count == 0) return;
        var title = AppText.Get("FullChargeTitle");
        var details = string.Join(Environment.NewLine, messages);
        if (!DesktopNotificationService.TryShow(title, details, AppText.Get("OpenBluetooth"),
                "ms-settings:bluetooth", silent: !_settings.BatterySound))
            _notifyIcon.ShowBalloonTip(5000, title, details, ToolTipIcon.Info);
    }

    private void ConnectionNotifications_Idle(object? sender, EventArgs e)
    {
        if (!_isExiting) ShowBatteryNotifications();
    }

    private void ShowLowBatteryNotificationIfNeeded()
    {
        var currentlyLow = _devices
            .Where(device => device is { IsConnected: true, BatteryPercent: not null } &&
                             GetDevicePreferences(device).ShouldWarn(device.BatteryPercent, IsCurrent(device), _settings.LowBatteryThreshold))
            .ToArray();

        var recoveredIds = _lowBatteryNotifications
            .Where(id => currentlyLow.All(device => !string.Equals(device.Id, id, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        foreach (var id in recoveredIds)
        {
            _lowBatteryNotifications.Remove(id);
        }

        // Re-evaluate after the final connection card closes. Do not mark devices
        // as notified while waiting: they may disconnect, recover, or be muted.
        if (!_settings.LowBatteryNotifications || _connectionNotifications.IsBusy || QuietMode)
        {
            return;
        }

        var newLowDevices = currentlyLow
            .Where(device => _lowBatteryNotifications.Add(device.Id))
            .ToArray();
        if (newLowDevices.Length == 0)
        {
            return;
        }

        var details = string.Join(", ", newLowDevices.Select(FormatLowBatteryDevice));
        if (!DesktopNotificationService.TryShow(
                AppText.Get("LowBatteryTitle"),
                details,
                AppText.Get("OpenBluetooth"),
                "ms-settings:bluetooth",
                allowSnooze: true, silent: !_settings.BatterySound))
        {
            _notifyIcon.ShowBalloonTip(
                5000,
                AppText.Get("LowBatteryTitle"),
                details,
                ToolTipIcon.Warning);
        }
    }

    private string FormatLowBatteryDevice(BluetoothBatteryDevice device)
    {
        if (device.Components is null)
        {
            return $"{GetDisplayName(device)}: {device.BatteryPercent}%";
        }

        var lowComponents = new[]
            {
                (Name: AppText.Get("LeftShort"), Percentage: device.Components.LeftPercent),
                (Name: AppText.Get("RightShort"), Percentage: device.Components.RightPercent),
                (Name: AppText.Get("CaseShort"), Percentage: device.Components.CasePercent)
            }
            .Where(component => component.Percentage.HasValue &&
                                component.Percentage <= GetDevicePreferences(device).EffectiveThreshold(_settings.LowBatteryThreshold))
            .Select(component => $"{component.Name} {component.Percentage}%")
            .ToArray();

        return lowComponents.Length == 0
            ? $"{GetDisplayName(device)}: {device.BatteryPercent}%"
            : $"{GetDisplayName(device)}: {string.Join(" · ", lowComponents)}";
    }
}

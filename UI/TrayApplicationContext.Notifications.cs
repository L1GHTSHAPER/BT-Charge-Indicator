using BTChargeIndicator.Localization;
using BTChargeIndicator.Models;
using BTChargeIndicator.Services;
using BTChargeIndicator.Settings;

namespace BTChargeIndicator.UI;

internal sealed partial class TrayApplicationContext
{
    private void ShowBatteryNotifications()
    {
        ShowLowBatteryNotificationIfNeeded();
        var muted = _connectionNotifications.IsBusy || QuietMode;
        if (!_settings.FullChargeNotifications && !_settings.RuntimeWarning && !_settings.BalanceWarning) return;
        var notices = new List<(string Title, string Body, AlertTone Tone)>();
        foreach (var device in GetVisibleDevices())
        {
            var key = GetDeviceKey(device);
            var current = IsCurrent(device);
            var pref = GetDevicePreferences(device);
            var tone = pref.EffectiveTone(_settings.BatterySound);
            var remaining = current && _settings.RuntimeWarning ? _log.Estimate(key, DateTimeOffset.UtcNow) : null;
            var reasons = _smart.Evaluate(key, device, remaining, _settings, current, muted || !pref.LowBatteryNotifications);
            if (reasons != AlertReason.None)
            {
                var text = new List<string>();
                if (reasons.HasFlag(AlertReason.Runtime))
                    text.Add(AppText.Format("RuntimeMessage", (int)Math.Ceiling(remaining!.Value.TotalMinutes)));
                if (reasons.HasFlag(AlertReason.Imbalance) && device.Components is { } pair)
                    text.Add(AppText.Format("BalanceMessage", pair.LeftPercent, pair.RightPercent));
                notices.Add(("SmartTitle", $"{GetDisplayName(device)} · {string.Join(" · ", text)}", tone));
            }
            if (muted || !_settings.FullChargeNotifications) continue;
            var parts = _fullCharge.Take(key);
            if (parts == ChargedPart.None || !current || device.IsConnected != true) continue;
            var labels = new List<string>();
            if (parts.HasFlag(ChargedPart.Left)) labels.Add(AppText.Get("LeftBud"));
            if (parts.HasFlag(ChargedPart.Right)) labels.Add(AppText.Get("RightBud"));
            if (parts.HasFlag(ChargedPart.Case)) labels.Add(AppText.Get("BatteryCase"));
            var suffix = labels.Count > 0 ? " · " + string.Join(", ", labels) : "";
            notices.Add(("FullChargeTitle", $"{GetDisplayName(device)}{suffix} · 100%", tone));
        }
        foreach (var group in notices.GroupBy(n => (n.Title, n.Tone)))
            ShowAlert(group.Key.Title, string.Join(Environment.NewLine, group.Select(n => n.Body)), group.Key.Tone);
    }

    private void ShowAlert(string titleKey, string body, AlertTone tone, bool snooze = false)
    {
        var title = AppText.Get(titleKey);
        if (!DesktopNotificationService.TryShow(title, body, AppText.Get("OpenBluetooth"),
            "ms-settings:bluetooth", allowSnooze: snooze, tone: tone))
            _notifyIcon.ShowBalloonTip(5000, title, body, snooze ? ToolTipIcon.Warning : ToolTipIcon.Info);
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

        foreach (var group in newLowDevices.GroupBy(d => GetDevicePreferences(d).EffectiveTone(_settings.BatterySound)))
            ShowAlert("LowBatteryTitle", string.Join(", ", group.Select(FormatLowBatteryDevice)), group.Key, true);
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

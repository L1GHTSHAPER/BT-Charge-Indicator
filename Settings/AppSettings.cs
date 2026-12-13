using BTChargeIndicator.Models;

namespace BTChargeIndicator.Settings;

internal sealed class AppSettings
{
    public AppLanguage Language { get; set; } = AppLanguage.Auto;

    public bool SeparateTrayIcons { get; set; }
    public List<string> TrayDeviceKeys { get; set; } = [];

    public string? SelectedTrayDevice { get; set; }

    public int RefreshIntervalSeconds { get; set; } = 60;

    public int LowBatteryThreshold { get; set; } = 20;

    public bool LowBatteryNotifications { get; set; } = true;

    public bool RuntimeWarning { get; set; }
    public bool BalanceWarning { get; set; }
    public bool QuietHours { get; set; }
    public int QuietFrom { get; set; } = 22;
    public int QuietTo { get; set; } = 8;

    public bool IsQuietAt(DateTime local) => QuietHours &&
        (QuietFrom < QuietTo ? local.Hour >= QuietFrom && local.Hour < QuietTo
            : local.Hour >= QuietFrom || local.Hour < QuietTo);

    public bool FullChargeNotifications { get; set; }

    public bool ConnectionNotifications { get; set; } = true;

    public TrayIconStyle IconStyle { get; set; } = TrayIconStyle.Percentage;

    public TrayPalette Palette { get; set; } = TrayPalette.Default;

    public bool IncludeCaseInTray { get; set; } = true;
    public bool QuietFullscreen { get; set; }
    public bool BatterySound { get; set; } = true;

    public PanelTheme PanelTheme { get; set; }

    public bool WidgetVisible { get; set; }
    public bool WidgetPinned { get; set; }
    public bool WidgetCompact { get; set; }
    public int? WidgetX { get; set; }
    public int? WidgetY { get; set; }

    public bool HotkeysEnabled { get; set; }
    public bool InstallUpdatesAutomatically { get; set; }

    public bool CheckForUpdatesAutomatically { get; set; } = true;

    public DateTimeOffset? LastUpdateCheckUtc { get; set; }

    public Dictionary<string, DevicePreferences> Devices { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsPreferred(string key) =>
        StringComparer.OrdinalIgnoreCase.Equals(SelectedTrayDevice, key);

    public void Normalize()
    {
        TrayDeviceKeys = (TrayDeviceKeys ?? []).Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
        Language = Enum.IsDefined(Language) ? Language : AppLanguage.Auto;
        QuietFrom = Math.Clamp(QuietFrom, 0, 23);
        QuietTo = Math.Clamp(QuietTo, 0, 23);
        Palette = Palette?.Normalize() ?? TrayPalette.Default;
        PanelTheme = Enum.IsDefined(PanelTheme) ? PanelTheme : PanelTheme.System;
        RefreshIntervalSeconds = RefreshIntervalSeconds is 30 or 60 or 300
            ? RefreshIntervalSeconds
            : 60;
        LowBatteryThreshold = Math.Clamp(LowBatteryThreshold, 5, 50);
        IconStyle = Enum.IsDefined(IconStyle)
            ? IconStyle
            : TrayIconStyle.Percentage;

        InstallUpdatesAutomatically &= CheckForUpdatesAutomatically;
        Devices = new Dictionary<string, DevicePreferences>(
            Devices ?? [],
            StringComparer.OrdinalIgnoreCase);
    }
}

internal enum PanelTheme { System, Light, Dark, Forest, Plum, Dawn }

internal enum AppLanguage
{
    // Persisted in settings.json; keep these IDs stable.
    Auto = 0,
    Russian = 1,
    English = 2,
    Chinese = 3
}

internal enum AlertTone { Default, Silent, Message, Mail, Reminder, Sms }

internal sealed class DevicePreferences
{
    public AlertTone Tone { get; set; }
    public AlertTone EffectiveTone(bool soundEnabled) =>
        soundEnabled ? Enum.IsDefined(Tone) ? Tone : AlertTone.Default : AlertTone.Silent;

    public int? RefreshIntervalSeconds { get; set; }

    public int Interval(int global) => RefreshIntervalSeconds is 30 or 60 or 300
        ? RefreshIntervalSeconds.Value : global;

    public int? LowBatteryThreshold { get; set; }

    public int EffectiveThreshold(int global) => LowBatteryThreshold is >= 5 and <= 50
        ? LowBatteryThreshold.Value : global;

    public bool ShouldWarn(int? percent, bool current, int global) =>
        current && LowBatteryNotifications && percent <= EffectiveThreshold(global);

    public SavedBatteryReading? LastReading { get; set; }
    // Opt-in per device; existing settings keep the firmware's default mode.
    public bool EnableGamingModeOnConnect { get; set; }

    public string? LastKnownName { get; set; }

    public string? CustomName { get; set; }

    public bool IsHidden { get; set; }

    public bool IncludeInTrayIcon { get; set; } = true;

    public bool LowBatteryNotifications { get; set; } = true;
}

internal enum TrayIconStyle
{
    // These values are persisted in settings.json; keep existing IDs stable.
    Percentage = 0,
    Battery = 1,
    Ring = 2,
    SegmentedRing = 3,
    Bars = 4,
    VerticalBattery = 5,
    Minimal = 6,
    Capsule = 7,
    Gradient = 8,
    Gauge = 9
}

internal sealed record SavedBatteryReading(int Percent, DateTimeOffset Time, BatteryReadingSource Source, BatteryComponents? Components);

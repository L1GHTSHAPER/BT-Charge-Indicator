using System.Text.Json;
using System.Xml.Linq;
using BTChargeIndicator.Models;
using BTChargeIndicator.Services;
using BTChargeIndicator.Settings;

internal static class SmartAlertTests
{
    public static void Run()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        var old = JsonSerializer.Deserialize<AppSettings>("""{"Language":1,"PanelTheme":2,"Devices":{"a":{"CustomName":"My buds"}}}""")!;
        old.Normalize();
        Check(!old.RuntimeWarning && !old.BalanceWarning && !old.QuietHours && !old.WidgetVisible &&
            old.Language == AppLanguage.Russian && old.PanelTheme == PanelTheme.Dark &&
            old.Devices["A"].CustomName == "My buds", "Existing settings keep old IDs and opt-in defaults");
        old.WidgetVisible = old.WidgetPinned = old.WidgetCompact = true;
        old.WidgetX = -123;
        old.WidgetY = 54;
        old.QuietHours = old.RuntimeWarning = old.BalanceWarning = true;
        old.Language = AppLanguage.Chinese;
        old.PanelTheme = PanelTheme.Dawn;
        old.Devices["a"].Tone = AlertTone.Mail;
        var cfg = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(old))!;
        cfg.Normalize();
        Check(cfg.WidgetX == -123 && cfg.WidgetY == 54 && cfg.WidgetVisible && cfg.WidgetPinned &&
              cfg.WidgetCompact && cfg.Language == AppLanguage.Chinese && cfg.PanelTheme == PanelTheme.Dawn &&
              cfg.Devices["a"].EffectiveTone(true) == AlertTone.Mail &&
              cfg.Devices["a"].EffectiveTone(false) == AlertTone.Silent, "Personalization survives restart");
        var day = new DateTime(2026,12,12);
        Check(cfg.IsQuietAt(day) && cfg.IsQuietAt(day.AddHours(22)) && !cfg.IsQuietAt(day.AddHours(8)) &&
            !cfg.IsQuietAt(day.AddHours(21.99)), "Overnight with exclusive end");
        cfg.QuietFrom = 7;
        Check(cfg.IsQuietAt(day.AddHours(7)) && !cfg.IsQuietAt(day.AddHours(8)), "Daytime");
        cfg.QuietTo = 7;
        Check(cfg.IsQuietAt(day.AddHours(17)), "All day quiet");
        var tracker = new SmartAlerts();
        var d = new BluetoothBatteryDevice("a", "Buds", 25, true, null, null);
        AlertReason Read(int minutes, int gap, bool current = true, bool muted = false, bool charging = false) =>
            tracker.Evaluate("a", d with { Components = new(25, 25+gap, 1, charging, false) },
                TimeSpan.FromMinutes(minutes), cfg, current, muted);
        var both = AlertReason.Runtime | AlertReason.Imbalance;
        Check(Read(30,15,false) == 0 && Read(30,15,muted:true) == 0 && Read(30,15) == both,
            "Stale or muted readings do not consume alerts");
        Check(Read(29,18) == 0 && Read(32,12) == 0 && Read(30,15) == 0, "No threshold chatter");
        Check(Read(36,9) == 0 && Read(30,15) == both, "Re-arm after recovery");
        tracker.Reset(AlertReason.Runtime);
        Check(Read(27,25) == AlertReason.Runtime, "Reset only one kind of alert");
        Check(Read(27,25,charging:true) == 0, "Do not compare ears while one is charging");
        Check(tracker.Evaluate("a", d with { Components = new(null, 25, 1) }, null, cfg, true, false) == 0,
            "No inference from case or missing earbud");
        foreach (var tone in Enum.GetValues<AlertTone>())
        {
            var toast = XDocument.Parse(DesktopNotificationService.BuildToastXml("Alert", "Buds", "Open",
                "ms-settings:bluetooth", tone: tone));
            var audio = toast.Descendants("audio").SingleOrDefault();
            Check(tone == AlertTone.Default ? audio is null : tone == AlertTone.Silent ?
                audio?.Attribute("silent")?.Value == "true" :
                audio?.Attribute("src")?.Value.StartsWith("ms-winsoundevent:Notification.") == true, "Tone " + tone);
        }
        Console.WriteLine("Quiet hours, device sounds and smart alert tests passed.");
    }
}

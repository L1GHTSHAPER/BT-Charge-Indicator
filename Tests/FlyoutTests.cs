using BTChargeIndicator.Localization;
using BTChargeIndicator.Models;
using BTChargeIndicator.Settings;
using BTChargeIndicator.UI;
using System.Drawing;
using System.Windows.Forms;

internal static class FlyoutTests
{
    internal static void Run()
    {
        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
        }
        var buds = new BluetoothBatteryDevice("buds", "CMF Buds Pro 2", 18, true, null, null)
            { Components = new BatteryComponents(82, 76, 18) };
        var mouse = new BluetoothBatteryDevice("mouse", "MX Master 3S", 64, true, null, null);
        var keyboard = new BluetoothBatteryDevice("keys", "MX Keys Mini", 92, true, null, null);
        var offline = new BluetoothBatteryDevice("off", "DualSense", 1, false, null, null);
        var unknown = new BluetoothBatteryDevice("unknown", "Speaker", 3, null, null, null);
        BluetoothBatteryDevice[] devices = [offline, keyboard, unknown, mouse, buds];
        Check(TrayCharge.Select(devices, true, _ => false) is { Percent:18, Component:"BatteryCase" }, "Lowest case");
        Check(TrayCharge.Select(devices, false, d => d == offline)?.Device == mouse, "Offline priority fallback");
        Check(TrayCharge.Select(devices, false, d => d == buds) is { Percent:76, Component:"RightBud" }, "Pinned earbuds");
        Check(TrayCharge.Select(devices, true, _ => false, d => d == mouse)?.Device == mouse,
            "Current charge precedes lower last-known charge");
        Check(TrayCharge.Select(devices, true, _ => false, _ => false)?.Device == buds,
            "Undated readings remain available when nothing is current");
        Check(TrayCharge.Select([offline, unknown], true, _ => false) is null, "No stale battery");
        Check(TrayCharge.Select([buds with { Components = new(null,null,18) }], false, _ => false) is null,
            "Ignoring a case-only reading");
        Check(TrayCharge.Select([mouse with { BatteryPercent = 0 }], true, _ => false)?.Percent == 0, "Empty battery");

        static PanelDevice Row(BluetoothBatteryDevice d) => new(d, d.Name, d.Id == "buds", true, null);
        var language = AppText.Culture;
        AppText.Apply(AppLanguage.Russian);
        using var panel = new BatteryFlyout(() => {}, () => {}, () => {}, _ => {}) { Opacity = 0 };
        var state = new PanelState([Row(buds), Row(mouse), Row(keyboard), Row(offline), Row(offline with {Name="JBL Flip 6"})],
            AppText.Get("NoConnected"), AppText.Format("UpdatedAt", DateTime.Today.AddMinutes(872)), false, 20, PanelTheme.Dark);
        panel.Present(state, Point.Empty);
        var list = panel.Controls.OfType<Panel>().Single();
        Check(list.Controls.Count == 5, "Offline devices collapsed");
        foreach (var theme in new[] { PanelTheme.Dark, PanelTheme.Light })
        {
            panel.UpdateState(state with { Theme = theme });
            using var image = new Bitmap(panel.Width, panel.Height);
            panel.DrawToBitmap(image, panel.ClientRectangle);
            if (Environment.GetEnvironmentVariable("BT_PANEL_PREVIEW") is { } path)
                image.Save(Path.Combine(path, $"panel-{theme}.png"));
        }
        ((Button)list.Controls["offline"]!).PerformClick();
        Check(list.Controls.Count == 7, "Offline devices expanded");
        panel.UpdateState(state with { Devices = [Row(buds) with { LastKnown = true }] });
        Check(list.Controls[0].AccessibleName!.Contains(AppText.Get("LastKnown")), "Cached panel reading is labeled");
        var many = Enumerable.Range(0,30).Select(i => Row(mouse with { Id=i.ToString(), Name=new string('X',120) })).ToList();
        many.Add(Row(unknown));
        many.Add(Row(buds with { Components = new(22, 5, null) }));
        panel.UpdateState(state with { Devices = many });
        Check(list.Controls.Count == 33 && list.VerticalScroll.Visible, "Long lists scroll without truncation");
        panel.UpdateState(state with { Devices = [], Refreshing = true });
        Check(list.Controls.Count == 2 && !list.VerticalScroll.Visible, "Empty state fits with action");
        panel.Hide();
        AppText.Apply(language.Name == "ru" ? AppLanguage.Russian : AppLanguage.English);
        Console.WriteLine("Flyout and tray selection tests passed.");
    }
}

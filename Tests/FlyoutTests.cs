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
        using (var owner = new TrayHotkeys(() => { }, () => { }))
        using (var conflict = new TrayHotkeys(() => { }, () => { }))
        {
            if (owner.Enable())
            {
                Check(!conflict.Enable() && conflict.Handle == IntPtr.Zero, "Conflicting shortcuts roll back");
                owner.Disable();
                Check(conflict.Enable(), "Shortcuts released when disabled");
                Console.WriteLine("Native shortcut registration and conflict tests passed.");
            }
            else Check(owner.Handle == IntPtr.Zero, "No leaked hotkey window on conflict");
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
        var headset = buds with { BatterySource = BatteryReadingSource.NothingRfcomm };
        var tip = TrayToolTip.Format(headset, headset.Name, false, false);
        Check(tip.Contains("76%") && tip.Contains("RFCOMM") && tip.Contains(AppText.Get("LastKnown")),
            "Tooltip identifies last reading, protocol and lowest earbud");
        Check(!TrayToolTip.Format(offline, offline.Name, false, true).Contains('%'), "Offline tooltip");
        var paletteTest = new TrayPalette { Low = 0xFF0088, Medium = 0xAF89FF, High = 0x24DDEE };
        Check(paletteTest.Accent(20, 20).ToArgb() == TrayPalette.Opaque(paletteTest.Low).ToArgb() &&
              paletteTest.Accent(40, 20).ToArgb() == TrayPalette.Opaque(paletteTest.Medium).ToArgb() &&
              paletteTest.Accent(41, 20).ToArgb() == TrayPalette.Opaque(paletteTest.High).ToArgb() &&
              paletteTest.Accent(41, 50) == paletteTest.Accent(20, 20), "Palette respects per-device thresholds");
        foreach (var style in Enum.GetValues<TrayIconStyle>())
        {
            using var sample = TrayIconRenderer.CreateBitmap(75, style, 20, palette: paletteTest);
            using var standard = TrayIconRenderer.CreateBitmap(75, style, 20);
            bool Different(Bitmap a, Bitmap b) => Enumerable.Range(0, 32 * 32)
                .Any(i => a.GetPixel(i % 32, i / 32) != b.GetPixel(i % 32, i / 32));
            Check(Different(sample, standard), "Custom palette applied to " + style);
            using var stale = TrayIconRenderer.CreateBitmap(75, style, 20, true, paletteTest);
            using var gray = TrayIconRenderer.CreateBitmap(75, style, 20, true);
            Check(!Different(stale, gray), "Stale values keep fixed styling");
        }
        using (var cached = new TrayIconImage())
        using (var tray = new NotifyIcon())
        {
            var config = new AppSettings();
            var current = new TrayReading(mouse, true, 20);
            cached.Apply(tray, current, config);
            var previous = tray.Icon;
            cached.Apply(tray, current with { Device = mouse with { Name = "Renamed", MeasuredAt = DateTimeOffset.UtcNow } }, config);
            Check(ReferenceEquals(previous, tray.Icon), "Updated metadata preserves native image");
            void Changes(TrayReading reading)
            {
                previous = tray.Icon;
                cached.Apply(tray, reading, config);
                Check(!ReferenceEquals(previous, tray.Icon), "Changed tray appearance must render again");
            }
            Changes(current with { Current = false });
            Changes(current);
            Changes(current with { Threshold = 45 });
            Changes(current);
            config.Palette = paletteTest;
            Changes(current);
            config.IconStyle = TrayIconStyle.Ring;
            Changes(current);
            Changes(current with { Device = keyboard });
            Changes(current with { Device = null });
        }
        string? inspected = null;
        var openedHistory = false;
        using var panel = new BatteryFlyout(() => {}, () => {}, () => {}, _ => {}, () => openedHistory = true, d => inspected = d.Id);
        var state = new PanelState([Row(buds with { Components = new(82, 76, 18, false, true, false) }), Row(mouse), Row(keyboard), Row(offline), Row(offline with {Name="JBL Flip 6"})],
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
        var studioHistory = new BTChargeIndicator.Services.BatteryHistory();
        var raw = new BluetoothBatteryDevice("studio", "UGREEN Studio Pro", 70, true, null, null)
            { BatterySource = BatteryReadingSource.PlugAndPlay };
        var studioNow = DateTimeOffset.UtcNow;
        studioHistory.Observe(raw.Id, raw, studioNow.AddMinutes(-1));
        var studio = studioHistory.Observe(raw.Id, raw, studioNow);
        Check(studio.Attempt == ReadingAttempt.Cached && studio.MeasuredAt is null &&
            !studioHistory.IsCurrent(raw.Id, studioNow) && studio.HasWindowsReading,
            "Repeated Windows percentage is visible without inventing a measurement");
        Check(!(studio with { LastKnownOnly = true }).HasWindowsReading &&
            !(studio with { ReadFailed = true }).HasWindowsReading &&
            !(studio with { IsConnected = false }).HasWindowsReading &&
            !(studio with { IsConnected = null }).HasWindowsReading &&
            !headset.HasWindowsReading, "Only available Windows values are highlighted");
        var active = Row(studio) with { CanToggle = true, Gaming = false,
            LastKnown = !studio.HasWindowsReading };
        panel.UpdateState(state with { Devices = [active] });
        Check(list.Controls[0].AccessibleName!.Contains("70%") &&
            !list.Controls[0].AccessibleName!.Contains(AppText.Get("LastKnown")), "Windows level in panel");
        if (Environment.GetEnvironmentVariable("BT_PANEL_PREVIEW") is { } studioPreview)
        {
            using var image = new Bitmap(panel.Width, panel.Height);
            panel.DrawToBitmap(image, panel.ClientRectangle);
            image.Save(Path.Combine(studioPreview, "studio.png"));
        }
        foreach (var level in new int?[] { null, 70 })
        {
            var failed = Row(studio with { ReadFailed = true, BatteryPercent = level }) with { LastKnown = level.HasValue };
            panel.UpdateState(state with { Devices = [failed] });
            Check(list.Controls[0].AccessibleName!.Contains(AppText.Get(level.HasValue ? "ReadFailedCached" : "ReadFailedSingle")),
                "Reading errors are visible even without a previous value");
        }
        Check(Row(offline).StatusKey == "LastKnown", "Offline charge is labeled");
        panel.UpdateState(state with { Devices = [Row(buds) with { LastKnown = true }] });
        Check(list.Controls[0].AccessibleName!.Contains(AppText.Get("LastKnown")), "Cached panel reading is labeled");
        var charging = Row(buds with { Components = new(82, 76, 18, true, false, true) });
        panel.UpdateState(state with { Devices = [charging] });
        Check(list.Controls[0].AccessibleName!.Contains(AppText.Get("Charging")) &&
              list.Controls[0].AccessibleName!.Contains(AppText.Get("NotCharging")), "Component charging states");
        panel.UpdateState(state with { Devices = [charging with { LastKnown = true }] });
        Check(!list.Controls[0].AccessibleName!.Contains(AppText.Get("Charging")), "No cached charging flags");
        var many = Enumerable.Range(0,30).Select(i => Row(mouse with { Id=i.ToString(), Name=new string('X',120) })).ToList();
        many.Add(Row(unknown));
        many.Add(Row(buds with { Components = new(22, 5, null) }));
        panel.UpdateState(state with { Devices = many });
        Check(list.Controls.Count == 33 && list.VerticalScroll.Visible, "Long lists scroll without truncation");
        panel.UpdateState(state with { Devices = [], Refreshing = true });
        Check(list.Controls.Count == 2 && !list.VerticalScroll.Visible, "Empty state fits with action");
        panel.UpdateState(state);
        ((Button)list.Controls["device:mouse"]!).PerformClick();
        Check(inspected == mouse.Id && !panel.Visible, "Device selects its settings page");
        panel.Present(state, Point.Empty);
        var until = Environment.TickCount64 + 1500;
        while (panel.Opacity < 1 && Environment.TickCount64 < until)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
        Check(panel.Opacity == 1, "Opening animation completes");
        panel.Controls.OfType<Button>().Single(b => b.AccessibleName == AppText.Get("History")).PerformClick();
        Check(openedHistory && !panel.Visible, "History shortcut");
        if (Environment.GetEnvironmentVariable("BT_PANEL_PREVIEW") is { } snapshotPath)
        {
            AppText.Apply(AppLanguage.English);
            using var en = new BatteryFlyout(() => {}, () => {}, () => {}, _ => {}, () => {}, _ => {}) { Opacity = 0 };
            en.Present(state, Point.Empty);
            foreach (var theme in new[] { PanelTheme.Dark, PanelTheme.Light })
            {
                en.UpdateState(state with { Theme = theme, Status = AppText.Format("UpdatedAt", DateTime.Today.AddMinutes(872)) }, true);
                using var image = new Bitmap(en.Width, en.Height);
                en.DrawToBitmap(image, en.ClientRectangle);
                image.Save(Path.Combine(snapshotPath, $"panel-{theme}-en.png"));
            }
            AppText.Apply(AppLanguage.Russian);
        }
        using (var widget = new DesktopWidget(() => { }, () => { }, _ => { }, d => inspected = d.Id) { Opacity = 0 })
        {
            var area = new Rectangle(-1600, 0, 1600, 870);
            Check(DesktopWidget.Fit(new Point(9000, 9000), new Size(330, 200), area) == new Point(-330, 670),
                "Widget restored into visible work area");
            widget.Present(state with { Theme = PanelTheme.Forest, Devices =
                [state.Devices[0], Row(mouse with { BatterySource = BatteryReadingSource.BluetoothGatt }),
                 Row(keyboard with { BatterySource = BatteryReadingSource.WindowsDeviceProperty }), Row(offline)] }, true, false, Point.Empty);
            int fullWidth = widget.Width;
            var rows = widget.Controls.OfType<Panel>().Single();
            Check(widget.TopMost && rows.Controls.Count == 3, "Pinned widget skips disconnected devices");
            ((Button)rows.Controls[2]).PerformClick();
            Check(inspected == keyboard.Id, "Widget device opens settings");
            if (Environment.GetEnvironmentVariable("BT_PANEL_PREVIEW") is { } widgetPath)
            {
                using var picture = new Bitmap(widget.Width, widget.Height);
                widget.DrawToBitmap(picture, widget.ClientRectangle);
                picture.Save(Path.Combine(widgetPath,"widget.png"));
            }
            widget.Present(state with { Devices = [Row(buds) with { LastKnown = true }] }, false, true, Point.Empty);
            Check(!widget.TopMost && widget.Width < fullWidth &&
                rows.Controls[0].AccessibleName!.Contains(AppText.Get("LastKnown")), "Compact last known state");
            widget.Present(state with { Devices = many }, false, false, Point.Empty);
            Application.DoEvents();
            Check(rows.VerticalScroll.Visible && rows.Controls.Count == 31, "Widget scrolls long connected lists");
            widget.Present(state with { Devices = [] }, false, false, Point.Empty);
            Check(rows.Controls[0] is Label, "Widget handles an empty scan");
        }
        using var menu = new ContextMenuStrip { Opacity = 0, DropShadowEnabled = false };
        var sub = new ToolStripMenuItem("Devices");
        sub.DropDownItems.Add(new ToolStripMenuItem("Device") { Checked = true });
        menu.Items.Add(sub);
        foreach (var theme in new[] { PanelTheme.Dark, PanelTheme.Light })
        {
            var colors = AppTheme.Resolve(theme);
            colors.ApplyMenu(menu);
            menu.Show(Point.Empty);
            using var bitmap = new Bitmap(menu.Width,menu.Height);
            menu.DrawToBitmap(bitmap,menu.ClientRectangle);
            Check(SystemInformation.HighContrast || menu.BackColor == colors.Surface &&
                sub.DropDown.BackColor == colors.Surface && sub.ForeColor == colors.Text, "Nested menu theme");
            menu.Close();
        }
        using var window = new SettingsWindow(() => PanelTheme.Dark) { Opacity = 0 };
        var general = window.AddPage("General", "\uE713");
        general.Controls.Add(new SwitchRow { Text = "Switch", Checked = true });
        var selectedTheme = PanelTheme.Dark;
        var picker = new ThemePicker(selectedTheme, theme => selectedTheme = theme);
        general.Controls.Add(picker);
        var applied = paletteTest;
        var editor = new TrayPaletteEditor(paletteTest, palette => applied = palette);
        general.Controls.Add(editor);
        var history = window.AddPage("History", "\uE9D2");
        var chart = new HistoryChart();
        history.Controls.Add(chart);
        window.Finish(0);
        window.Show();
        Check(picker.Controls.Count == 6 && picker.Controls[5].Bottom <= picker.ClientSize.Height,
            "Both theme rows fit");
        foreach (var variant in new[] { PanelTheme.Forest, PanelTheme.Plum, PanelTheme.Dawn })
        {
            ((Button)picker.Controls[(int)variant]).PerformClick();
            Check(selectedTheme == variant && AppTheme.Resolve(variant).Variant == variant, "Custom theme selected");
        }
        ((Button)picker.Controls[1]).PerformClick();
        Check(selectedTheme == PanelTheme.Light && picker.Controls.OfType<SurfaceButton>().Count(b => b.Selected) == 1 &&
            picker.Controls[1].AccessibilityObject.State.HasFlag(AccessibleStates.Checked),
            "Theme picker switches to one active selection");
        Check(editor.Controls[0].AccessibleDescription == "#FF0088" &&
              editor.Controls[3].Right <= editor.ClientSize.Width, "Palette preview fits");
        if (Environment.GetEnvironmentVariable("BT_PANEL_PREVIEW") is { } previewPath)
        {
            foreach (var languageChoice in new[] { AppLanguage.Russian, AppLanguage.English })
            {
                AppText.Apply(languageChoice);
                using var preview = new TrayPaletteEditor(paletteTest, _ => { });
                general.Controls.Add(preview);
                window.ApplyTheme();
                using var screenshot = new Bitmap(preview.Width, preview.Height);
                preview.DrawToBitmap(screenshot, preview.ClientRectangle);
                screenshot.Save(Path.Combine(previewPath, $"colors-{languageChoice}.png"));
            }
            AppText.Apply(AppLanguage.Russian);
        }
        ((Button)editor.Controls[3]).PerformClick();
        Check(applied == TrayPalette.Default && editor.Controls[0].AccessibleDescription == "#DC3737",
            "Restore default colors");
        window.SelectPage(1);
        var now = DateTimeOffset.UtcNow;
        chart.SetData([new(now.AddHours(-3), 95, BatteryReadingSource.BluetoothGatt, null, true),
            new(now.AddMinutes(-5), 89, BatteryReadingSource.BluetoothGatt, null, true),
            new(now, 81, BatteryReadingSource.BluetoothGatt, null, false)], now, TimeSpan.FromHours(1), null);
        Check(chart.VisibleSamples.Count == 2 && chart.VisibleSamples[0].Level == 89,
            "CSV snapshot includes only the displayed time range");
        foreach (var mode in Enum.GetValues<GraphMode>())
        {
            chart.SetData([new(now.AddHours(-1), 85, BatteryReadingSource.BluetoothGatt, null, true),
                new(now.AddMinutes(-1), 92, BatteryReadingSource.BluetoothGatt, null, false),
                new(now, 81, BatteryReadingSource.BluetoothGatt, null, false)], now, TimeSpan.FromDays(90), null, mode);
            using var plot = new Bitmap(chart.Width, chart.Height);
            chart.DrawToBitmap(plot, chart.ClientRectangle);
            Check(chart.VisibleSamples.Count == 3, "Chart filters do not discard CSV samples");
        }
        using var screen = new Bitmap(window.Width,window.Height);
        window.DrawToBitmap(screen,new Rectangle(Point.Empty,screen.Size));
        Check(history.Visible && !general.Visible && chart.AccessibleName!.Contains("81%"), "Settings history and chart");
        window.Close();
        AppText.Apply(language.Name == "ru" ? AppLanguage.Russian : AppLanguage.English);
        Console.WriteLine("Flyout and tray selection tests passed.");
    }
}

using BTChargeIndicator.UI;
using BTChargeIndicator.Localization;
using BTChargeIndicator.Models;
using BTChargeIndicator.Settings;
using System.Drawing;
using System.Windows.Forms;

internal static class TrayMenuTests
{
    public static Task RunAsync()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                Run();
                CheckTrayCommands();
                FlyoutTests.Run();
                completion.SetResult();
            }
            catch (Exception ex) { completion.SetException(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private static void Run()
    {
        // These menus are transparent and closed synchronously, but exercise
        // the real native Show/Close path rather than just invoking delegates.
        using (var legacy = CreateMenu("legacy"))
        {
            legacy.Closed += (_, _) => legacy.Dispose();
            legacy.Show(Point.Empty);
            try { legacy.Close(); }
            catch (ObjectDisposedException ex)
            {
                Check(ex.ObjectName?.Contains("ContextMenuStrip", StringComparison.Ordinal) is true,
                    "Reproduced failure belongs to the dropdown");
                Console.WriteLine("Reproduced original ContextMenuStrip disposal failure on close.");
            }
        }

        using var sharedImage = new Bitmap(8, 8);
        var snapshot = 0;
        var builds = 0;
        var cleanups = 0;
        var menus = new List<ContextMenuStrip>();
        ContextMenuStrip Build()
        {
            builds++;
            var menu = CreateMenu(snapshot.ToString());
            var parent = new ToolStripMenuItem("styles");
            parent.DropDownItems.Add(new ToolStripMenuItem("shared preview") { Image = sharedImage });
            menu.Items.Add(parent);
            menus.Add(menu);
            return menu;
        }

        var root = Build();
        using var controller = new TrayMenuController(root, Build, () => cleanups++);
        var firstItem = root.Items[0];
        root.Show(Point.Empty);
        snapshot = 1;
        controller.RequestRebuild();
        snapshot = 2;
        controller.RequestRebuild();
        Check(root.Visible && builds == 1 && !firstItem.IsDisposed,
            "Refresh requests preserve the visible menu and its items");
        root.Closed += (_, _) => Check(!root.IsDisposed, "Menu remains alive inside Closed");
        root.Close();
        Check(!root.IsDisposed && ReferenceEquals(root.Items[0], firstItem),
            "Close returns with the same native menu and items");
        PumpUntil(() => root.Items[0].Text == "2");
        Check(builds == 2 && cleanups == 1, "Repeated pending requests coalesce to the latest data");
        Check(firstItem.IsDisposed, "Retired items are disposed after closing");
        Check(menus[1].IsDisposed && !root.IsDisposed && root.Items.Count == 2,
            "Temporary menu is disposed after transferring item ownership");
        Check(ReferenceEquals(root.Items[0].Owner, root), "Replacement items belong to the persistent menu");
        _ = sharedImage.GetPixel(0, 0);

        // Reopening before the deferred callback must postpone, not close,
        // the menu the user has just opened again.
        root.Show(Point.Empty);
        snapshot = 3;
        controller.RequestRebuild();
        root.Close();
        root.Show(Point.Empty);
        PumpFor(80);
        Check(root.Visible && root.Items[0].Text == "2", "Reopening defers item rebuild until the next close");
        root.Close();
        PumpUntil(() => root.Items[0].Text == "3");

        for (var index = 4; index < 14; index++)
        {
            root.Show(Point.Empty);
            snapshot = index;
            controller.RequestRebuild();
            root.Close(index % 2 == 0 ? ToolStripDropDownCloseReason.ItemClicked : ToolStripDropDownCloseReason.CloseCalled);
            PumpUntil(() => root.Items[0].Text == index.ToString());
            Check(!root.IsDisposed && root.Handle != IntPtr.Zero, "Repeated click/close cycles retain a usable menu");
            _ = sharedImage.GetPixel(0, 0);
        }

        var prior = builds;
        for (int i = 14; i <= 100; i++)
        {
            snapshot = i;
            controller.RequestRebuild();
        }
        PumpFor(80);
        Check(builds == prior, "Hidden menu does not rebuild on every scan");
        root.Show(Point.Empty);
        Check(builds == prior + 1 && root.Items[0].Text == "100", "First open sees the latest hidden update");
        root.Close();

        var buildsBeforeExit = builds;
        controller.RequestRebuild();
        controller.Dispose();
        controller.RequestRebuild();
        PumpFor(80);
        Check(root.IsDisposed && builds == buildsBeforeExit, "Exit cancels pending and late rebuild requests");
        Console.WriteLine("Native tray menu lifecycle tests passed.");
    }

    private static void CheckTrayCommands()
    {
        var offline = new BluetoothBatteryDevice("off", "Disconnected", 1, false, null, null);
        var buds = new BluetoothBatteryDevice("buds", "CMF & " + new string('X', 180), 18, true, null, null)
            { Components = new(82, 76, 18) };
        var mouse = new BluetoothBatteryDevice("mouse", "Mouse", 60, true, null, null);
        BluetoothBatteryDevice[] devices = [offline, mouse, mouse with { Id = "keyboard" },
            mouse with { Id = "speaker" }, buds, mouse with { IsConnected = null }];
        var quick = TrayApplicationContext.QuickDevices(devices, d => d == buds).ToArray();
        Check(quick.Length == 3 && quick[0] == buds && quick[1] == mouse &&
            quick.All(d => d.IsConnected == true), "Quick menu prefers the selected device and limits to three online devices");
        Check(!TrayApplicationContext.QuickDevices([offline], _ => true).Any(), "No offline shortcuts");

        foreach (var language in new[] { AppLanguage.Russian, AppLanguage.English, AppLanguage.Chinese })
        {
            AppText.Apply(language);
            using var onlyCase = TrayCommand.Device(buds with { Components = new(null, null, 18) },
                "Case", AppText.Get("CurrentReading"), true, 20, false);
            Check(onlyCase.AccessibleName!.Contains("18%") && onlyCase.AccessibleName.Contains("—"),
                "A case excluded from the badge remains visible as a component");
            using var menu = CreateMenu("initial");
            using var controller = new TrayMenuController(menu, () =>
            {
                var replacement = new ContextMenuStrip();
                replacement.Items.Add(new TrayHeading(AppText.Format("MenuCount", 3), true));
                var row = TrayCommand.Device(buds, buds.Name, AppText.Get("CurrentReading"), true, 20, false);
                row.DropDownItems.Add(new TrayCommand(AppText.Get("MenuDeviceSettings"), "\uE713"));
                row.DropDownItems.Add(new TrayCommand(AppText.Get("MenuWarnings"), "\uEA8F", toggle:true)
                    { Checked = true, CheckOnClick = true });
                replacement.Items.Add(row);
                replacement.Items.Add(TrayCommand.Device(mouse, mouse.Name, AppText.Get("LastKnown"), false, 20, true));
                replacement.Items.Add(new TrayCommand(AppText.Get("MenuMore"), "\uE712"));
                return replacement;
            }, () => { });
            menu.Opening += (_, _) => AppTheme.Resolve(PanelTheme.Dark).ApplyMenu(menu);
            controller.RequestRebuild();
            menu.Show(Point.Empty);
            var first = (TrayCommand)menu.Items[1];
            Check(first.AccessibleName!.Contains(buds.Name) && first.AccessibleName.Contains("76%") &&
                first.AccessibleName.Contains("18%") && first.ToolTipText?.Contains(buds.Name) == true,
                "Full name, raw case level and tray value remain accessible");
            Check(menu.Items[2].AccessibleName!.Contains("~60%") &&
                menu.Items[2].AccessibleName!.Contains(AppText.Get("LastKnown")), "Old charge is labeled");
            first.DropDown.Opacity = 0;
            first.ShowDropDown();
            if (!SystemInformation.HighContrast)
            {
                Check(menu.Width == TrayCommand.RowWidth(menu)+1 && first.Bounds.Right <= menu.Width,
                    "Long names cannot expand the menu past the action width");
                Check(first.DropDownItems[1].Bounds.Right <= first.DropDown.Width, "Nested toggles fit");
            }
            foreach (var theme in Enum.GetValues<PanelTheme>())
            {
                AppTheme.Resolve(theme).ApplyMenu(menu);
                using var picture = new Bitmap(menu.Width,menu.Height);
                menu.DrawToBitmap(picture,menu.ClientRectangle);
                using var child = new Bitmap(first.DropDown.Width,first.DropDown.Height);
                first.DropDown.DrawToBitmap(child,first.DropDown.ClientRectangle);
            }
            controller.RequestRebuild();
            var toggle = (TrayCommand)first.DropDownItems[1];
            toggle.PerformClick();
            Check(!toggle.Checked && !first.IsDisposed, "Toggle survives a queued refresh");
            first.HideDropDown();
            menu.Close();
            PumpUntil(() => first.IsDisposed);
        }
        AppText.Apply(AppLanguage.Auto);
        Console.WriteLine("Quick device menu, long names, toggle and theme tests passed.");
    }

    private static ContextMenuStrip CreateMenu(string text)
    {
        var menu = new ContextMenuStrip { Opacity = 0, DropShadowEnabled = false };
        menu.Items.Add(new ToolStripMenuItem(text));
        return menu;
    }

    private static void PumpUntil(Func<bool> ready)
    {
        var deadline = Environment.TickCount64 + 2000;
        while (!ready() && Environment.TickCount64 < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
        Check(ready(), "Deferred update completed on the UI message loop");
    }

    private static void PumpFor(int milliseconds)
    {
        var deadline = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("Failed: " + name);
    }
}

using BTChargeIndicator.UI;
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

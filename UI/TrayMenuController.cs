namespace BTChargeIndicator.UI;

// WinForms continues using the dropdown after raising Closed. Keep the native
// menu alive and defer item replacement until the closing message has returned.
internal sealed class TrayMenuController : IDisposable
{
    private readonly ContextMenuStrip _menu;
    private readonly Func<ContextMenuStrip> _buildMenu;
    private readonly Action _afterRebuild;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 25 };
    private bool _pending;
    private bool _disposed;

    public TrayMenuController(ContextMenuStrip menu, Func<ContextMenuStrip> buildMenu, Action afterRebuild)
    {
        _menu = menu;
        _buildMenu = buildMenu;
        _afterRebuild = afterRebuild;
        _menu.Opening += Menu_Opening;
        _menu.Closed += Menu_Closed;
        _timer.Tick += Timer_Tick;
    }

    public void RequestRebuild()
    {
        if (_disposed || _menu.IsDisposed) return;
        _pending = true;
    }

    private void Menu_Opening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        // A hidden tray menu may receive hundreds of scans between two clicks.
        // Materialize the latest data once, before the menu becomes visible.
        if (!_timer.Enabled) RebuildIfPending();
    }

    private void Menu_Closed(object? sender, ToolStripDropDownClosedEventArgs e)
    {
        // Never replace or dispose controls synchronously from this event.
        if (!_disposed && _pending) _timer.Start();
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        _timer.Stop();
        RebuildIfPending();
    }

    private void RebuildIfPending()
    {
        if (_disposed || _menu.IsDisposed || !_pending || _menu.Visible) return;
        _pending = false;
        using var replacement = _buildMenu();
        var newItems = replacement.Items.Cast<ToolStripItem>().ToArray();
        var oldItems = _menu.Items.Cast<ToolStripItem>().ToArray();
        // Transfer ownership before disposing the temporary menu. Its images
        // can be shared with the live menu and are owned by the application.
        replacement.Items.Clear();
        _menu.SuspendLayout();
        try
        {
            // Dispose while still owned: ToolStripItem marks itself disposed
            // and removes itself from the collection only when Owner is set.
            foreach (var item in oldItems) item.Dispose();
            _menu.Items.AddRange(newItems);
        }
        finally
        {
            _menu.ResumeLayout();
        }
        _afterRebuild();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pending = false;
        _timer.Stop();
        _timer.Tick -= Timer_Tick;
        _menu.Opening -= Menu_Opening;
        _menu.Closed -= Menu_Closed;
        _timer.Dispose();
        _menu.Dispose();
    }
}

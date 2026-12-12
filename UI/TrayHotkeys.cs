using System.Runtime.InteropServices;

namespace BTChargeIndicator.UI;

// A message-only window receives just the shortcuts registered with Windows.
internal sealed class TrayHotkeys : NativeWindow, IDisposable
{
    private const int HotkeyMessage = 0x0312;
    private const uint Modifiers = 0x0002 | 0x0001 | 0x4000; // Ctrl + Alt, no repeat
    private const int Panel = 1, Refresh = 2;
    private readonly Action _toggle;
    private readonly Action _refresh;

    internal TrayHotkeys(Action toggle, Action refresh)
    {
        _toggle = toggle;
        _refresh = refresh;
    }

    internal bool Enable()
    {
        if (Handle != IntPtr.Zero) return true;
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) });
        if (RegisterHotKey(Handle, Panel, Modifiers, (uint)Keys.B) &&
            RegisterHotKey(Handle, Refresh, Modifiers, (uint)Keys.R)) return true;
        Disable();
        return false;
    }

    internal void Disable()
    {
        if (Handle == IntPtr.Zero) return;
        UnregisterHotKey(Handle, Panel);
        UnregisterHotKey(Handle, Refresh);
        DestroyHandle();
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == HotkeyMessage)
        {
            if (message.WParam == Panel) _toggle();
            else if (message.WParam == Refresh) _refresh();
            return;
        }
        base.WndProc(ref message);
    }

    public void Dispose() => Disable();

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}

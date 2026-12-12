using BTChargeIndicator.Models;
using BTChargeIndicator.Settings;

namespace BTChargeIndicator.UI;

// One owned image per tray slot. Names, timestamps and sources affect the
// tooltip, but must not force a new bitmap or a new native icon handle.
internal sealed class TrayIconImage : IDisposable
{
    private readonly record struct Appearance(int? Percent, bool Current, int Threshold,
        TrayIconStyle Style, TrayPalette Palette);

    private Appearance? _appearance;
    private Icon? _image;

    public void Apply(NotifyIcon tray, TrayReading reading, AppSettings settings)
    {
        var next = new Appearance(reading.Device?.BatteryPercent, reading.Current,
            reading.Threshold, settings.IconStyle, settings.Palette);
        if (_appearance == next && ReferenceEquals(tray.Icon, _image)) return;

        var icon = TrayIconRenderer.Create(next.Percent, next.Style, next.Threshold, !next.Current, next.Palette);
        try { tray.Icon = icon; }
        catch { icon.Dispose(); throw; }
        _image?.Dispose();
        _image = icon;
        _appearance = next;
    }

    public void Dispose()
    {
        _image?.Dispose();
        _image = null;
        _appearance = null;
    }
}

using BTChargeIndicator.Localization;
using BTChargeIndicator.Models;

namespace BTChargeIndicator.UI;

// Keep native drop-down behavior (keyboard navigation, focus, screen edges and
// high contrast). Only the visual content of tray rows is customized.
internal sealed class TrayHeading : ToolStripLabel
{
    private readonly string _status;
    private readonly bool _online;

    internal TrayHeading(string status, bool online) : base("BT Charge Indicator · " + status)
    {
        _status = status;
        _online = online;
        Margin = Padding.Empty;
    }

    internal AppTheme? Colors;
    private static readonly string Version = "v" + typeof(TrayHeading).Assembly.GetName().Version?.ToString(3);

    public override Size GetPreferredSize(Size constrainingSize) =>
        SystemInformation.HighContrast ? base.GetPreferredSize(constrainingSize) :
        new Size(TrayCommand.RowWidth(Owner) - Scale(8), Scale(62));

    private int Scale(int n) => (int)Math.Round(n * (Owner?.DeviceDpi ?? 96) / 96d);

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Colors is not { } colors) { base.OnPaint(e); return; }
        var g = e.Graphics;
        var mid = Height / 2;
        Surface.Fill(g, colors.Primary, new Rectangle(Scale(5), mid-Scale(18), Scale(36), Scale(36)), Scale(11));
        TrayMenuPaint.Glyph(g, "\uE702", new Rectangle(Scale(5),mid-Scale(18),Scale(36),Scale(36)),Color.White,16);
        using var title = new Font("Segoe UI", 11, FontStyle.Bold);
        using var small = new Font("Segoe UI", 9);
        Surface.Text(g, "BT Charge Indicator", title, new Rectangle(Scale(48),mid-Scale(22),Width-Scale(134),Scale(24)),colors.Text);
        Surface.Text(g, Version, small, new Rectangle(Width-Scale(85),mid-Scale(22),Scale(70),Scale(24)),colors.Muted,true);
        Surface.Fill(g, _online ? colors.Good : colors.Muted,
            new Rectangle(Scale(51),mid+Scale(8),Scale(7),Scale(7)),Scale(3));
        Surface.Text(g, _status, small, new Rectangle(Scale(61),mid+Scale(1),Width-Scale(82),Scale(21)),colors.Muted);
    }
}

internal static class TrayMenuPaint
{
    internal static void Glyph(Graphics g, string glyph, Rectangle bounds, Color color, float size = 12)
    {
        using var icon = new Font("Segoe MDL2 Assets", size);
        TextRenderer.DrawText(g, glyph, icon, bounds, color, TextFormatFlags.NoPadding |
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

internal sealed class TrayCommand : ToolStripMenuItem
{
    private readonly string _glyph;
    private readonly string? _detail;
    private readonly string? _value;
    private readonly int? _percent;
    private readonly int _threshold;
    private readonly bool _current;
    private readonly bool _toggle;
    internal AppTheme? Colors;

    public TrayCommand(string label, string glyph = "", string? detail = null, string? value = null,
        int? percent = null, int threshold = 0, bool current = false, bool toggle = false)
        : base(label.Replace("&", "&&"))
    {
        _glyph = glyph;
        _detail = detail;
        _value = value;
        _percent = percent;
        _threshold = threshold;
        _current = current;
        _toggle = toggle;
        if (value is not null || detail is not null)
        {
            AccessibleName = string.Join(", ", new[] { label, value, detail }.Where(s => !string.IsNullOrEmpty(s)));
            ToolTipText = AccessibleName;
        }
        else if (label.Length > 26) ToolTipText = label;
        if (SystemInformation.HighContrast)
        {
            if (value is not null) Text += "  " + value;
            if (detail is not null) Text += "  " + detail;
        }
    }

    internal static TrayCommand Device(BluetoothBatteryDevice device, string name, string status,
        bool current, int threshold, bool includeCase)
    {
        var level = TrayCharge.FromDevice(device, includeCase)?.Percent;
        string? detail = null;
        if (!current)
            detail = status;
        else if (device.Components is { } parts)
        {
            var values = new List<string>();
            void Part(string key, int? n)
            {
                if (n.HasValue) values.Add(AppText.Format("ComponentBattery",AppText.Get(key),n));
            }
            Part("LeftShort", parts.LeftPercent);
            Part("RightShort", parts.RightPercent);
            Part("CaseShort", parts.CasePercent);
            if (values.Count > 0) detail = string.Join("  ·  ", values);
        }
        if (!level.HasValue && detail is null) detail = AppText.Get("NoData");
        var badge = level is int charge ? (current ? "" : "~") + charge + "%" :
            device.IsConnected == true ? "—" : null;
        var row = new TrayCommand(name, BatteryFlyout.DeviceGlyph(device), detail, badge, level, threshold, current)
        {
            ToolTipText = string.Join(" · ", new[] { name, status, detail == status ? null : detail }
                .Where(s => !string.IsNullOrWhiteSpace(s)))
        };
        return row;
    }

    internal static int RowWidth(ToolStrip? owner) =>
        (int)Math.Round(326 * (owner?.DeviceDpi ?? 96) / 96d);

    private int S(int n) => (int)Math.Round(n * (Owner?.DeviceDpi ?? 96) / 96d);

    public override Size GetPreferredSize(Size constrainingSize) =>
        SystemInformation.HighContrast ? base.GetPreferredSize(constrainingSize) :
        new Size(RowWidth(Owner), S(_detail is null ? 38 : 52));

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Colors is not { } c) { base.OnPaint(e); return; }
        var g = e.Graphics;
        var active = (Selected || Pressed) && Enabled;
        var ink = !Enabled ? c.Muted : active ? c.Accent : c.Text;
        if (active) Surface.Fill(g, c.Selected, new Rectangle(S(5),0,Width-S(10),Height),S(9));

        var iconBox = new Rectangle(S(12), Height/2-S(14), S(28), S(28));
        if (_glyph.Length != 0)
        {
            if (_percent.HasValue) Surface.Fill(g, c.Selected, iconBox, S(9));
            TrayMenuPaint.Glyph(g, _glyph, iconBox,
                active || _percent.HasValue ? c.Accent : c.Muted);
        }
        else if (Checked) TrayMenuPaint.Glyph(g, "\uE73E", iconBox, c.Accent);

        int end = Width - S(15);
        if (HasDropDownItems)
        {
            TrayMenuPaint.Glyph(g, "\uE76C", new Rectangle(end-S(14),0,S(14),Height), c.Muted,9);
            end -= S(23);
        }
        if (_toggle)
        {
            int x = end - S(35), y = Height/2 - S(10);
            Surface.Fill(g, Checked ? c.Primary : c.Line, new Rectangle(x,y,S(35),S(20)),S(10));
            Surface.Fill(g, Checked || c.Dark ? Color.White : c.Muted,
                new Rectangle(x+S(Checked ? 18 : 3),y+S(3),S(14),S(14)),S(7));
            end -= S(45);
        }
        else if (_value is { } text)
        {
            using var badge = new Font("Segoe UI",9, _percent.HasValue ? FontStyle.Bold : FontStyle.Regular);
            int width = TextRenderer.MeasureText(text, badge).Width + S(10);
            var color = !_current ? c.Muted : _percent <= _threshold ? c.Low :
                _percent <= _threshold + 20 ? c.Warm : c.Good;
            if (_percent.HasValue)
                Surface.Fill(g, Color.FromArgb(27,color), new Rectangle(end-width,Height/2-S(11),width,S(22)),S(10));
            TextRenderer.DrawText(g, text, badge, new Rectangle(end-width,0,width,Height), color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            end -= width + S(6);
        }
        using var label = new Font("Segoe UI", 10, _percent.HasValue ? FontStyle.Bold : FontStyle.Regular);
        var bounds = new Rectangle(S(44), 0, Math.Max(1,end-S(44)), Height);
        if (_detail is { } detail)
        {
            using var small = new Font("Segoe UI", 9);
            Surface.Text(g, detail, small, new Rectangle(bounds.X,Height/2,bounds.Width,S(21)),c.Muted);
            bounds.Y = Height/2-S(22);
            bounds.Height = S(23);
        }
        Surface.Text(g, Text?.Replace("&&", "&") ?? "", label, bounds, ink);
    }
}

using System.Drawing.Drawing2D;
using BTChargeIndicator.Localization;
using BTChargeIndicator.Models;
using BTChargeIndicator.Settings;
using System.Diagnostics;

namespace BTChargeIndicator.UI;

internal sealed record PanelDevice(BluetoothBatteryDevice Device, string Name, bool CanToggle,
    bool? Gaming, bool? Requested, int? Threshold = null, bool LastKnown = false, string? Estimate = null)
{
    internal string? StatusKey => Device.IsConnected switch
    {
        null => "ConnectionUnknown",
        false => Device.BatteryPercent.HasValue ? "LastKnown" : null,
        true when Device.ReadFailed => Device.BatteryPercent.HasValue ? "ReadFailedCached" : "ReadFailedSingle",
        _ => LastKnown ? "LastKnown" : null
    };
}
internal sealed record PanelState(IReadOnlyList<PanelDevice> Devices, string EmptyText,
    string Status, bool Refreshing, int Threshold, PanelTheme Theme);

internal sealed class BatteryFlyout : Form
{
    private readonly Panel _list = new() { AutoScroll = true, TabIndex = 1 };
    private readonly ToolTip _tips = new();
    private readonly Action<BluetoothBatteryDevice> _toggle;
    private readonly Action _bluetooth;
    private readonly Tile _header, _options, _footer, _refresh, _history;
    private readonly System.Windows.Forms.Timer _motion = new() { Interval = 15 };
    private readonly Stopwatch _clock = new();
    private Point _destination;
    private int _offset;
    private PanelState _state = null!;
    private bool _expanded;
    private Point _anchor;
    private int _layoutWidth, _layoutDpi;
    private AppTheme _colors = new(false);
    private Color Ink => _colors.Text;
    private Color Secondary => _colors.Muted;
    private Color Accent => _colors.Accent;
    private Color Sheet => _colors.Surface;
    private Color Edge => _colors.Line;
    private Color Low => _colors.Low;
    private readonly Action<BluetoothBatteryDevice>? _inspect;
    private int Px(int value) => (int)Math.Round(value * DeviceDpi / 96.0);
    private static string T(string key) => AppText.Get(key);

    public BatteryFlyout(Action settings, Action refresh, Action bluetooth, Action<BluetoothBatteryDevice> toggle, Action? history = null,
        Action<BluetoothBatteryDevice>? inspect = null)
    {
        _inspect = inspect;
        _toggle = toggle;
        _bluetooth = bluetooth;
        Text = "BT Charge Indicator";
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        _header = AddTile(this, "", DrawHeader);
        _options = AddTile(this, T("AppSettings"), (g,w,h) => HeaderAction(g, "\uE713", w, h),
            () => { Hide(); settings(); });
        _history = AddTile(this, T("History"), (g,w,h) => HeaderAction(g, "\uE9D2", w, h),
            () => { Hide(); history?.Invoke(); });
        _tips.SetToolTip(_history, T("History"));
        _motion.Tick += (_, _) =>
        {
            var progress = Math.Min(1, _clock.Elapsed.TotalMilliseconds / 175);
            var eased = 1 - Math.Pow(1 - progress, 3);
            Location = _destination with { Y = _destination.Y + (int)Math.Round(_offset * (1 - eased)) };
            Opacity = eased;
            if (progress >= 1) _motion.Stop();
        };
        VisibleChanged += (_, _) => { if (!Visible) _motion.Stop(); };
        _options.TabIndex = 0;
        _tips.SetToolTip(_options, T("AppSettings"));
        Controls.Add(_list);
        _footer = AddTile(this, "", (g,w,h) => Label(g, _state.Refreshing ? T("Updating") : _state.Status,
            10, 0, w-12, h, 12, Secondary));
        _refresh = AddTile(this, T("RefreshShort"), (g,w,h) =>
        {
            var color = _state.Refreshing ? Secondary : Accent;
            Fill(g, _colors.Selected, 0, 3, w, h-6, 11);
            Glyph(g, "\uE72C", 6, 0, 26, h, color, 15);
            Label(g, T("RefreshShort"), 34, 0, w-38, h, 13, color, true);
        }, refresh);
        _refresh.TabIndex = 2;
        Deactivate += (_, _) => Hide();
    }

    public void Present(PanelState state, Point anchor)
    {
        _anchor = anchor;
        Location = anchor;
        _ = Handle;
        UpdateState(state, true);
        if (ConnectionToastForm.ClientAnimationsEnabled() && !SystemInformation.HighContrast)
        {
            _offset = Px(12) * (anchor.Y > _destination.Y ? 1 : -1);
            Opacity = 0;
            Location = _destination with { Y = _destination.Y + _offset };
            _clock.Restart();
            _motion.Start();
        }
        else Opacity = 1;
        Show();
        Activate();
    }

    public void UpdateState(PanelState state, bool force = false)
    {
        var area = Screen.FromPoint(_anchor).WorkingArea;
        var width = Math.Min(Px(412), area.Width - Px(16));
        var previous = _state;
        _state = state;
        _refresh.Enabled = !state.Refreshing;
        _footer.AccessibleName = state.Refreshing ? T("Updating") : state.Status;
        _header.AccessibleName = T("PanelTitle") + ", " + CountText();
        _header.Invalidate();
        _footer.Invalidate();
        _refresh.Invalidate();
        if (!force && previous is not null && previous.Theme == state.Theme &&
            previous.Threshold == state.Threshold && previous.EmptyText == state.EmptyText &&
            width == _layoutWidth && DeviceDpi == _layoutDpi && previous.Devices.SequenceEqual(state.Devices))
            return;

        _layoutWidth = width;
        _layoutDpi = DeviceDpi;
        _colors = AppTheme.Resolve(state.Theme);
        BackColor = _colors.Background;
        var scroll = -_list.AutoScrollPosition.Y;
        var focus = _list.Controls.Cast<Control>().FirstOrDefault(c => c.Focused)?.Name;
        SuspendLayout();
        _list.SuspendLayout();
        _list.AutoScrollPosition = Point.Empty;
        while (_list.Controls.Count > 0) _list.Controls[0].Dispose();
        var y = 0;
        void Row(Tile tile, int height)
        {
            tile.SetBounds(0, Px(y), 1, Px(y + height) - Px(y));
            y += height;
        }
        void Device(PanelDevice device)
        {
            bool offline = device.Device.IsConnected == false;
            var parts = device.Device.Components;
            var summary = offline ? T("NotConnected") : parts is null ? Percent(device.Device.BatteryPercent) :
                $"{T("LeftBud")} {Percent(parts.LeftPercent)}, {T("RightBud")} {Percent(parts.RightPercent)}, {T("BatteryCase")} {Percent(parts.CasePercent)}";
            if (parts is not null && ShowCharging(device))
                summary += $", {T("LeftBud")} {ChargingText(parts.LeftCharging)}, {T("RightBud")} {ChargingText(parts.RightCharging)}, {T("BatteryCase")} {ChargingText(parts.CaseCharging)}";
            if (device.Estimate is not null) summary += ", " + device.Estimate;
            if (device.StatusKey is { } status) summary += ", " + T(status);
            if (offline && device.Device.BatteryPercent.HasValue) summary += " " + Percent(device.Device.BatteryPercent);
            var tile = AddTile(_list, device.Name + ", " + summary,
                (g,w,h) => DrawDevice(g, w, h, device),
                _inspect is null ? null : () => { Hide(); _inspect(device.Device); });
            tile.Name = "device:" + device.Device.Id;
            _tips.SetToolTip(tile, tile.AccessibleName);
            Row(tile, (offline ? 46 : parts is null ? 70 : ShowCharging(device) ? 195 : 174)
                + (device.Estimate is null ? 0 : 23) + (device.StatusKey is null ? 0 : 21));
            if (device.CanToggle)
            {
                var game = AddTile(_list, AppText.Format("GamingModeInline", GameState(device)),
                    (g,w,h) => DrawGaming(g,w,h,device), () => _toggle(device.Device));
                game.Enabled = !device.Requested.HasValue;
                game.Name = device.Device.Id;
                Row(game, 46);
            }
            y += 8;
        }
        foreach (var item in state.Devices.Where(d => d.Device.IsConnected != false)) Device(item);
        if (state.Devices.All(d => d.Device.IsConnected == false))
        {
            Row(AddTile(_list, state.EmptyText, (g,w,h) =>
                Label(g, state.EmptyText, 10, 0, w-20, h, 14, Secondary)), 44);
            Row(AddTile(_list, T("OpenBluetooth"), (g,w,h) =>
                Label(g, T("OpenBluetooth"), 10, 0, w-20, h, 14, Accent, true),
                () => { Hide(); _bluetooth(); }), 40);
        }
        var offline = state.Devices.Where(d => d.Device.IsConnected == false).ToArray();
        if (offline.Length > 0)
        {
            var title = AppText.Format("OfflineCount", offline.Length);
            var more = AddTile(_list, title, (g,w,h) =>
            {
                Glyph(g, _expanded ? "\uE70E" : "\uE70D", 8, 0, 20, h, Secondary, 12);
                Label(g, title, 36, 0, w-40, h, 13, Secondary);
            }, () => { _expanded = !_expanded; UpdateState(_state, true); });
            more.Name = "offline";
            Row(more, 40);
            if (_expanded) foreach (var item in offline) Device(item);
        }
        int listHeight = Math.Min(Px(y), Math.Max(Px(60), Math.Min(Px(522), area.Height - Px(164))));
        int height = listHeight + Px(139);
        ClientSize = new Size(width, height);
        _header.SetBounds(Px(14), Px(8), width-Px(123), Px(64));
        _history.SetBounds(width-Px(106), Px(19), Px(42), Px(42));
        _options.SetBounds(width-Px(56), Px(19), Px(42), Px(42));
        _list.SetBounds(Px(14), Px(80), width-Px(28), listHeight);
        var rowWidth = _list.Width - (Px(y) > listHeight ? SystemInformation.VerticalScrollBarWidth : 0);
        foreach (Control c in _list.Controls) c.Width = rowWidth;
        _footer.SetBounds(Px(9), height-Px(54), width-Px(149), Px(44));
        _refresh.SetBounds(width-Px(134), height-Px(54), Px(120), Px(44));
        _destination = new Point(Math.Clamp(_anchor.X - width / 2, area.Left+Px(8), area.Right-width-Px(8)),
            _anchor.Y < area.Top + area.Height / 2 ? area.Top+Px(8) : area.Bottom-height-Px(8));
        Location = _destination;
        using var path = ConnectionToastRenderer.RoundedRectangle(new RectangleF(0,0,width,height), Px(17));
        var old = Region;
        Region = new Region(path);
        old?.Dispose();
        _list.ResumeLayout(true);
        ResumeLayout(true);
        if (focus is not null) _list.Controls[focus]?.Focus();
        _list.AutoScrollPosition = new Point(0, scroll);
        Invalidate(true);
    }

    private string CountText() => AppText.Format("ConnectedCount", _state.Devices.Count(d => d.Device.IsConnected == true));
    private static string Percent(int? value) => value is int n ? $"{n}%" : "—";

    private void HeaderAction(Graphics g, string glyph, int w, int h)
    {
        Fill(g, Sheet, 0, 0, w, h, 13);
        Glyph(g, glyph, 0, 0, w, h, Ink, 18);
    }

    private void DrawHeader(Graphics g, int w, int h)
    {
        Fill(g, _colors.Primary, 1, 10, 44, 44, 14);
        Glyph(g, "\uE702", 1, 10, 44, 44, Color.White, 24);
        Label(g, T("PanelTitle"), 56, 6, w-56, 28, 19, Ink, true);
        var connected = _state.Devices.Any(d => d.Device.IsConnected == true);
        Fill(g, connected ? _colors.Good : Secondary, 59, 42, 7, 7, 3);
        Label(g, CountText(), 71, 34, w-72, 22, 13, Secondary);
    }

    private static bool ShowCharging(PanelDevice item) =>
        !item.LastKnown && item.Device.IsConnected == true && item.Device.Components is { } parts &&
        (parts.LeftCharging.HasValue || parts.RightCharging.HasValue || parts.CaseCharging.HasValue);

    private static string ChargingText(bool? charging) => charging switch
    {
        true => T("Charging"), false => T("NotCharging"), _ => "—"
    };

    private Color LevelColor(int? value, int threshold) =>
        value is null || threshold < 0 ? Secondary : value <= threshold ? Low :
        value <= threshold + 20 ? _colors.Warm : _colors.Good;

    private void DrawDevice(Graphics g, int w, int h, PanelDevice item)
    {
        var device = item.Device;
        bool offline = device.IsConnected == false;
        var parts = offline ? null : device.Components;
        var top = item.StatusKey is null ? 0 : 21;
        var threshold = item.LastKnown ? -1 : item.Threshold ?? _state.Threshold;
        Fill(g, Sheet, 0, 0, w, h + (item.CanToggle ? 16 : 0), 16);
        if (item.StatusKey is { } status)
            Label(g, T(status), 14, 4, w-28, 19, 12, device.ReadFailed && !offline ? _colors.Warm : Secondary);
        if (item.Estimate is { } estimate)
            Label(g, estimate, 15, h-27, w-30, 20, 12, Accent, true, center: true);
        int line = offline ? 46 : 52;
        int xEnd = w - (_inspect is null ? 14 : 34);
        if (_inspect is not null) Glyph(g, "\uE76C", w-27, top, 16, line, Secondary, 11);
        Fill(g, offline ? Edge : _colors.Selected, 13, top+line/2-16, 32, 32, 10);
        Glyph(g, DeviceGlyph(device), 13, top, 32, line, offline ? Secondary : Accent, 18);
        if (parts is null)
        {
            var value = device.BatteryPercent;
            int labelWidth = value.HasValue ? 67 : offline ? 0 : 98;
            Label(g, item.Name, 55, top, xEnd-55-labelWidth, line, 15, offline ? Secondary : Ink, !offline);
            if (offline && value.HasValue)
                Label(g, Percent(value), xEnd-labelWidth, top, labelWidth, line, 16, Secondary, true, true);
            else if (!offline)
            {
                Label(g, value.HasValue ? Percent(value) : T("NoData"), xEnd-labelWidth, top, labelWidth, line,
                    value.HasValue ? 18 : 12, item.LastKnown || !value.HasValue ? Secondary :
                        value <= threshold ? Low : Ink, true, true);
                Meter(g, 16, top+52, w-32, value, threshold);
            }
            return;
        }
        var low = parts.LeftPercent <= threshold || parts.RightPercent <= threshold || parts.CasePercent <= threshold;
        Label(g, item.Name, 55, top, xEnd-55-(low ? 112 : 0), line, 15, Ink, true);
        if (low)
        {
            Fill(g, Color.FromArgb(28, Low), xEnd-108, top+14, 108, 24, 12);
            Label(g, T("LowLabel"), xEnd-108, top+14, 108, 24, 12, Low, true, center:true);
        }
        var width = (w-18)/3;
        void Part(int index, string key, int? value, bool? charging)
        {
            int x = 9 + width*index;
            int diameter = Math.Min(77, width-14);
            int y = top + 58;
            var rect = new RectangleF(x + (width-diameter)/2f, y, diameter, diameter);
            using var track = new Pen(Edge, 6);
            g.DrawEllipse(track, rect);
            var color = LevelColor(value, threshold);
            if (value > 0)
            {
                using var level = new Pen(color, 6) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(level, rect, -90, 3.6f*Math.Min(value.Value, 100));
            }
            Label(g, Percent(value), x, y, width, diameter, value == 100 ? 18 : 20,
                !value.HasValue || item.LastKnown ? Secondary : value <= threshold ? Low : Ink, true, center:true);
            Label(g, T(key), x, top+141, width, 23, 13, Ink, true, center:true);
            if (ShowCharging(item))
            {
                if (charging == true)
                {
                    Fill(g, _colors.Good, x+width/2+20, y+55, 22, 22, 11);
                    Glyph(g, "\uE945", x+width/2+20, y+55, 22, 22, Sheet, 13);
                }
                Label(g, ChargingText(charging), x, top+162, width, 20, 12,
                    charging == true ? _colors.Good : Secondary, charging == true, center:true);
            }
        }
        Part(0, "LeftBud", parts.LeftPercent, parts.LeftCharging);
        Part(1, "RightBud", parts.RightPercent, parts.RightCharging);
        Part(2, "BatteryCase", parts.CasePercent, parts.CaseCharging);
    }

    internal static string DeviceGlyph(BluetoothBatteryDevice device)
    {
        var text = (device.Name + " " + string.Join(" ", device.Categories)).ToLowerInvariant();
        if (text.Contains("mouse") || text.Contains("mx master")) return "\uE962";
        if (text.Contains("keyboard") || text.Contains("mx keys")) return "\uE765";
        if (text.Contains("controller") || text.Contains("gamepad") || text.Contains("dualsense")) return "\uE7FC";
        if (text.Contains("speaker")) return "\uE767";
        if (device.Components is not null || device.BluetoothClassMajor == 4 || text.Contains("head") ||
            text.Contains("buds") || text.Contains("airpods")) return "\uE7F6";
        return "\uE702";
    }

    private static string GameState(PanelDevice d) => T(d.Requested switch
    {
        true => "GamingModeEnabling", false => "GamingModeDisabling",
        _ => d.Gaming switch { true => "GamingModeShortOn", false => "GamingModeShortOff", _ => "GamingModeShortUnknown" }
    });

    private void DrawGaming(Graphics g, int w, int h, PanelDevice item)
    {
        Fill(g, Sheet, 0, -15, w, h+15, 13);
        Fill(g, Edge, 14, 0, w-28, 1, 0);
        Glyph(g, "\uE7FC", 10, 0, 28, h, Accent);
        Label(g, T("GamingMode"), 45, 0, w-162, h, 13, Ink);
        if (item.Requested.HasValue || item.Gaming is null)
            Label(g, GameState(item), w-114, 0, 100, h, 13, Accent, true, true);
        else
        {
            Fill(g, item.Gaming.Value ? _colors.Primary : Edge, w-58, 12, 42, 23, 11);
            Fill(g, Color.White, w-(item.Gaming.Value ? 36 : 55), 15, 17, 17, 8);
        }
    }

    private void Meter(Graphics g, int x, int y, int width, int? value, int threshold)
    {
        Fill(g, Edge, x, y, width, 5, 2);
        if (value is not > 0) return;
        var color = LevelColor(value, threshold);
        Fill(g, color, x, y, Math.Clamp(width*value.Value/100, 2, width), 5, 2);
    }

    private static void Fill(Graphics g, Color color, int x, int y, int w, int h, int radius)
    {
        using var brush = new SolidBrush(color);
        if (radius == 0) { g.FillRectangle(brush,x,y,w,h); return; }
        using var path = ConnectionToastRenderer.RoundedRectangle(new RectangleF(x,y,w,h), Math.Min(radius,w/2f));
        g.FillPath(brush,path);
    }

    private static void Glyph(Graphics g, string text, int x, int y, int w, int h, Color color, int size = 19) =>
        Label(g,text,x,y,w,h,size,color,icon:true);

    private static void Label(Graphics g, string text, int x, int y, int w, int h, int size, Color color,
        bool bold = false, bool right = false, bool icon = false, bool center = false)
    {
        using var font = new Font(icon ? "Segoe MDL2 Assets" : "Segoe UI", size,
            bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);
        using var format = new StringFormat { LineAlignment = StringAlignment.Center,
            Alignment = icon || center ? StringAlignment.Center : right ? StringAlignment.Far : StringAlignment.Near,
            FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
        g.DrawString(text, font, brush, new RectangleF(x,y,w,h), format);
    }

    private static Tile AddTile(Control parent, string name, Action<Graphics,int,int> draw, Action? click = null)
    {
        var tile = new Tile(draw, click is not null) { AccessibleName = name };
        if (click is not null) tile.Click += (_, _) => click();
        parent.Controls.Add(tile);
        return tile;
    }

    private sealed class Tile : Button
    {
        private readonly Action<Graphics,int,int> _draw;
        private bool _hover;
        public Tile(Action<Graphics,int,int> draw, bool interactive)
        {
            _draw = draw;
            TabStop = interactive;
            SetStyle(ControlStyles.Selectable, interactive);
            AccessibleRole = interactive ? AccessibleRole.PushButton : AccessibleRole.StaticText;
            if (interactive) Cursor = Cursors.Hand;
            FlatStyle = FlatStyle.Flat;
            DoubleBuffered = true;
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = TabStop; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var scale = DeviceDpi/96f;
            g.Clear(Parent!.BackColor);
            g.ScaleTransform(scale, scale);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            int w = (int)Math.Round(Width/scale), h = (int)Math.Round(Height/scale);
            _draw(g,w,h);
            if (_hover && Enabled && FindForm() is BatteryFlyout panel) Fill(g,Color.FromArgb(25, panel.Accent),0,0,w,h,9);
            if (Focused && ShowFocusCues) g.DrawRectangle(Pens.MediumPurple,1,1,w-3,h-3);
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != Keys.Escape) return base.ProcessCmdKey(ref msg, keyData);
        Hide();
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _motion.Dispose(); _tips.Dispose(); }
        base.Dispose(disposing);
    }
}

using BTChargeIndicator.Localization;
using BTChargeIndicator.Models;

namespace BTChargeIndicator.UI;

internal sealed class DesktopWidget : Form
{
    private readonly Panel _list = new() { AutoScroll = true };
    private readonly ToolTip _tips = new();
    private readonly Action<Point> _moved;
    private readonly Action<BluetoothBatteryDevice> _open;
    private readonly Button _pin, _hide;
    private readonly Font _icon = new("Segoe MDL2 Assets", 11);
    private readonly Font _title = new("Segoe UI", 11, FontStyle.Bold);
    private Point? _drag;
    private AppTheme _colors = new(false);
    private PanelDevice[] _rows = [];
    private string _empty = "";
    private bool _compact;
    private int _dpi;
    private int S(int n) => LogicalToDeviceUnits(n);
    protected override bool ShowWithoutActivation => true;

    public DesktopWidget(Action hide, Action pin, Action<Point> moved, Action<BluetoothBatteryDevice> open)
    {
        _open = open;
        _moved = moved;
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        Text = "BT Charge Indicator";
        Controls.Add(_list);
        _pin = ActionButton("\uE718", "WidgetPin", pin);
        _hide = ActionButton("\uE711", "HideWidget", hide);
        _tips.SetToolTip(this, AppText.Get("WidgetDrag"));
        FormClosing += (_, e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            hide();
        };
        MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || e.Y >= S(48)) return;
            _drag = e.Location;
            Capture = true;
        };
        MouseMove += (_, _) =>
        {
            if (_drag is Point anchor && Capture) Location = Point.Subtract(Cursor.Position, (Size)anchor);
        };
        MouseUp += (_, _) =>
        {
            if (!_drag.HasValue) return;
            _drag = null;
            Capture = false;
            Place(Location);
            _moved(Location);
        };
    }

    private Button ActionButton(string glyph, string label, Action action)
    {
        var b = new Button { Text = glyph, Font = _icon, FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand, AccessibleName = AppText.Get(label) };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (_, _) => action();
        _tips.SetToolTip(b, b.AccessibleName);
        Controls.Add(b);
        return b;
    }

    internal static Point Fit(Point point, Size size, Rectangle bounds) =>
        new(Math.Clamp(point.X, bounds.Left, Math.Max(bounds.Left, bounds.Right - size.Width)),
            Math.Clamp(point.Y, bounds.Top, Math.Max(bounds.Top, bounds.Bottom - size.Height)));

    public void Place(Point? saved)
    {
        var area = saved.HasValue ? Screen.FromPoint(saved.Value).WorkingArea : Screen.PrimaryScreen!.WorkingArea;
        Location = Fit(saved ?? new Point(area.Right - Width - S(24), area.Top + S(24)), Size, area);
    }

    public void Present(PanelState state, bool pinned, bool compact, Point? location)
    {
        if (!IsHandleCreated)
        {
            if (location.HasValue) Location = location.Value;
            _ = Handle;
        }
        var rows = state.Devices.Where(d => d.Device.IsConnected == true).ToArray();
        var theme = AppTheme.Resolve(state.Theme);
        if (TopMost != pinned) TopMost = pinned;
        _pin.BackColor = pinned ? theme.Selected : theme.Background;
        _pin.ForeColor = pinned ? theme.Accent : theme.Muted;
        _pin.AccessibleDescription = AppText.Get(pinned ? "GamingModeShortOn" : "GamingModeShortOff");
        _pin.Text = pinned ? "\uE77A" : "\uE718";
        if (_dpi != DeviceDpi || theme != _colors || _compact != compact ||
            !_rows.SequenceEqual(rows) || _empty != state.EmptyText)
        {
            _dpi = DeviceDpi;
            _colors = theme;
            _compact = compact;
            _empty = state.EmptyText;
            _rows = rows;
            BackColor = _hide.BackColor = theme.Background;
            _hide.ForeColor = theme.Muted;
            _pin.FlatAppearance.MouseOverBackColor = _hide.FlatAppearance.MouseOverBackColor = theme.Selected;
            int width = S(compact ? 285 : 330);
            int rowHeight = S(compact ? 43 : 70);
            int listHeight = Math.Min(6, Math.Max(1, rows.Length)) * rowHeight;
            ClientSize = new Size(width, S(56) + listHeight);
            _hide.SetBounds(width-S(39),S(9),S(30),S(30));
            _pin.SetBounds(width-S(71),S(9),S(30),S(30));
            _list.SetBounds(S(9),S(48),width-S(18),listHeight);
            using var path = ConnectionToastRenderer.RoundedRectangle(new RectangleF(0,0,Width,Height),S(16));
            var previous = Region;
            Region = new Region(path);
            previous?.Dispose();
            int scroll = -_list.AutoScrollPosition.Y;
            _list.SuspendLayout();
            _list.AutoScrollPosition = Point.Empty;
            while (_list.Controls.Count != 0) _list.Controls[0].Dispose();
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                var button = new ReadingButton(row, theme, compact, state.Threshold)
                {
                    Bounds = new Rectangle(0, i*rowHeight, _list.Width -
                        (rows.Length > 6 ? SystemInformation.VerticalScrollBarWidth : 0), rowHeight-S(5))
                };
                button.Click += (_, _) => _open(row.Device);
                _list.Controls.Add(button);
            }
            if (rows.Length == 0)
                _list.Controls.Add(new Label { Text = _empty, ForeColor = theme.Muted,
                    Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter });
            _list.ResumeLayout(true);
            _list.AutoScrollPosition = new Point(0, scroll);
            Invalidate(true);
        }
        if (!_drag.HasValue) Place(location);
        if (!Visible) Show();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Surface.Text(e.Graphics, AppText.Get("PanelTitle"), _title,
            new Rectangle(S(13),0,Width-S(89),S(48)), _colors.Text);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _tips.Dispose(); _title.Dispose(); _icon.Dispose(); }
        base.Dispose(disposing);
    }

    private sealed class ReadingButton : Button
    {
        private readonly PanelDevice _row;
        private readonly AppTheme _theme;
        private readonly bool _compact;
        private readonly int _limit;
        private readonly string _details;

        public ReadingButton(PanelDevice row, AppTheme theme, bool compact, int threshold)
        {
            _row = row;
            _theme = theme;
            _compact = compact;
            _limit = row.Threshold ?? threshold;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            FlatStyle = FlatStyle.Flat;
            string Part(string key, int? level, bool? charging) =>
                $"{AppText.Get(key)} {Percent(level)}{(!row.LastKnown && charging == true ? "↑" : "")}";
            var d = row.Device;
            _details = row.StatusKey is { } status ? AppText.Get(status) : d.Components is { } parts
                ? string.Join("   ", Part("LeftShort", parts.LeftPercent, parts.LeftCharging),
                    Part("RightShort", parts.RightPercent, parts.RightCharging),
                    Part("CaseShort", parts.CasePercent, parts.CaseCharging))
                : row.Estimate ?? TrayToolTip.SourceName(d.BatterySource) ?? AppText.Get(d.BatteryPercent.HasValue ? "Connected" : "NoData");
            AccessibleName = $"{row.Name}, {Percent(d.BatteryPercent)}, {_details}";
        }

        private static string Percent(int? n) => n is int value ? $"{value}%" : "—";
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int Px(int n) => LogicalToDeviceUnits(n);
            g.Clear(_theme.Background);
            Surface.Fill(g, _theme.Surface, ClientRectangle, Px(10));
            var level = _row.Device.BatteryPercent;
            var color = _row.LastKnown || level is null ? _theme.Muted : level <= _limit ? _theme.Low :
                level <= _limit + 20 ? _theme.Warm : _theme.Good;
            using var glyph = new Font("Segoe MDL2 Assets", 12);
            using var name = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            Surface.Text(g, BatteryFlyout.DeviceGlyph(_row.Device), glyph, new(Px(8),0,Px(30),Height), _theme.Accent);
            int lineHeight = _compact ? Height : Px(28);
            Surface.Text(g, _row.Name, name, new(Px(39),0,Width-Px(114),lineHeight), _theme.Text);
            Surface.Text(g, (_row.LastKnown ? "~" : "") + Percent(level), name,
                new(Width-Px(76),0,Px(65),lineHeight), color, true);
            if (!_compact)
            {
                Surface.Text(g, _details, Font, new(Px(39),Px(25),Width-Px(48),Px(22)), _theme.Muted);
                int width = Width-Px(53);
                Surface.Fill(g,_theme.Line,new Rectangle(Px(41),Height-Px(11),width,Px(4)),Px(2));
                if (level is > 0) Surface.Fill(g,color,new Rectangle(Px(41),Height-Px(11),
                    Math.Max(Px(4),width*level.Value/100),Px(4)),Px(2));
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle,-4,-4));
        }
    }
}

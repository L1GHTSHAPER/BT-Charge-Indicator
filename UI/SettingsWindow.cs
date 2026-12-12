using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using BTChargeIndicator.Localization;
using BTChargeIndicator.Settings;

namespace BTChargeIndicator.UI;

internal sealed class SettingsWindow : Form
{
    private readonly List<(FlowLayoutPanel Page, SurfaceButton Button)> _pages = [];
    private readonly Label _title = new() { Bounds = new(246,19,547,41), TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label _subtitle = new() { Bounds = new(248,60,550,23) };
    private readonly SurfaceButton _close;
    private readonly Icon _icon = AppBranding.CreateIcon();
    private readonly Font _titleFont = new("Segoe UI", 19, FontStyle.Bold);
    private readonly Font _bodyFont = new("Segoe UI", 10);
    private readonly Font _brandFont = new("Segoe UI", 11, FontStyle.Bold);
    private readonly Func<PanelTheme> _theme;
    private AppTheme _colors;
    public int ActivePage { get; private set; }
    public const int RowWidth = 546;
    public const int PairWidth = (RowWidth - 6) / 2;
    internal static FlowLayoutPanel Pair() => new()
    {
        Size = new Size(RowWidth + 6, 51), Margin = new Padding(0, 6, 0, 0), WrapContents = false
    };

    internal static void Section(Control parent, string key)
    {
        parent.Controls.Add(new SectionLabel { Text = AppText.Get(key) });
    }

    public SettingsWindow(Func<PanelTheme> theme)
    {
        _theme = theme;
        _colors = AppTheme.Resolve(theme());
        SuspendLayout();
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96,96);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        DoubleBuffered = true;
        ClientSize = new Size(824, 612);
        Icon = _icon;
        Text = AppText.Get("AppSettings") + " · BT Charge Indicator";
        Font = _bodyFont;
        _title.Font = _titleFont;
        Controls.Add(_title);
        Controls.Add(_subtitle);
        _close = new SurfaceButton { Text = AppText.Get("Close"), Bounds = new(16,550,188,42),
            Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
        _close.Click += (_, _) => Close();
        Controls.Add(_close);
        CancelButton = _close;
        Activated += (_, _) => ApplyTheme();
    }

    public FlowLayoutPanel AddPage(string key, string glyph)
    {
        var index = _pages.Count;
        var page = new FlowLayoutPanel
        {
            Bounds = new Rectangle(245, 88, 576, 506), AutoScroll = true, WrapContents = false,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Bottom,
            FlowDirection = FlowDirection.TopDown, Visible = false, Name = key, TabIndex = 10 + index
        };
        var button = new SurfaceButton
        {
            Text = AppText.Get(key), Glyph = glyph, Bounds = new(14,101+index*52,192,46), TabIndex = index
        };
        button.Click += (_, _) => SelectPage(index);
        _pages.Add((page, button));
        Controls.AddRange([button,page]);
        return page;
    }

    public void SelectPage(int index)
    {
        ActivePage = index;
        for (var i=0; i<_pages.Count; i++)
        {
            var (page, button) = _pages[i];
            button.Selected = i == index;
            button.Invalidate();
            page.Visible = i == index;
            if (i == index)
            {
                _title.Text = button.Text;
                _subtitle.Text = AppText.Get(page.Name + "Subtitle");
            }
        }
    }

    public void Finish(int index)
    {
        foreach (var (page, _) in _pages)
            Surface.GroupRows(page);
        SelectPage(index);
        ApplyTheme();
        ResumeLayout(true);
    }

    public void ApplyTheme()
    {
        _colors = AppTheme.Resolve(_theme());
        BackColor = _colors.Background;
        ForeColor = _colors.Text;
        void PaintChildren(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                child.BackColor = _colors.Background;
                child.ForeColor = child is Label && child != _title ? _colors.Muted : _colors.Text;
                if (child is SurfaceButton b) b.Colors = _colors;
                if (child is SwitchRow toggle) toggle.Colors = _colors;
                if (child is HistoryChart chart) chart.Colors = _colors;
                if (child is SectionLabel heading) heading.ForeColor = _colors.Text;
                PaintChildren(child);
            }
        }
        PaintChildren(this);
        if (IsHandleCreated) ApplyCaption();
        Invalidate(true);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    private void ApplyCaption()
    {
        var dark = _colors.Dark ? 1 : 0;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyCaption();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        int available = Screen.FromControl(this).WorkingArea.Height - (Height - ClientSize.Height) - 14;
        if (available > 0 && available < ClientSize.Height)
        {
            ClientSize = new Size(ClientSize.Width, available);
            CenterToScreen();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int S(int value) => (int)Math.Round(value * _title.Left / 246d);
        var g = e.Graphics;
        using var sidebar = new SolidBrush(_colors.Surface);
        g.FillRectangle(sidebar, 0, 0, S(220), Height);
        using var line = new Pen(_colors.Line);
        g.DrawLine(line, S(220), 0, S(220), Height);
        g.DrawLine(line, S(18), S(83), S(202), S(83));
        g.DrawIcon(_icon,new Rectangle(S(20), S(23), S(40), S(40)));
        TextRenderer.DrawText(g,"BT Charge",_brandFont,new Point(S(67),S(18)),_colors.Text);
        TextRenderer.DrawText(g,"Indicator",Font,new Point(S(68),S(42)),_colors.Muted);
        if (_close.Top > S(415))
            Surface.Text(g, "v" + typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3),
                Font, new Rectangle(S(24), _close.Top-S(35),S(160),S(24)),_colors.Muted);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { _icon.Dispose(); _bodyFont.Dispose(); _brandFont.Dispose(); _titleFont.Dispose(); }
    }
}

internal sealed class SectionLabel : Label
{
    private readonly Font _bold = new("Segoe UI", 10, FontStyle.Bold);

    public SectionLabel()
    {
        Size = new Size(SettingsWindow.RowWidth, 36);
        Margin = new Padding(3, 4, 3, 0);
        Font = _bold;
        TextAlign = ContentAlignment.MiddleLeft;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _bold.Dispose();
    }
}

[Flags]
internal enum JoinEdge { None = 0, Top = 1, Bottom = 2 }

internal static class Surface
{
    public static void GroupRows(FlowLayoutPanel page)
    {
        bool Row(int i) => i >= 0 && i < page.Controls.Count && page.Controls[i] is ChoiceRow or SwitchRow;
        for (int i = 0; i < page.Controls.Count; i++)
        {
            if (!Row(i)) continue;
            var edge = (Row(i-1) ? JoinEdge.Top : 0) | (Row(i+1) ? JoinEdge.Bottom : 0);
            var row = page.Controls[i];
            row.Margin = new Padding(3, 0, 3, 1);
            if (row is SwitchRow toggle) toggle.Join = edge;
            if (row is ChoiceRow choice) choice.Join = edge;
        }
    }

    public static void Row(Graphics graphics, Rectangle bounds, int radius, Color fill, JoinEdge edge)
    {
        if ((edge & JoinEdge.Top) != 0) { bounds.Y -= radius; bounds.Height += radius; }
        if ((edge & JoinEdge.Bottom) != 0) bounds.Height += radius;
        Fill(graphics, fill, bounds, radius);
    }

    public static void Fill(Graphics g, Color color, RectangleF rect, float radius)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = ConnectionToastRenderer.RoundedRectangle(rect, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    public static void Text(Graphics g, string text, Font font, Rectangle bounds, Color color, bool right = false) =>
        TextRenderer.DrawText(g, text, font, bounds, color, TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | (right ? TextFormatFlags.Right : TextFormatFlags.Left));
}

internal class SurfaceButton : Button
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal AppTheme Colors { get; set; } = new(false);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string? Glyph { get; init; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Selected { get; set; }
    protected virtual string? Value => null;
    internal JoinEdge Join;
    private bool _hover;

    public SurfaceButton()
    {
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        Size = new Size(SettingsWindow.RowWidth, 45);
        Margin = new Padding(3, 3, 3, 3);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int S(int n) => LogicalToDeviceUnits(n);
        var nav = Glyph != null;
        var color = !Enabled ? Colors.Muted : Selected || !nav && Value is null ? Colors.Accent : Colors.Text;
        g.Clear(nav || Parent is SettingsWindow ? Colors.Surface : Colors.Background);
        Surface.Row(g, ClientRectangle, S(12), Selected || _hover && Enabled ? Colors.Selected :
            Parent is SettingsWindow && !nav ? Colors.Background : Colors.Surface, Join);
        using var symbol = new Font("Segoe MDL2 Assets", 11);
        if (nav)
        {
            if (Selected) Surface.Fill(g, Colors.Accent, new Rectangle(S(1), S(12), S(3), Height-S(24)), S(1));
            Surface.Text(g, Glyph!, symbol, new Rectangle(S(11),0,S(25),Height), color);
        }
        if (Parent is SettingsWindow && !nav)
        {
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, color, TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle,-5,-5));
            return;
        }
        int x = S(nav ? 44 : 16);
        Surface.Text(g, Text, Font, new Rectangle(x,0,Width-x-S(Value is null ? 12 : 262),Height), color);
        if (Value is null && !nav && Parent is FlowLayoutPanel { FlowDirection: FlowDirection.TopDown })
            Surface.Text(g, "\uE76C", symbol, new Rectangle(Width-S(32), 0, S(24), Height), Colors.Muted);
        if (Value is { } value)
        {
            var pill = Math.Clamp(TextRenderer.MeasureText(value, Font).Width + S(42), S(85), S(257));
            Surface.Fill(g, Colors.Background, new Rectangle(Width-S(10)-pill, S(7), pill, Height-S(14)), S(8));
            Surface.Text(g, value, Font, new Rectangle(Width-S(8)-pill,0,pill-S(35),Height), Enabled ? Colors.Accent : Colors.Muted, true);
            Surface.Text(g, "\uE70D", symbol, new Rectangle(Width-S(36),0,S(24),Height), Colors.Muted);
        }
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle,-5,-5));
    }
}

internal sealed class ChoiceRow : SurfaceButton
{
    private readonly ContextMenuStrip _menu = new();
    private int _index = -1;
    public List<string> Items { get; } = [];
    public event EventHandler? SelectionChangeCommitted;
    public bool DroppedDown => _menu.Visible;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int SelectedIndex
    {
        get => _index;
        set { _index = value; AccessibleDescription = Value; Invalidate(); }
    }
    protected override string Value => _index >= 0 && _index < Items.Count ? Items[_index] : "—";

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (Items.Count == 0) return;
        while (_menu.Items.Count > 0) _menu.Items[0].Dispose();
        _menu.MinimumSize = new Size(LogicalToDeviceUnits(226), 0);
        for (int i = 0; i < Items.Count; i++)
        {
            int index = i;
            var option = new ToolStripMenuItem(Items[i].Replace("&","&&")) { Checked = i == _index };
            option.Click += (_, _) =>
            {
                SelectedIndex = index;
                SelectionChangeCommitted?.Invoke(this, EventArgs.Empty);
            };
            _menu.Items.Add(option);
        }
        Colors.ApplyMenu(_menu);
        _menu.Show(this, new Point(Width - LogicalToDeviceUnits(252), Height));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _menu.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class SwitchRow : CheckBox
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal AppTheme Colors { get; set; } = new(false);
    internal JoinEdge Join;
    public SwitchRow()
    {
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        AutoSize = false;
        Size = new Size(SettingsWindow.RowWidth, 45);
        Margin = new Padding(3, 3, 3, 3);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int S(int n) => LogicalToDeviceUnits(n);
        g.Clear(Colors.Background);
        Surface.Row(g, ClientRectangle, S(12), Colors.Surface, Join);
        Surface.Text(g, Text, Font, new Rectangle(S(16),0,Width-S(84),Height), Enabled ? Colors.Text : Colors.Muted);
        var x = Width-S(56);
        int y = (Height-S(22))/2;
        Surface.Fill(g, Enabled && Checked ? Colors.Primary : Colors.Line,
            new Rectangle(x,y,S(42),S(22)),S(11));
        using var thumb = new SolidBrush(Checked || Colors.Dark ? Color.White : Colors.Muted);
        g.FillEllipse(thumb, x+S(Checked ? 23 : 3), y+S(3), S(16), S(16));
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle,-5,-5));
    }
}

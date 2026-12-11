using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using BTChargeIndicator.Localization;
using BTChargeIndicator.Settings;

namespace BTChargeIndicator.UI;

internal sealed class SettingsWindow : Form
{
    private readonly List<(FlowLayoutPanel Page, SurfaceButton Button)> _pages = [];
    private readonly Label _title = new() { Bounds = new(224,24,494,40) };
    private readonly Icon _icon = AppBranding.CreateIcon();
    private readonly Font _titleFont = new("Segoe UI", 16, FontStyle.Bold);
    private readonly Font _bodyFont = new("Segoe UI", 10);
    private readonly Font _brandFont = new("Segoe UI", 11, FontStyle.Bold);
    private readonly Func<PanelTheme> _theme;
    private AppTheme _colors;
    public int ActivePage { get; private set; }
    public const int RowWidth = 488;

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
        ClientSize = new Size(756, 506);
        Icon = _icon;
        Text = AppText.Get("AppSettings") + " · BT Charge Indicator";
        Font = _bodyFont;
        _title.Font = _titleFont;
        Controls.Add(_title);
        var close = new SurfaceButton { Text = AppText.Get("Close"), Bounds = new(18,444,166,40) };
        close.Click += (_, _) => Close();
        Controls.Add(close);
        CancelButton = close;
        Activated += (_, _) => ApplyTheme();
    }

    public FlowLayoutPanel AddPage(string key, string glyph)
    {
        var index = _pages.Count;
        var page = new FlowLayoutPanel
        {
            Bounds = new Rectangle(222, 78, 530, 412), AutoScroll = true, WrapContents = false,
            FlowDirection = FlowDirection.TopDown, Visible = false, Name = key, TabIndex = 10 + index
        };
        var button = new SurfaceButton
        {
            Text = AppText.Get(key), Glyph = glyph, Bounds = new(13,92+index*49,176,44), TabIndex = index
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
            if (i == index) _title.Text = button.Text;
        }
    }

    public void Finish(int index)
    {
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

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int S(int value) => (int)Math.Round(value * _title.Left / 224d);
        var g = e.Graphics;
        using var sidebar = new SolidBrush(_colors.Surface);
        g.FillRectangle(sidebar, 0, 0, S(202), Height);
        g.DrawIcon(_icon,new Rectangle(S(20), S(27), S(34), S(34)));
        TextRenderer.DrawText(g,"BT Charge",_brandFont,new Point(S(62),S(23)),_colors.Text);
        TextRenderer.DrawText(g,"Indicator",Font,new Point(S(62),S(45)),_colors.Muted);
        TextRenderer.DrawText(g,"v" + typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3),
            Font,new Point(S(25),S(411)),_colors.Muted);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { _icon.Dispose(); _bodyFont.Dispose(); _brandFont.Dispose(); _titleFont.Dispose(); }
    }
}

internal static class Surface
{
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
    private bool _hover;

    public SurfaceButton()
    {
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        Size = new Size(SettingsWindow.RowWidth, 46);
        Margin = new Padding(3,3,3,5);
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
        Surface.Fill(g, Selected || _hover && Enabled ? Colors.Selected :
            Parent is SettingsWindow && !nav ? Colors.Background : Colors.Surface, ClientRectangle, S(11));
        using var symbol = new Font("Segoe MDL2 Assets", 11);
        if (nav)
        {
            if (Selected) Surface.Fill(g, Colors.Accent, new Rectangle(S(1), S(12), S(3), Height-S(24)), S(1));
            Surface.Text(g, Glyph!, symbol, new Rectangle(S(11),0,S(25),Height), color);
        }
        int x = S(nav ? 40 : 14);
        Surface.Text(g, Text, Font, new Rectangle(x,0,Width-x-S(Value is null ? 12 : 262),Height), color);
        if (Value is { } value)
        {
            Surface.Text(g, value, Font, new Rectangle(Width-S(264),0,S(226),Height), Enabled ? Colors.Accent : Colors.Muted, true);
            Surface.Text(g, "\uE70D", symbol, new Rectangle(Width-S(31),0,S(26),Height), Colors.Muted);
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
    public SwitchRow()
    {
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        AutoSize = false;
        Size = new Size(SettingsWindow.RowWidth, 46);
        Margin = new Padding(3,3,3,5);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int S(int n) => LogicalToDeviceUnits(n);
        g.Clear(Colors.Background);
        Surface.Fill(g, Colors.Surface, ClientRectangle, S(11));
        Surface.Text(g, Text, Font, new Rectangle(S(14),0,Width-S(80),Height), Enabled ? Colors.Text : Colors.Muted);
        var x = Width-S(54);
        int y = (Height-S(22))/2;
        Surface.Fill(g, Enabled ? Checked ? Colors.Accent : Colors.Muted : Colors.Line,
            new Rectangle(x,y,S(38),S(22)),S(11));
        using var thumb = new SolidBrush(Colors.Surface);
        g.FillEllipse(thumb, x+S(Checked ? 20 : 4), y+S(4), S(14), S(14));
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle,-5,-5));
    }
}

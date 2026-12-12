using System.ComponentModel;
using System.Drawing.Drawing2D;
using BTChargeIndicator.Localization;
using BTChargeIndicator.Services;

namespace BTChargeIndicator.UI;

internal sealed class HistoryChart : Control
{
    private readonly ToolTip _tip = new();
    private ChargeSample[] _samples = [];
    internal IReadOnlyList<ChargeSample> VisibleSamples => _samples;
    private DateTimeOffset _start;
    private TimeSpan _span;
    private string? _estimate;
    private ChargeSample? _hover;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal AppTheme Colors { get; set; } = new(false);

    public HistoryChart()
    {
        DoubleBuffered = true;
        Size = new Size(SettingsWindow.RowWidth, 282);
        AccessibleRole = AccessibleRole.Graphic;
    }

    public void SetData(IReadOnlyList<ChargeSample> samples, DateTimeOffset now, TimeSpan span, string? estimate)
    {
        _start = now - span;
        _span = span;
        _samples = samples.Where(s => s.Time >= _start && s.Time <= now).ToArray();
        _estimate = estimate;
        AccessibleName = AppText.Get("History") + " · " + (estimate ?? AppText.Get("EstimatePending")) +
            (_samples.Length > 0 ? " · " + Describe(_samples[^1]) : " · " + AppText.Get("EmptyHistory"));
        _hover = null;
        _tip.Hide(this);
        Invalidate();
    }

    private static string Describe(ChargeSample sample)
    {
        var values = new List<string>();
        void Part(string name, int? n)
        {
            if (n.HasValue) values.Add($"{AppText.Get(name)} {n}%");
        }
        if (sample.Parts is { } p)
        {
            Part("LeftBud", p.LeftPercent);
            Part("RightBud", p.RightPercent);
            Part("BatteryCase", p.CasePercent);
        }
        else values.Add(sample.Level + "%");
        return sample.Time.ToLocalTime().ToString("dd MMM HH:mm", AppText.Culture) + " · " + string.Join(" · ", values);
    }

    private float X(ChargeSample sample) => 53 + 407 * (float)((sample.Time-_start) / _span);
    private static float Y(int n) => 203 - 1.17f*n;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        float x = e.X * 488f / Width;
        var nearest = _samples.MinBy(s => Math.Abs(X(s)-x));
        if (nearest is not null && Math.Abs(X(nearest)-x) > 20) nearest = null;
        if (_hover == nearest) return;
        _hover = nearest;
        _tip.Hide(this);
        if (nearest is not null) _tip.Show(Describe(nearest), this, e.X+10, e.Y+16, 5500);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _tip.Hide(this);
        _hover = null;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.ScaleTransform(Width/488f,Height/282f);
        g.Clear(Colors.Background);
        Surface.Fill(g,Colors.Surface,new Rectangle(0,0,488,282),13);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        void TextAt(string text, int x, int y, int size, Color color, bool bold = false)
        {
            using var font = new Font("Segoe UI",size,bold ? FontStyle.Bold : FontStyle.Regular,GraphicsUnit.Pixel);
            using var brush = new SolidBrush(color);
            g.DrawString(text,font,brush,x,y);
        }
        TextAt(AppText.Get("Forecast"),18,13,13,Colors.Muted);
        if (_samples.Length == 0)
        {
            TextAt("—",18,34,21,Colors.Text);
            TextAt(AppText.Get("EmptyHistory"),18,122,14,Colors.Text,true);
            TextAt(AppText.Get("HistoryStart"),18,149,13,Colors.Muted);
        }
        else
        {
            TextAt(_estimate ?? AppText.Get("EstimatePending"),18,36,_estimate is null ? 13 : 19,
                _estimate is null ? Colors.Muted : Colors.Accent, _estimate is not null);
            using var line = new Pen(Colors.Line);
            foreach (var charge in new[] { 100, 75, 50, 25, 0 })
            {
                g.DrawLine(line,53,Y(charge),460,Y(charge));
                TextAt(charge+"%",10,(int)Y(charge)-8,11,Colors.Muted);
            }
            for (int i=0;i<=4;i++)
            {
                var local = (_start + _span*(i/4d)).ToLocalTime();
                TextAt(local.ToString(_span.TotalDays > 1 ? "dd.MM" : "HH:mm"),36+i*102,211,11,Colors.Muted);
            }
            if (_hover != null) g.DrawLine(line,X(_hover),80,X(_hover),206);
            int legend = 19;
            void Plot(string key, Color color, Func<ChargeSample, int?> level, DashStyle dash)
            {
                using var pen = new Pen(color,2.2f) { DashStyle = dash, LineJoin = LineJoin.Round };
                using var dot = new SolidBrush(color);
                PointF? previous = null;
                var seen = false;
                foreach (var sample in _samples)
                {
                    if (level(sample) is not int n) { previous = null; continue; }
                    var point = new PointF(X(sample),Y(n));
                    if (!sample.Start && previous.HasValue) g.DrawLine(pen,previous.Value,point);
                    var radius = _hover == sample ? 4 : 2;
                    g.FillEllipse(dot,point.X-radius,point.Y-radius,2*radius,2*radius);
                    previous = point;
                    seen = true;
                }
                if (!seen) return;
                g.DrawLine(pen,legend,248,legend+20,248);
                TextAt(AppText.Get(key),legend+25,239,12,Colors.Text);
                legend += 110;
            }
            Plot("Level",Colors.Accent,s => s.Parts is null ? s.Level : null,DashStyle.Solid);
            Plot("LeftBud",Colors.Accent,s => s.Parts?.LeftPercent,DashStyle.Solid);
            Plot("RightBud",Colors.Dark ? Color.Turquoise : Color.Teal,s => s.Parts?.RightPercent,DashStyle.Dash);
            Plot("BatteryCase",Colors.Dark ? Color.SandyBrown : Color.Chocolate,s => s.Parts?.CasePercent,DashStyle.Dot);
        }
        TextAt(AppText.Get("LogRetention"),18,261,11,Colors.Muted);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }
}

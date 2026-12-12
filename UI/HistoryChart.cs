using System.ComponentModel;
using System.Drawing.Drawing2D;
using BTChargeIndicator.Localization;
using BTChargeIndicator.Services;

namespace BTChargeIndicator.UI;

internal enum GraphMode { All, Discharge, Charge }

internal sealed class HistoryChart : Control
{
    private readonly ToolTip _tip = new();
    private ChargeSample[] _samples = [];
    internal IReadOnlyList<ChargeSample> VisibleSamples => _samples;
    private DateTimeOffset _start;
    private TimeSpan _span;
    private string? _estimate;
    private ChargeSample? _hover;
    private GraphMode _mode;
    private bool _chargingForecast;
    private BatteryStats _stats;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal AppTheme Colors { get; set; } = new(false);

    public HistoryChart()
    {
        DoubleBuffered = true;
        Size = new Size(SettingsWindow.RowWidth, 342);
        AccessibleRole = AccessibleRole.Graphic;
    }

    public void SetData(IReadOnlyList<ChargeSample> samples, DateTimeOffset now, TimeSpan span, string? estimate, GraphMode mode = GraphMode.All, bool chargingForecast = false)
    {
        _start = now - span;
        _span = span;
        _samples = samples.Where(s => s.Time >= _start && s.Time <= now).ToArray();
        _estimate = estimate;
        _mode = mode;
        _chargingForecast = chargingForecast;
        _stats = BatteryStats.Calculate(_samples);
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
    private static float Y(int n) => 263 - 1.17f*n;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        float x = e.X * 488f / Width;
        int lo = 0, hi = _samples.Length;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (X(_samples[mid]) < x) lo = mid + 1;
            else hi = mid;
        }
        var nearest = lo < _samples.Length ? _samples[lo] : null;
        if (lo > 0 && (nearest is null || x - X(_samples[lo-1]) < X(nearest) - x)) nearest = _samples[lo-1];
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
        g.ScaleTransform(Width/488f,Height/342f);
        g.Clear(Colors.Background);
        Surface.Fill(g,Colors.Surface,new Rectangle(0,0,488,342),13);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        void TextAt(string text, int x, int y, int size, Color color, bool bold = false)
        {
            using var font = new Font("Segoe UI",size,bold ? FontStyle.Bold : FontStyle.Regular,GraphicsUnit.Pixel);
            using var brush = new SolidBrush(color);
            g.DrawString(text,font,brush,x,y);
        }
        TextAt(AppText.Get(_chargingForecast ? "ForecastCharging" : "Forecast"),18,13,13,Colors.Muted);
        if (_samples.Length == 0)
        {
            TextAt("—",18,34,21,Colors.Text);
            TextAt(AppText.Get("EmptyHistory"),18,122,14,Colors.Text,true);
            TextAt(AppText.Get("HistoryStart"),18,149,13,Colors.Muted);
        }
        else
        {
            TextAt(_estimate ?? AppText.Get("EstimatePending"),18,36,_estimate is null ? 12 : 19,
                _estimate is null ? Colors.Muted : Colors.Accent, _estimate is not null);
            string Rate(double? value) => value.HasValue ? AppText.Format("RateValue", value.Value) : "—";
            void Metric(int i, string key, string value)
            {
                TextAt(AppText.Get(key), 17 + i * 115, 76, 11, Colors.Muted);
                TextAt(value, 17 + i * 115, 95, 15, Colors.Text, true);
            }
            using var line = new Pen(Colors.Line);
            g.DrawLine(line, 18, 67, 470, 67);
            Metric(0, "DrainRate", Rate(_stats.Drain));
            Metric(1, "ObservedRun", _stats.LastRun is { } duration ?
                AppText.Format("RunValue", (int)duration.TotalHours, duration.Minutes) : "—");
            Metric(2, "LeftRate", Rate(_stats.Left));
            Metric(3, "RightRate", Rate(_stats.Right));
            foreach (var charge in new[] { 100, 75, 50, 25, 0 })
            {
                g.DrawLine(line,53,Y(charge),460,Y(charge));
                TextAt(charge+"%",10,(int)Y(charge)-8,11,Colors.Muted);
            }
            for (int i=0;i<=4;i++)
            {
                var local = (_start + _span*(i/4d)).ToLocalTime();
                TextAt(local.ToString(_span.TotalDays > 1 ? "dd.MM" : "HH:mm"),36+i*102,271,11,Colors.Muted);
            }
            if (_hover != null) g.DrawLine(line,X(_hover),140,X(_hover),266);
            int legend = 19;
            void Plot(string key, Color color, Func<ChargeSample, int?> level, DashStyle dash)
            {
                using var pen = new Pen(color,2.2f) { DashStyle = dash, LineJoin = LineJoin.Round };
                using var dot = new SolidBrush(color);
                ChargeSample? prior = null;
                int? previous = null;
                var seen = false;
                PointF? lastDrawn = null;
                foreach (var sample in _samples)
                {
                    if (level(sample) is not int n) { previous = null; prior = null; continue; }
                    var point = new PointF(X(sample),Y(n));
                    bool link = prior is not null && previous.HasValue && BatteryStats.Linked(prior, sample) &&
                        (_mode == GraphMode.All || (_mode == GraphMode.Charge ? n > previous : n < previous));
                    if (link)
                    {
                        var start = lastDrawn ?? new PointF(X(prior!), Y(previous!.Value));
                        if (Math.Abs(start.X - point.X) >= 1 || start.Y != point.Y || _hover == sample)
                        {
                            g.DrawLine(pen, start, point);
                            lastDrawn = point;
                        }
                    }
                    else lastDrawn = null;
                    if (_mode == GraphMode.All || link)
                    {
                        if (_samples.Length < 500 || _hover == sample || !link)
                        {
                            var radius = _hover == sample ? 4 : 2;
                            g.FillEllipse(dot,point.X-radius,point.Y-radius,2*radius,2*radius);
                        }
                        seen = true;
                    }
                    previous = n;
                    prior = sample;
                }
                if (!seen) return;
                g.DrawLine(pen,legend,308,legend+20,308);
                TextAt(AppText.Get(key),legend+25,299,12,Colors.Text);
                legend += 110;
            }
            Plot("Level",Colors.Accent,s => s.Parts is null ? s.Level : null,DashStyle.Solid);
            Plot("LeftBud",Colors.Accent,s => s.Parts?.LeftPercent,DashStyle.Solid);
            Plot("RightBud",Colors.Dark ? Color.Turquoise : Color.Teal,s => s.Parts?.RightPercent,DashStyle.Dash);
            Plot("BatteryCase",Colors.Dark ? Color.SandyBrown : Color.Chocolate,s => s.Parts?.CasePercent,DashStyle.Dot);
            if (legend == 19) TextAt(AppText.Get("NoTrend"), 18, 298, 12, Colors.Muted);
        }
        TextAt(AppText.Get("LogRetention"),18,321,11,Colors.Muted);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }
}

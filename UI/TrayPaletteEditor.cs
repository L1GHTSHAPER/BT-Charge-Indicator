using BTChargeIndicator.Localization;
using BTChargeIndicator.Settings;

namespace BTChargeIndicator.UI;

internal sealed class TrayPaletteEditor : FlowLayoutPanel
{
    private TrayPalette _palette;
    private readonly Action<TrayPalette> _changed;

    public TrayPaletteEditor(TrayPalette palette, Action<TrayPalette> changed)
    {
        _palette = palette;
        _changed = changed;
        Size = new Size(SettingsWindow.RowWidth + 6, 51);
        Margin = Padding.Empty;
        WrapContents = false;
        AddColor("ColorLow", p => p.Low, rgb => _palette with { Low = rgb });
        AddColor("ColorMedium", p => p.Medium, rgb => _palette with { Medium = rgb });
        AddColor("ColorHigh", p => p.High, rgb => _palette with { High = rgb });
        var reset = new SurfaceButton { Text = AppText.Get("ResetColors"), Width = 126 };
        reset.Click += (_, _) => Apply(TrayPalette.Default);
        Controls.Add(reset);
    }

    private void AddColor(string label, Func<TrayPalette, int> get, Func<int, TrayPalette> update)
    {
        var button = new Swatch(() => get(_palette)) { Text = AppText.Get(label), Width = 134 };
        button.Click += (_, _) =>
        {
            using var dialog = new ColorDialog { FullOpen = true, Color = TrayPalette.Opaque(get(_palette)) };
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
                Apply(update(dialog.Color.ToArgb() & 0xFFFFFF));
        };
        Controls.Add(button);
        button.RefreshDescription();
    }

    private void Apply(TrayPalette palette)
    {
        _palette = palette;
        foreach (var button in Controls.OfType<Swatch>()) button.RefreshDescription();
        _changed(palette);
    }

    private sealed class Swatch(Func<int> rgb) : SurfaceButton
    {
        internal void RefreshDescription()
        {
            AccessibleDescription = $"#{rgb():X6}";
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var size = LogicalToDeviceUnits(17);
            var bounds = new Rectangle(Width - size - LogicalToDeviceUnits(12), (Height - size) / 2, size, size);
            using var brush = new SolidBrush(TrayPalette.Opaque(rgb()));
            using var border = new Pen(Colors.Muted);
            e.Graphics.FillEllipse(brush, bounds);
            e.Graphics.DrawEllipse(border, bounds);
        }
    }
}

using BTChargeIndicator.Settings;
using Microsoft.Win32;

namespace BTChargeIndicator.UI;

internal sealed record AppTheme(bool Dark, PanelTheme Variant = PanelTheme.System)
{
    private Color Pick(int forest, int plum, int dawn, Color fallback) => Variant switch
    {
        PanelTheme.Forest => TrayPalette.Opaque(forest),
        PanelTheme.Plum => TrayPalette.Opaque(plum),
        PanelTheme.Dawn => TrayPalette.Opaque(dawn),
        _ => fallback
    };

    public Color Background => Pick(0x101E1B, 0x20182B, 0xFBF2EB, Dark ? Color.FromArgb(16,20,30) : Color.FromArgb(241,244,250));
    public Color Surface => Pick(0x1B302B, 0x30233E, 0xFFFCF8, Dark ? Color.FromArgb(29,35,49) : Color.White);
    public Color Text => Pick(0xECFFF7, 0xFFF3FF, 0x42291E, Dark ? Color.FromArgb(244,247,255) : Color.FromArgb(19,29,51));
    public Color Muted => Pick(0xA3C9BA, 0xCBBCD9, 0x785B49, Dark ? Color.FromArgb(171,183,205) : Color.FromArgb(85,99,124));
    public Color Accent => Pick(0x6CE5AE, 0xDEABFF, 0xA93F1B, Dark ? Color.FromArgb(162,184,255) : Color.FromArgb(56,83,195));
    public Color Selected => Pick(0x204F41, 0x503362, 0xFFE2CD, Dark ? Color.FromArgb(44,57,91) : Color.FromArgb(230,236,255));
    public Color Line => Pick(0x35574A, 0x564267, 0xEDDBCF, Dark ? Color.FromArgb(53,63,82) : Color.FromArgb(223,229,241));
    public Color Good => Dark ? Color.FromArgb(79,220,183) : Color.FromArgb(0,137,108);
    public Color Low => Dark ? Color.FromArgb(255,136,126) : Color.FromArgb(194,57,55);
    public Color Warm => Dark ? Color.FromArgb(255,198,101) : Color.FromArgb(171,103,4);
    public Color Primary => Pick(0x087954, 0x8B41BF, 0xBF4D25, Color.FromArgb(71,98,217));
    public static AppTheme Resolve(PanelTheme preference)
    {
        if (preference != PanelTheme.System) return new(preference is PanelTheme.Dark or PanelTheme.Forest or PanelTheme.Plum, preference);
        try
        {
            return new(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new(false);
        }
    }

    public void ApplyMenu(ToolStrip strip)
    {
        if (strip is ToolStripDropDownMenu popup && strip.Items.OfType<TrayCommand>().Any())
        {
            // DropDownMenu normally estimates width from the longest Text even
            // when items paint their own layout. Match it to the actual rows.
            popup.ShowImageMargin = false;
            popup.ShowCheckMargin = SystemInformation.HighContrast;
            var width = SystemInformation.HighContrast ? 0 : TrayCommand.RowWidth(strip) + 1;
            popup.MaximumSize = new Size(width, 0);
            popup.MinimumSize = new Size(width, 0);
        }
        if (SystemInformation.HighContrast)
        {
            strip.RenderMode = ToolStripRenderMode.System;
            strip.BackColor = SystemColors.Menu;
            strip.ForeColor = SystemColors.MenuText;
        }
        else
        {
            strip.Renderer = new MenuRenderer(this);
            strip.BackColor = Surface;
            strip.ForeColor = Text;
        }
        foreach (ToolStripItem item in strip.Items)
        {
            item.ForeColor = strip.ForeColor;
            var colors = SystemInformation.HighContrast ? null : this;
            if (item is TrayHeading heading) heading.Colors = colors;
            if (item is TrayCommand command) command.Colors = colors;
            if (item is ToolStripMenuItem { HasDropDownItems: true } parent) ApplyMenu(parent.DropDown);
        }
    }

    private sealed class MenuRenderer(AppTheme palette) : ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(palette.Surface);
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(palette.Line);
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width-1, e.ToolStrip.Height-1);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            using var fill = new SolidBrush(e.Item.Selected && e.Item.Enabled ? palette.Selected : palette.Surface);
            e.Graphics.FillRectangle(fill, new Rectangle(Point.Empty, e.Item.Size));
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (!e.Item.Enabled)
            {
                TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, palette.Muted, e.TextFormat);
                return;
            }
            e.TextColor = palette.Text;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = palette.Muted;
            base.OnRenderArrow(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, "✓", e.Item.Font, e.ImageRectangle, palette.Accent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(palette.Line);
            e.Graphics.DrawLine(pen, 12, e.Item.Height/2, e.Item.Width-12, e.Item.Height/2);
        }
    }
}

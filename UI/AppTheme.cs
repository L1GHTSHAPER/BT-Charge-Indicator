using BTChargeIndicator.Settings;
using Microsoft.Win32;

namespace BTChargeIndicator.UI;

internal sealed record AppTheme(bool Dark)
{
    public Color Background => Dark ? Color.FromArgb(25,25,31) : Color.FromArgb(245,245,250);
    public Color Surface => Dark ? Color.FromArgb(38,37,46) : Color.White;
    public Color Text => Dark ? Color.WhiteSmoke : Color.FromArgb(28,26,35);
    public Color Muted => Dark ? Color.FromArgb(187,184,200) : Color.FromArgb(91,90,104);
    public Color Accent => Dark ? Color.FromArgb(197,153,255) : Color.FromArgb(116,50,198);
    public Color Selected => Dark ? Color.FromArgb(63,47,86) : Color.FromArgb(235,224,253);
    public Color Line => Dark ? Color.FromArgb(65,63,76) : Color.FromArgb(220,219,229);
    public static AppTheme Resolve(PanelTheme preference)
    {
        if (preference != PanelTheme.System) return new(preference == PanelTheme.Dark);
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
            e.Graphics.DrawLine(pen, 8, e.Item.Height/2, e.Item.Width-8, e.Item.Height/2);
        }
    }
}

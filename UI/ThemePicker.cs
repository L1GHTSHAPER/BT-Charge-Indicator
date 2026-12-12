using BTChargeIndicator.Localization;
using BTChargeIndicator.Settings;

namespace BTChargeIndicator.UI;

internal sealed class ThemePicker : FlowLayoutPanel
{
    public ThemePicker(PanelTheme selected, Action<PanelTheme> change)
    {
        Size = new Size(SettingsWindow.RowWidth + 8, 220);
        WrapContents = true;
        Margin = Padding.Empty;
        AccessibleName = AppText.Get("PanelTheme");
        foreach (var theme in Enum.GetValues<PanelTheme>())
        {
            var card = new ThemeCard(theme) { Text = AppText.Get(theme + "Theme"), Selected = selected == theme };
            card.Click += (_, _) =>
            {
                if (card.Selected) return;
                foreach (ThemeCard button in Controls)
                {
                    button.Selected = button == card;
                    button.Invalidate();
                }
                change(theme);
            };
            Controls.Add(card);
        }
    }

    private sealed class ThemeCard : SurfaceButton
    {
        private readonly PanelTheme _theme;

        public ThemeCard(PanelTheme theme)
        {
            _theme = theme;
            Size = new Size(178, 103);
            AccessibleRole = AccessibleRole.RadioButton;
            AccessibleName = AppText.Get(theme + "Theme");
        }

        protected override AccessibleObject CreateAccessibilityInstance() => new CardAccessible(this);

        private sealed class CardAccessible(ThemeCard owner) : ButtonBaseAccessibleObject(owner)
        {
            public override AccessibleStates State =>
                base.State | (owner.Selected ? AccessibleStates.Checked : AccessibleStates.None);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int S(int n) => LogicalToDeviceUnits(n);
            g.Clear(Colors.Background);
            Surface.Fill(g, Colors.Surface, ClientRectangle, S(12));
            void Example(bool dark)
            {
                var palette = _theme == PanelTheme.System ? new AppTheme(dark) : AppTheme.Resolve(_theme);
                void Rect(int x, int y, int w, int h, int radius, Color color) =>
                    Surface.Fill(g, color, new Rectangle(S(x),S(y),S(w),S(h)),S(radius));
                Rect(10, 9, 158, 57, 7, palette.Dark ? palette.Background : palette.Variant == PanelTheme.Dawn ? palette.Selected : Color.FromArgb(224,231,244));
                Rect(32, 17, 114, 41, 5, palette.Surface);
                Rect(38, 23, 12, 12, 4, palette.Primary);
                Rect(56, 25, 46, 4, 2, palette.Text);
                Rect(56, 32, 24, 2, 1, palette.Muted);
                Rect(121, 25, 17, 5, 2, palette.Accent);
                Rect(39, 43, 99, 6, 3, palette.Line);
                Rect(39, 43, 71, 6, 3, palette.Good);
            }
            Example(_theme == PanelTheme.Dark);
            if (_theme == PanelTheme.System)
            {
                var state = g.Save();
                g.SetClip(new Rectangle(Width/2, 0, Width, Height));
                Example(true);
                g.Restore(state);
            }

            Surface.Text(g, Text, Font, new Rectangle(S(10), S(68), Width-S(48), S(31)),
                Selected ? Colors.Accent : Colors.Text);
            using var stroke = new Pen(Selected ? Colors.Accent : Colors.Line, Math.Max(1,S(2)));
            var center = new Rectangle(Width-S(31), S(75), S(16), S(16));
            g.DrawEllipse(stroke, center);
            if (Selected)
            {
                using var path = ConnectionToastRenderer.RoundedRectangle(new RectangleF(1,1,Width-2,Height-2),S(12));
                g.DrawPath(stroke, path);
                using var fill = new SolidBrush(Colors.Accent);
                center.Inflate(-S(4), -S(4));
                g.FillEllipse(fill, center);
            }
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle,-5,-5));
        }
    }
}

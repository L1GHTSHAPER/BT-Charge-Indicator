using BTChargeIndicator.Localization;

namespace BTChargeIndicator.UI;

internal sealed partial class TrayApplicationContext
{
    private DesktopWidget? _widget;
    private event Action? WidgetChanged;

    private void AddWidgetPage(SettingsWindow form)
    {
        var page = form.AddPage("Widget", "\uE8A9");
        SettingsWindow.Section(page, "WidgetLocation");
        var show = Option(page, "ShowWidget", _settings.WidgetVisible, value =>
        {
            _settings.WidgetVisible = value;
            SaveWidget();
        });
        var pin = Option(page, "WidgetPin", _settings.WidgetPinned, _ => ToggleWidgetPin());
        Option(page, "WidgetCompact", _settings.WidgetCompact, value =>
        {
            _settings.WidgetCompact = value;
            SaveWidget();
        });
        Command(page, "WidgetReset", () =>
        {
            _settings.WidgetX = _settings.WidgetY = null;
            SaveWidget();
        });
        page.Controls.Add(new Label { Text = AppText.Get("WidgetTip"), AutoSize = true, Margin = new Padding(5,10,0,0) });
        void Sync()
        {
            show.Checked = _settings.WidgetVisible;
            pin.Checked = _settings.WidgetPinned;
        }
        WidgetChanged += Sync;
        page.Disposed += (_, _) => WidgetChanged -= Sync;
    }

    private void ToggleWidgetPin()
    {
        _settings.WidgetPinned = !_settings.WidgetPinned;
        SaveWidget();
    }

    private void SaveWidget()
    {
        WidgetChanged?.Invoke();
        SaveDeviceSettings(false);
    }

    private void UpdateWidget(PanelState state)
    {
        _widget ??= new DesktopWidget(() =>
        {
            _settings.WidgetVisible = false;
            SaveWidget();
        }, ToggleWidgetPin, point =>
        {
            _settings.WidgetX = point.X;
            _settings.WidgetY = point.Y;
            SaveSettings();
        }, OpenDeviceSettings);
        Point? saved = _settings.WidgetX is int x && _settings.WidgetY is int y ? new Point(x, y) : null;
        _widget.Present(state, _settings.WidgetPinned, _settings.WidgetCompact, saved);
    }
}

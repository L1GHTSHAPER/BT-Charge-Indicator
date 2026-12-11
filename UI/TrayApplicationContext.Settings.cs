using BTChargeIndicator.Localization;
using BTChargeIndicator.Models;
using BTChargeIndicator.Services;
using BTChargeIndicator.Settings;

namespace BTChargeIndicator.UI;

internal sealed partial class TrayApplicationContext
{
    private void ShowSettings()
    {
        if (_preferences is { IsDisposed: false })
        {
            _preferences.Activate();
            return;
        }
        var icon = AppBranding.CreateIcon();
        var form = _preferences = new Form();
        form.SuspendLayout();
        form.Icon = icon;
        form.StartPosition = FormStartPosition.CenterScreen;
        form.MaximizeBox = false;
        form.MinimizeBox = false;
        form.FormBorderStyle = FormBorderStyle.FixedDialog;
        form.AutoScaleDimensions = new SizeF(96, 96);
        form.AutoScaleMode = AutoScaleMode.Dpi;
        form.ClientSize = new Size(500, 410);
        form.Disposed += (_, _) => icon.Dispose();
        var tabs = new TabControl { Bounds = new Rectangle(12, 12, 476, 342) };
        var close = new Button { Bounds = new Rectangle(374, 365, 114, 32) };
        close.Click += (_, _) => form.Close();
        form.CancelButton = close;
        form.Controls.AddRange([tabs, close]);
        form.Text = AppText.Get("AppSettings") + " · BT Charge Indicator";
        close.Text = AppText.Get("Close");
        AddGeneralPage(tabs, () => form.BeginInvoke(() =>
        {
            if (_isExiting || form.IsDisposed) return;
            var location = form.Location;
            form.Close();
            ShowSettings();
            _preferences!.Location = location;
        }));
        AddAppearancePage(tabs);
        AddDevicePage(tabs);
        AddNotificationPage(tabs);
        form.ResumeLayout(true);
        form.Show();
    }

    private static FlowLayoutPanel Page(TabControl tabs, string key)
    {
        var page = new TabPage(AppText.Get(key)) { BackColor = SystemColors.Window };
        var stack = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            Padding = new Padding(16, 14, 8, 8), AutoScroll = true
        };
        page.Controls.Add(stack);
        tabs.TabPages.Add(page);
        return stack;
    }

    private static CheckBox Option(Control parent, string key, bool value, Action<bool> change)
    {
        var box = new CheckBox { Text = AppText.Get(key), Checked = value, AutoSize = true, Margin = new Padding(4, 8, 4, 8) };
        box.Click += (_, _) => change(box.Checked);
        parent.Controls.Add(box);
        return box;
    }

    private static ComboBox Choice(Control parent, string key, string[] choices, int index, Action<int>? change = null)
    {
        var row = new Panel { Size = new Size(412, 32) };
        var label = new Label { Text = AppText.Get(key), AutoEllipsis = true, Bounds = new Rectangle(0, 4, 184, 24) };
        var combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = label.Text,
            Bounds = new Rectangle(188, 0, 224, 28), DropDownWidth = 300
        };
        combo.Items.AddRange(choices);
        combo.SelectedIndex = index;
        if (change is not null)
            combo.SelectionChangeCommitted += (_, _) => { if (combo.SelectedIndex >= 0) change(combo.SelectedIndex); };
        row.Controls.AddRange([label, combo]);
        parent.Controls.Add(row);
        return combo;
    }

    private static void Command(Control parent, string key, Action run)
    {
        var button = new Button { Text = AppText.Get(key), AutoSize = true, MinimumSize = new Size(166, 30) };
        button.Click += (_, _) => run();
        parent.Controls.Add(button);
    }

    private void AddGeneralPage(TabControl tabs, Action relocalize)
    {
        var page = Page(tabs, "General");
        Choice(page, "Language", [AppText.Get("LanguageAuto"), AppText.Get("LanguageRussian"), AppText.Get("LanguageEnglish")],
            (int)_settings.Language, index =>
            {
                _settings.Language = (AppLanguage)index;
                AppText.Apply(_settings.Language);
                _flyout?.Dispose();
                _flyout = null;
                SaveDeviceSettings();
                _connectionNotifications.RefreshLanguage();
                relocalize();
            });
        int[] intervals = [30, 60, 300];
        Choice(page, "RefreshInterval", [AppText.Get("Seconds30"), AppText.Get("Minute1"), AppText.Get("Minutes5")],
            Array.IndexOf(intervals, _settings.RefreshIntervalSeconds), index =>
            {
                _settings.RefreshIntervalSeconds = intervals[index];
                _refreshTimer.Interval = intervals[index] * 1000;
                _settingsStore.Save(_settings);
            });
        var startup = Option(page, "StartWithWindows", AutoStartManager.IsEnabled, enabled =>
        {
            try { AutoStartManager.SetEnabled(enabled); }
            catch (Exception ex)
            {
                MessageBox.Show(tabs.FindForm(), AppText.Format("AutoStartError", ex.Message),
                    "BT Charge Indicator", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        });
        startup.Click += (_, _) => startup.Checked = AutoStartManager.IsEnabled;
        Option(page, "AutomaticUpdates", _settings.CheckForUpdatesAutomatically, enabled =>
        {
            _settings.CheckForUpdatesAutomatically = enabled;
            _settingsStore.Save(_settings);
        });
        Command(page, "LowLatencyMenu", ShowLowLatencyModeHelp);
        Command(page, "BluetoothSettings", OpenBluetoothSettings);
    }

    private void AddAppearancePage(TabControl tabs)
    {
        var page = Page(tabs, "Appearance");
        Choice(page, "PanelTheme", [AppText.Get("SystemTheme"), AppText.Get("LightTheme"), AppText.Get("DarkTheme")],
            (int)_settings.PanelTheme, index =>
            {
                _settings.PanelTheme = (PanelTheme)index;
                SaveDeviceSettings(false);
            });
        var styles = Enum.GetValues<TrayIconStyle>();
        var preview = new PictureBox { Size = new Size(412, 46) };
        preview.Paint += (_, e) =>
        {
            int size = preview.Height * 3 / 4;
            int i = 0;
            foreach (int? level in new int?[] { 100, 73, 35, 15, null })
            {
                using var bitmap = TrayIconRenderer.CreateBitmap(level, _settings.IconStyle, _settings.LowBatteryThreshold);
                e.Graphics.DrawImage(bitmap, i++ * preview.Width/5, 0, size, size);
            }
        };
        Choice(page, "TrayIconStyle", styles.Select(style => AppText.Get("Style" + style)).ToArray(),
            Array.IndexOf(styles, _settings.IconStyle), index =>
            {
                _settings.IconStyle = styles[index];
                SaveDeviceSettings();
                preview.Invalidate();
            });
        preview.VisibleChanged += (_, _) => preview.Invalidate();
        page.Controls.Add(preview);
        Option(page, "IncludeCase", _settings.IncludeCaseInTray, enabled =>
        {
            _settings.IncludeCaseInTray = enabled;
            SaveDeviceSettings();
        });
        Option(page, "SeparateIcons", _settings.SeparateTrayIcons, enabled =>
        {
            _settings.SeparateTrayIcons = enabled;
            SaveDeviceSettings();
        });
        Command(page, "PanelPreview", () => ShowPanel(Cursor.Position));
    }

    private void AddDevicePage(TabControl tabs)
    {
        var page = Page(tabs, "Devices");
        string[] keys = [];
        BluetoothBatteryDevice[] devices = [];
        BluetoothBatteryDevice? selection = null;
        var pinned = Choice(page, "PreferredDevice", [], -1, index =>
        {
            _settings.TraySelectionMissing = false;
            _settings.SelectedTrayDevice = index > 0 ? keys[index-1] : null;
            SaveDeviceSettings();
        });
        page.Controls.Add(new Label { Text = AppText.Get("TrayFallback"), AutoSize = true, MaximumSize = new Size(410, 0) });
        var selected = Choice(page, "DeviceName", [], -1);
        var visible = Option(page, "ShowInList", false, value => Edit(p => p.IsHidden = !value));
        var tray = Option(page, "IncludeInTrayIcon", false, value => Edit(p => p.IncludeInTrayIcon = value));
        var notify = Option(page, "DeviceLowBatteryNotifications", false, value =>
        {
            if (!value && selection is not null) _lowBatteryNotifications.Remove(selection.Id);
            Edit(p => p.LowBatteryNotifications = value);
        });
        var actions = new FlowLayoutPanel { Size = new Size(420, 44) };
        page.Controls.Add(actions);
        Command(actions, "Rename", () =>
        {
            if (selection is null) return;
            RenameDevice(selection);
            Reload();
        });
        Command(actions, "DeviceDiagnosticsMenu", () => { if (selection is not null) _ = ShowDeviceDiagnosticsAsync(selection); });

        void Edit(Action<DevicePreferences> change)
        {
            if (selection is null) return;
            change(GetDevicePreferences(selection));
            SaveDeviceSettings();
            ReloadPinned();
        }
        void SelectDevice(int index)
        {
            selection = index >= 0 ? devices[index] : null;
            var pref = selection is null ? null : GetDevicePreferences(selection);
            visible.Enabled = tray.Enabled = notify.Enabled = actions.Enabled = pref is not null;
            visible.Checked = pref?.IsHidden == false;
            tray.Checked = pref?.IncludeInTrayIcon == true;
            notify.Checked = pref?.LowBatteryNotifications == true;
        }
        void Reload()
        {
            var id = selection?.Id;
            devices = _devices.OrderBy(GetDisplayName).ToArray();
            selected.Items.Clear();
            selected.Items.AddRange(devices.Select(GetDisplayName).ToArray());
            selected.Enabled = devices.Length > 0;
            selected.SelectedIndex = devices.Length == 0 ? -1 : Math.Max(0, Array.FindIndex(devices, d => d.Id == id));
            SelectDevice(selected.SelectedIndex);
            ReloadPinned();
        }
        void ReloadPinned()
        {
            var eligible = devices.Where(d => GetDevicePreferences(d).IncludeInTrayIcon).ToArray();
            keys = eligible.Select(GetDeviceKey).ToArray();
            pinned.Items.Clear();
            pinned.Items.Add(AppText.Get("Lowest"));
            pinned.Items.AddRange(eligible.Select(GetDisplayName).ToArray());
            pinned.SelectedIndex = 1 + Array.FindIndex(keys, k => string.Equals(k, _settings.SelectedTrayDevice, StringComparison.OrdinalIgnoreCase));
        }
        selected.SelectionChangeCommitted += (_, _) => SelectDevice(selected.SelectedIndex);
        page.VisibleChanged += (_, _) => { if (page.Visible) Reload(); };
        void UpdateDevices()
        {
            if (page.Visible && !selected.DroppedDown && !pinned.DroppedDown) Reload();
        }
        _devicesChanged += UpdateDevices;
        page.Disposed += (_, _) => _devicesChanged -= UpdateDevices;
        _preferences!.Activated += (_, _) => UpdateDevices();
        Reload();
    }

    private void AddNotificationPage(TabControl tabs)
    {
        var page = Page(tabs, "Notifications");
        var limits = new[] { 10,15,20,25,30,40,50,_settings.LowBatteryThreshold }.Distinct().Order().ToArray();
        Choice(page, "BatteryLimit", limits.Select(n => $"{n}%").ToArray(),
            Array.IndexOf(limits, _settings.LowBatteryThreshold), index =>
            {
                _settings.LowBatteryThreshold = limits[index];
                _lowBatteryNotifications.Clear();
                SaveDeviceSettings();
            });
        Option(page, "LowBatteryNotifications", _settings.LowBatteryNotifications, enabled =>
        {
            _settings.LowBatteryNotifications = enabled;
            if (!enabled) _lowBatteryNotifications.Clear();
            _settingsStore.Save(_settings);
        });
        Option(page, "BatterySound", _settings.BatterySound, enabled =>
        {
            _settings.BatterySound = enabled;
            _settingsStore.Save(_settings);
        });
        Option(page, "QuietFullscreen", _settings.QuietFullscreen, enabled =>
        {
            _settings.QuietFullscreen = enabled;
            _settingsStore.Save(_settings);
        });
        Option(page, "ConnectionCards", _settings.ConnectionNotifications, enabled =>
        {
            _settings.ConnectionNotifications = enabled;
            if (!enabled) _connectionNotifications.Clear();
            _settingsStore.Save(_settings);
        });
        Command(page, "PreviewConnection", () => ShowConnectionPreview(true));
        Command(page, "PreviewDisconnection", () => ShowConnectionPreview(false));
    }
}

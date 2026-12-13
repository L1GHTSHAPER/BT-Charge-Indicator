using BTChargeIndicator.Localization;
using BTChargeIndicator.Models;
using BTChargeIndicator.Services;
using BTChargeIndicator.Settings;

namespace BTChargeIndicator.UI;

internal sealed partial class TrayApplicationContext
{
    private Action<string>? _selectDevice;
    private void OpenDeviceSettings(BluetoothBatteryDevice device)
    {
        OpenSettings(2);
        _selectDevice?.Invoke(GetDeviceKey(device));
    }

    private void ShowSettings() => OpenSettings(null);
    private void ShowHistory() => OpenSettings(4);

    private void OpenSettings(int? page)
    {
        if (_preferences is { IsDisposed: false } existing)
        {
            if (page.HasValue) existing.SelectPage(page.Value);
            existing.Activate();
            return;
        }
        var form = _preferences = new SettingsWindow(() => _settings.PanelTheme);
        AddGeneralPage(form, () => form.BeginInvoke(() =>
        {
            if (_isExiting || form.IsDisposed) return;
            var location = form.Location;
            form.Close();
            ShowSettings();
            _preferences!.Location = location;
        }));
        AddAppearancePage(form);
        AddDevicePage(form);
        AddNotificationPage(form);
        AddHistoryPage(form);
        AddWidgetPage(form);
        form.Finish(page ?? 0);
        form.Show();
    }

    private static SwitchRow Option(Control parent, string key, bool value, Action<bool> change)
    {
        var box = new SwitchRow { Text = AppText.Get(key), Checked = value };
        box.Click += (_, _) => change(box.Checked);
        parent.Controls.Add(box);
        return box;
    }

    private static ChoiceRow Choice(Control parent, string key, string[] choices, int index, Action<int>? change = null)
    {
        var row = new ChoiceRow { Text = AppText.Get(key) };
        row.Items.AddRange(choices);
        row.SelectedIndex = index;
        if (change is not null)
            row.SelectionChangeCommitted += (_, _) => { if (row.SelectedIndex >= 0) change(row.SelectedIndex); };
        parent.Controls.Add(row);
        return row;
    }

    private static SurfaceButton Command(Control parent, string key, Action run)
    {
        var button = new SurfaceButton { Text = AppText.Get(key) };
        if (parent is FlowLayoutPanel { FlowDirection: FlowDirection.LeftToRight }) button.Width = SettingsWindow.PairWidth;
        button.Click += (_, _) => run();
        parent.Controls.Add(button);
        return button;
    }

    private void AddHistoryPage(SettingsWindow window)
    {
        var page = window.AddPage("History", "\uE9D2");
        SettingsWindow.Section(page, "HistoryRange");
        var device = Choice(page, "DeviceName", [], -1);
        TimeSpan[] ranges = [TimeSpan.FromHours(1), TimeSpan.FromDays(1), TimeSpan.FromDays(7),
            TimeSpan.FromDays(30), TimeSpan.FromDays(ChargeLog.RetentionDays)];
        var period = Choice(page, "Period", [AppText.Get("OneHour"), AppText.Get("OneDay"), AppText.Get("OneWeek"),
            AppText.Get("MonthRange"), AppText.Get("QuarterRange")], 1);
        var mode = Choice(page, "GraphMode", [AppText.Get("AllTrends"), AppText.Get("DischargingOnly"),
            AppText.Get("ChargingOnly")], 0);
        var chart = new HistoryChart();
        page.Controls.Add(chart);
        page.Controls.Add(new Label { Text = AppText.Get("StatisticsHint"), AutoSize = true,
            MaximumSize = new Size(SettingsWindow.RowWidth, 0), Margin = new Padding(5,3,0,0) });
        string[] keys = [];
        var actions = SettingsWindow.Pair();
        page.Controls.Add(actions);
        var export = Command(actions, "ExportCsv", () => ExportHistory(window, chart.VisibleSamples));
        var clear = new SurfaceButton { Text = AppText.Get("ClearHistory"), Width = SettingsWindow.PairWidth };
        actions.Controls.Add(clear);
        clear.Click += (_, _) =>
        {
            if (device.SelectedIndex < 0) return;
            // A scan can repopulate the selector while the confirmation dialog is open.
            var key = keys[device.SelectedIndex];
            var message = AppText.Format("ClearHistoryPrompt", device.Items[device.SelectedIndex]);
            if (MessageBox.Show(window, message, AppText.Get("ClearHistory"), MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (!_log.TryClear(key))
            {
                MessageBox.Show(window, AppText.Get("HistoryWriteFailed"), AppText.Get("History"),
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            RefreshHistory();
            UpdatePanel();
        };
        void Plot()
        {
            var key = device.SelectedIndex >= 0 ? keys[device.SelectedIndex] : null;
            var live = key is null ? null : _devices.FirstOrDefault(d => StringComparer.OrdinalIgnoreCase.Equals(key, GetDeviceKey(d)));
            var now = DateTimeOffset.UtcNow;
            bool charging = live is not null && IsCurrent(live) && _log.UntilFull(key!, now).HasValue;
            chart.SetData(key is null ? [] : _log.Samples(key), now,
                ranges[period.SelectedIndex], live is null ? null : EstimateFor(live), (GraphMode)mode.SelectedIndex, charging);
            export.Enabled = chart.VisibleSamples.Count > 0;
            clear.Enabled = key is not null && _log.Samples(key).Count > 0;
        }
        void RefreshHistory()
        {
            if (device.DroppedDown || period.DroppedDown || mode.DroppedDown) return;
            var previous = device.SelectedIndex >= 0 ? keys[device.SelectedIndex] : null;
            keys = GetVisibleDevices().Select(GetDeviceKey).Concat(_log.Keys.Where(key =>
                    _settings.Devices.TryGetValue(key, out var pref) && !pref.IsHidden))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            device.Items.Clear();
            foreach (var key in keys)
            {
                var pref = _settings.Devices[key];
                device.Items.Add(pref.CustomName ?? pref.LastKnownName ?? AppText.Get("UnknownDevice"));
            }
            device.SelectedIndex = keys.Length == 0 ? -1 : Math.Max(0, Array.IndexOf(keys,previous));
            device.Enabled = keys.Length > 0;
            Plot();
        }
        void UpdateIfVisible() { if (page.Visible) RefreshHistory(); }
        device.SelectionChangeCommitted += (_, _) => Plot();
        period.SelectionChangeCommitted += (_, _) => Plot();
        mode.SelectionChangeCommitted += (_, _) => Plot();
        page.VisibleChanged += (_, _) => UpdateIfVisible();
        _devicesChanged += UpdateIfVisible;
        page.Disposed += (_, _) => _devicesChanged -= UpdateIfVisible;
        RefreshHistory();
    }

    private static void ExportHistory(Form owner, IReadOnlyList<ChargeSample> samples)
    {
        if (samples.Count == 0) return;
        using var dialog = new SaveFileDialog
        {
            Title = AppText.Get("ExportCsv"), FileName = $"battery-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
            Filter = "CSV (*.csv)|*.csv", DefaultExt = "csv", RestoreDirectory = true
        };
        if (dialog.ShowDialog(owner) != DialogResult.OK) return;
        try
        {
            using var writer = new StreamWriter(dialog.FileName);
            HistoryCsv.Write(writer, samples);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(owner, AppText.Get("HistoryWriteFailed"), AppText.Get("History"),
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void AddGeneralPage(SettingsWindow tabs, Action relocalize)
    {
        var page = tabs.AddPage("General", "\uE713");
        SettingsWindow.Section(page, "PreferencesGroup");
        Choice(page, "Language", [AppText.Get("LanguageAuto"), AppText.Get("LanguageRussian"), AppText.Get("LanguageEnglish"), AppText.Get("LanguageChinese")],
            (int)_settings.Language, index =>
            {
                _settings.Language = (AppLanguage)index;
                AppText.Apply(_settings.Language);
                _flyout?.Dispose();
                _flyout = null;
                _widget?.Dispose();
                _widget = null;
                SaveDeviceSettings();
                _connectionNotifications.RefreshLanguage();
                relocalize();
            });
        int[] intervals = [30, 60, 300];
        Choice(page, "RefreshInterval", [AppText.Get("Seconds30"), AppText.Get("Minute1"), AppText.Get("Minutes5")],
            Array.IndexOf(intervals, _settings.RefreshIntervalSeconds), index =>
            {
                _settings.RefreshIntervalSeconds = intervals[index];
                _schedule.Invalidate();
                SaveSettings();
            });
        var hotkeys = Option(page, "Hotkeys", _settings.HotkeysEnabled, enabled =>
        {
            if (enabled && !_hotkeys.Enable())
            {
                MessageBox.Show(tabs, AppText.Get("HotkeysBusy"), AppText.Get("AppSettings"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!enabled) _hotkeys.Disable();
            _settings.HotkeysEnabled = enabled;
            SaveSettings();
            _trayMenu.RequestRebuild();
        });
        hotkeys.Click += (_, _) => hotkeys.Checked = _settings.HotkeysEnabled;
        SettingsWindow.Section(page, "StartupGroup");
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
        var checks = Option(page, "AutomaticUpdates", _settings.CheckForUpdatesAutomatically, enabled =>
        {
            _settings.CheckForUpdatesAutomatically = enabled;
            SaveSettings();
        });
        var install = Option(page, "AutomaticInstall", _settings.InstallUpdatesAutomatically, enabled =>
        {
            _settings.InstallUpdatesAutomatically = enabled;
            if (!enabled) CancelPendingUpdate();
            SaveSettings();
        });
        install.Enabled = checks.Checked && PendingUpdate.CanInstall;
        checks.Click += (_, _) =>
        {
            install.Enabled = checks.Checked && PendingUpdate.CanInstall;
            if (checks.Checked) return;
            install.Checked = false;
            CancelPendingUpdate();
        };
        SettingsWindow.Section(page, "LinksGroup");
        Command(page, "LowLatencyMenu", ShowLowLatencyModeHelp);
        Command(page, "BluetoothSettings", OpenBluetoothSettings);
    }

    private void AddAppearancePage(SettingsWindow tabs)
    {
        var page = tabs.AddPage("Appearance", "\uE771");
        SettingsWindow.Section(page, "PanelTheme");
        page.Controls.Add(new ThemePicker(_settings.PanelTheme, theme =>
        {
            _settings.PanelTheme = theme;
            tabs.ApplyTheme();
            SaveDeviceSettings(false);
        }));
        SettingsWindow.Section(page, "IconGroup");
        var styles = Enum.GetValues<TrayIconStyle>();
        var preview = new PictureBox { Size = new Size(SettingsWindow.RowWidth, 52) };
        preview.Paint += (_, e) =>
        {
            var theme = AppTheme.Resolve(_settings.PanelTheme);
            int size = preview.Height * 2 / 3;
            Surface.Fill(e.Graphics, theme.Surface, preview.ClientRectangle, size / 3);
            int i = 0;
            foreach (int? level in new int?[] { 100, 73, _settings.LowBatteryThreshold + 10, _settings.LowBatteryThreshold, null })
            {
                using var bitmap = TrayIconRenderer.CreateBitmap(level, _settings.IconStyle, _settings.LowBatteryThreshold,
                    palette: _settings.Palette);
                e.Graphics.DrawImage(bitmap, (2*i++ + 1)*preview.Width/10-size/2,
                    (preview.Height-size)/2, size, size);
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
        page.Controls.Add(new TrayPaletteEditor(_settings.Palette, palette =>
        {
            _settings.Palette = palette;
            SaveDeviceSettings();
            preview.Invalidate();
        }));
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

    private void AddDevicePage(SettingsWindow tabs)
    {
        var page = tabs.AddPage("Devices", "\uE702");
        string[] keys = [];
        BluetoothBatteryDevice[] devices = [];
        BluetoothBatteryDevice? selection = null;
        SettingsWindow.Section(page, "TrayGroup");
        var pinned = Choice(page, "PreferredDevice", [], -1, index =>
        {
            _settings.SelectedTrayDevice = index > 0 ? keys[index-1] : null;
            SaveDeviceSettings();
        });
        page.Controls.Add(new Label { Text = AppText.Get("TrayFallback"), AutoSize = true, MaximumSize = new Size(SettingsWindow.RowWidth, 0), Margin = new Padding(5,6,0,0) });
        SettingsWindow.Section(page, "DeviceGroup");
        var selected = Choice(page, "DeviceName", [], -1);
        var reading = new Label
        {
            Size = new Size(SettingsWindow.RowWidth, 29), AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(5, 0, 0, 4)
        };
        page.Controls.Add(reading);
        int?[] intervals = [null, 30, 60, 300];
        var interval = Choice(page, "RefreshInterval", [AppText.Get("InheritInterval"), AppText.Get("Seconds30"),
            AppText.Get("Minute1"), AppText.Get("Minutes5")], 0, index =>
                Edit(p =>
                {
                    p.RefreshIntervalSeconds = intervals[index];
                    _schedule.Invalidate();
                }));
        var tones = Enum.GetValues<AlertTone>();
        var tone = Choice(page, "DeviceTone", tones.Select(t => AppText.Get("Tone" + t)).ToArray(), 0,
            index => Edit(p => p.Tone = tones[index]));
        var visible = Option(page, "ShowInList", false, value => Edit(p => p.IsHidden = !value));
        var tray = Option(page, "IncludeInTrayIcon", false, value => Edit(p => p.IncludeInTrayIcon = value));
        var notify = Option(page, "DeviceWarningAlerts", false, value =>
        {
            if (!value && selection is not null) _lowBatteryNotifications.Remove(selection.Id);
            Edit(p => p.LowBatteryNotifications = value);
        });
        var actions = SettingsWindow.Pair();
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
            reading.Text = selection is null ? AppText.Get("NoPairedDevices") : DeviceReadingLine(selection);
            interval.SelectedIndex = Math.Max(0, Array.IndexOf(intervals, pref?.RefreshIntervalSeconds));
            tone.SelectedIndex = (int)(pref?.EffectiveTone(true) ?? AlertTone.Default);
            tone.Enabled = interval.Enabled = visible.Enabled = tray.Enabled = notify.Enabled = actions.Enabled = pref is not null;
            visible.Checked = pref?.IsHidden == false;
            tray.Checked = pref?.IncludeInTrayIcon == true;
            notify.Checked = pref?.LowBatteryNotifications == true;
        }
        string DeviceReadingLine(BluetoothBatteryDevice device)
        {
            if (device.IsConnected == false) return AppText.Get("NotConnected");
            var parts = new List<string> { ReadingStatus(device) };
            if (device.BatteryPercent is int percent) parts.Add($"{percent}%");
            if (TrayToolTip.SourceName(device.BatterySource) is { } name) parts.Add(name);
            if (device.MeasuredAt is { } time)
                parts.Add(time.ToLocalTime().ToString("g", AppText.Culture));
            return string.Join("  ·  ", parts);
        }
        void Reload()
        {
            var id = selection is null ? null : GetDeviceKey(selection);
            devices = _devices.OrderBy(GetDisplayName).ToArray();
            selected.Items.Clear();
            selected.Items.AddRange(devices.Select(GetDisplayName).ToArray());
            selected.Enabled = devices.Length > 0;
            selected.SelectedIndex = devices.Length == 0 ? -1 : Math.Max(0, Array.FindIndex(devices, d => string.Equals(GetDeviceKey(d), id, StringComparison.OrdinalIgnoreCase)));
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
        _selectDevice = key =>
        {
            Reload();
            var index = Array.FindIndex(devices, d => string.Equals(GetDeviceKey(d), key, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return;
            selected.SelectedIndex = index;
            SelectDevice(index);
            selected.Focus();
        };
        page.Disposed += (_, _) => _selectDevice = null;
        selected.SelectionChangeCommitted += (_, _) => SelectDevice(selected.SelectedIndex);
        page.VisibleChanged += (_, _) => { if (page.Visible) Reload(); };
        void UpdateDevices()
        {
            if (page.Visible && !selected.DroppedDown && !pinned.DroppedDown && !interval.DroppedDown && !tone.DroppedDown) Reload();
        }
        _devicesChanged += UpdateDevices;
        page.Disposed += (_, _) => _devicesChanged -= UpdateDevices;
        _preferences!.Activated += (_, _) => UpdateDevices();
        Reload();
    }

    private void AddNotificationPage(SettingsWindow tabs)
    {
        var page = tabs.AddPage("Notifications", "\uEA8F");
        SettingsWindow.Section(page, "BatteryGroup");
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
            SaveSettings();
        });
        Option(page, "FullChargeNotifications", _settings.FullChargeNotifications, enabled =>
        {
            _settings.FullChargeNotifications = enabled;
            _fullCharge.Clear();
            if (enabled)
            {
                foreach (var device in GetVisibleDevices())
                    _fullCharge.Observe(GetDeviceKey(device), device, IsCurrent(device), fresh: false);
            }
            SaveSettings();
        });
        SettingsWindow.Section(page, "SmartAlerts");
        Option(page, "RuntimeWarning", _settings.RuntimeWarning, value =>
        {
            _settings.RuntimeWarning = value;
            _smart.Reset(AlertReason.Runtime);
            SaveSettings();
        });
        Option(page, "BalanceWarning", _settings.BalanceWarning, value =>
        {
            _settings.BalanceWarning = value;
            _smart.Reset(AlertReason.Imbalance);
            SaveSettings();
        });
        SettingsWindow.Section(page, "QuietHours");
        var hours = Enumerable.Range(0, 24).Select(h => $"{h:00}:00").ToArray();
        var schedule = Option(page, "ScheduleOn", _settings.QuietHours, value =>
        {
            _settings.QuietHours = value;
            if (QuietMode) _connectionNotifications.Clear();
            SaveSettings();
        });
        var from = Choice(page, "QuietFrom", hours, _settings.QuietFrom, h =>
        {
            _settings.QuietFrom = h;
            if (QuietMode) _connectionNotifications.Clear();
            SaveSettings();
        });
        var until = Choice(page, "QuietTo", hours, _settings.QuietTo, h =>
        {
            _settings.QuietTo = h;
            if (QuietMode) _connectionNotifications.Clear();
            SaveSettings();
        });
        schedule.Click += (_, _) => from.Enabled = until.Enabled = schedule.Checked;
        from.Enabled = until.Enabled = schedule.Checked;
        page.Controls.Add(new Label { Text = AppText.Get("ScheduleNote"), AutoSize = true,
            MaximumSize = new Size(SettingsWindow.RowWidth, 0), Margin = new Padding(5,4,0,0) });
        SettingsWindow.Section(page, "BehaviorGroup");
        Option(page, "BatterySound", _settings.BatterySound, enabled =>
        {
            _settings.BatterySound = enabled;
            SaveSettings();
        });
        Option(page, "QuietFullscreen", _settings.QuietFullscreen, enabled =>
        {
            _settings.QuietFullscreen = enabled;
            SaveSettings();
        });
        Option(page, "ConnectionCards", _settings.ConnectionNotifications, enabled =>
        {
            _settings.ConnectionNotifications = enabled;
            if (!enabled) _connectionNotifications.Clear();
            SaveSettings();
        });
        SettingsWindow.Section(page, "ExamplesGroup");
        var examples = SettingsWindow.Pair();
        page.Controls.Add(examples);
        Command(examples, "PreviewConnection", () => ShowConnectionPreview(true));
        Command(examples, "PreviewDisconnection", () => ShowConnectionPreview(false));
    }
}

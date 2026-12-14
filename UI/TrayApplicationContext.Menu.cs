using BTChargeIndicator.Localization;
using BTChargeIndicator.Models;
using BTChargeIndicator.Services;

namespace BTChargeIndicator.UI;

internal sealed partial class TrayApplicationContext
{
    private string? _menuTarget;

    private void TargetTrayMenu(NotifyIcon tray)
    {
        // Reference the device actually rendered in the clicked slot. A scan
        // may have changed the sort order since Windows displayed the icon.
        var target = tray.Tag as string;
        if (StringComparer.OrdinalIgnoreCase.Equals(_menuTarget, target)) return;
        _menuTarget = target;
        _trayMenu.RequestRebuild();
    }

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = SystemInformation.HighContrast,
            ShowItemToolTips = true
        };
        var visible = GetVisibleDevices();
        var connected = visible.Count(d => d.IsConnected == true);
        var status = StatusText();
        if (_availability == BluetoothAvailability.Available && _lastUpdated.HasValue)
            status = AppText.Format("MenuCount", connected) + "  ·  " + status;
        menu.Items.Add(new TrayHeading(status, connected > 0) { ToolTipText = _lastErrorMessage ?? "" });
        menu.Items.Add(new ToolStripSeparator());

        var firstKey = _settings.SeparateTrayIcons ? _menuTarget : _settings.SelectedTrayDevice;
        foreach (var device in QuickDevices(visible, d =>
                     StringComparer.OrdinalIgnoreCase.Equals(GetDeviceKey(d), firstKey)))
            menu.Items.Add(BuildDeviceMenuItem(device));
        menu.Items.Add(BuildDevicesMenu(visible));
        menu.Items.Add(new ToolStripSeparator());

        var refresh = new TrayCommand(AppText.Get("MenuRefresh"), "\uE72C",
            value: _settings.HotkeysEnabled ? "Ctrl+Alt+R" : null);
        refresh.Click += async (_, _) => await RefreshAsync(refreshGattBattery: true);
        menu.Items.Add(refresh);
        var history = new TrayCommand(AppText.Get("History"), "\uE9D2");
        history.Click += (_, _) => ShowHistory();
        menu.Items.Add(history);

        var widgetItem = new TrayCommand(AppText.Get("Widget"), "\uE8A9", toggle: true) { Checked = _settings.WidgetVisible };
        widgetItem.Click += (_, _) =>
        {
            _settings.WidgetVisible = !_settings.WidgetVisible;
            SaveWidget();
        };
        menu.Items.Add(widgetItem);

        var settingsItem = new TrayCommand(AppText.Get("AppSettings"), "\uE713");
        settingsItem.Click += (_, _) => ShowSettings();
        menu.Items.Add(settingsItem);

        var more = new TrayCommand(AppText.Get("MenuMore"), "\uE712");
        var bluetooth = new TrayCommand(AppText.Get("MenuBluetooth"), "\uE702");
        bluetooth.Click += (_, _) => OpenBluetoothSettings();
        more.DropDownItems.Add(bluetooth);

        var updateItem = new TrayCommand(
            _pendingUpdate is not null ? AppText.Format("CancelUpdate", _pendingUpdate.Release.Tag) :
            _isCheckingUpdates ? AppText.Get("CheckingUpdates") :
            _availableRelease is not null ? AppText.Format("VersionAvailable", _availableRelease.Tag) :
            AppText.Get("CheckUpdates"), "\uE895")
        {
            Enabled = !_isCheckingUpdates
        };
        updateItem.Click += async (_, _) =>
        {
            if (_pendingUpdate is not null) CancelPendingUpdate();
            else await CheckForUpdatesAsync(showResult: true);
        };
        if (_pendingUpdate is not null || _availableRelease is not null) menu.Items.Add(updateItem);
        else more.DropDownItems.Add(updateItem);

        var aboutItem = new TrayCommand(AppText.Get("About"), "\uE946");
        aboutItem.Click += (_, _) => MessageBox.Show(
            AppText.Format("AboutText", Application.ProductVersion),
            AppText.Get("About"),
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
        more.DropDownItems.Add(aboutItem);
        menu.Items.Add(more);
        menu.Items.Add(new ToolStripSeparator());

        var exitItem = new TrayCommand(AppText.Get("Exit"), "\uE7E8");
        exitItem.Click += (_, _) => ExitThread();
        menu.Items.Add(exitItem);

        return menu;
    }

    internal static IEnumerable<BluetoothBatteryDevice> QuickDevices(IEnumerable<BluetoothBatteryDevice> visible,
        Func<BluetoothBatteryDevice, bool> preferred) =>
        visible.Where(d => d.IsConnected == true).OrderByDescending(preferred).Take(3);

    private TrayCommand BuildDevicesMenu(IReadOnlyList<BluetoothBatteryDevice> visible)
    {
        var devicesMenu = new TrayCommand(AppText.Get("MenuDevices"), "\uE772");
        var manage = new TrayCommand(AppText.Get("DeviceGroup"), "\uE713");
        manage.Click += (_, _) => OpenSettings(2);
        devicesMenu.DropDownItems.Add(manage);
        var choices = new TrayCommand(AppText.Get("ChooseTrayDevices"), "\uE8A9");
        var keys = _devices.Select(GetDeviceKey).Concat(_settings.TrayDeviceKeys).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var key in keys)
        {
            var selected = _settings.TrayDeviceKeys.Contains(key, StringComparer.OrdinalIgnoreCase);
            _settings.Devices.TryGetValue(key, out var prefs);
            var label = prefs?.CustomName ?? prefs?.LastKnownName ?? AppText.Get("ChooseAgain");
            var choice = new TrayCommand(label)
            {
                Checked = selected, Enabled = selected || _settings.TrayDeviceKeys.Count < 3, ToolTipText = label
            };
            choice.Click += (_, _) =>
            {
                if (selected) _settings.TrayDeviceKeys.RemoveAll(k => StringComparer.OrdinalIgnoreCase.Equals(k, key));
                else if (_settings.TrayDeviceKeys.Count < 3) _settings.TrayDeviceKeys.Add(key);
                SaveDeviceSettings();
            };
            choices.DropDownItems.Add(choice);
        }
        var separate = new TrayCommand(AppText.Get("SeparateIcons"), "\uE7F4", toggle: true)
        {
            Checked = _settings.SeparateTrayIcons
        };
        separate.Click += (_, _) =>
        {
            _settings.SeparateTrayIcons = !_settings.SeparateTrayIcons;
            SaveDeviceSettings();
        };
        devicesMenu.DropDownItems.Add(separate);
        if (choices.HasDropDownItems) devicesMenu.DropDownItems.Add(choices);
        else choices.Dispose();
        var hidden = BuildHiddenDevicesMenu();
        if (hidden is not null) devicesMenu.DropDownItems.Add(hidden);
        devicesMenu.DropDownItems.Add(new ToolStripSeparator());
        if (visible.Count == 0)
        {
            devicesMenu.DropDownItems.Add(new TrayCommand(
                _devices.Count == 0 ? GetEmptyStateText() : AppText.Get("AllDevicesHidden")) { Enabled = false });
        }
        if (_availability == BluetoothAvailability.Error && !string.IsNullOrWhiteSpace(_lastErrorMessage))
        {
            var details = new TrayCommand(AppText.Get("ErrorDetails"), "\uE946");
            details.Click += (_, _) => MessageBox.Show(AppText.Format("ErrorWithLog", _lastErrorMessage, AppLogger.LogPath),
                AppText.Get("BluetoothError"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            devicesMenu.DropDownItems.Add(details);
        }
        foreach (var device in visible.OrderByDescending(d => d.IsConnected == true))
            devicesMenu.DropDownItems.Add(BuildDeviceMenuItem(device));
        return devicesMenu;
    }

    private ToolStripMenuItem BuildDeviceMenuItem(BluetoothBatteryDevice device)
    {
        var preferences = GetDevicePreferences(device);
        var status = device.IsConnected switch
        {
            false => AppText.Get("NotConnected"),
            null => AppText.Get("ConnectionUnknown"),
            _ when ShowLevel(device) && device.HasWindowsReading => AppText.Get("Connected"),
            _ => ReadingStatus(device)
        };
        var item = TrayCommand.Device(device, GetDisplayName(device), status, ShowLevel(device),
            preferences.EffectiveThreshold(_settings.LowBatteryThreshold), _settings.IncludeCaseInTray);

        var openItem = new TrayCommand(AppText.Get("MenuDeviceSettings"), "\uE713");
        openItem.Click += (_, _) => OpenDeviceSettings(device);
        item.DropDownItems.Add(openItem);

        var renameItem = new TrayCommand(AppText.Get("Rename"), "\uE70F");
        renameItem.Click += (_, _) => RenameDevice(device);
        item.DropDownItems.Add(renameItem);
        var diagnosticsItem = new TrayCommand(AppText.Get("DeviceDiagnosticsMenu"), "\uE9D9");
        diagnosticsItem.Click += async (_, _) => await ShowDeviceDiagnosticsAsync(device);
        item.DropDownItems.Add(diagnosticsItem);

        if (BluetoothBatteryService.CanControlLowLatency(device))
        {
            item.DropDownItems.Add(new ToolStripSeparator());
            AddGamingModeItems(item, device);
        }

        item.DropDownItems.Add(new ToolStripSeparator());

        var trayItem = new TrayCommand(AppText.Get("IncludeInTrayIcon"), "\uE7F4", toggle: true)
        {
            CheckOnClick = true,
            Checked = preferences.IncludeInTrayIcon
        };
        trayItem.CheckedChanged += (_, _) =>
        {
            preferences.IncludeInTrayIcon = trayItem.Checked;
            SaveDeviceSettings();
        };
        item.DropDownItems.Add(trayItem);

        var notificationItem = new TrayCommand(AppText.Get("MenuWarnings"), "\uEA8F", toggle: true)
        {
            CheckOnClick = true,
            Checked = preferences.LowBatteryNotifications,
            ToolTipText = AppText.Get("DeviceWarningAlerts")
        };
        notificationItem.CheckedChanged += (_, _) =>
        {
            preferences.LowBatteryNotifications = notificationItem.Checked;
            if (!notificationItem.Checked)
            {
                _lowBatteryNotifications.Remove(device.Id);
            }
            SaveDeviceSettings(updateIcon: false);
        };
        item.DropDownItems.Add(notificationItem);
        var thresholdMenu = new TrayCommand(AppText.Format("LowBatteryThreshold",
            preferences.EffectiveThreshold(_settings.LowBatteryThreshold)), "\uE9D2");
        foreach (var threshold in new int?[] { null, 5, 10, 15, 20, 25, 30, 40, 50 })
        {
            var option = new TrayCommand(threshold.HasValue ? $"{threshold}%" : AppText.Get("InheritThreshold"))
                { Checked = preferences.LowBatteryThreshold == threshold };
            option.Click += (_, _) =>
            {
                preferences.LowBatteryThreshold = threshold;
                SaveDeviceSettings();
                ShowLowBatteryNotificationIfNeeded();
            };
            thresholdMenu.DropDownItems.Add(option);
        }
        item.DropDownItems.Add(thresholdMenu);

        var visibleItem = new TrayCommand(AppText.Get("ShowInList"), "\uE7B3", toggle: true)
        {
            CheckOnClick = true,
            Checked = !preferences.IsHidden
        };
        visibleItem.CheckedChanged += (_, _) =>
        {
            preferences.IsHidden = !visibleItem.Checked;
            SaveDeviceSettings();
        };
        item.DropDownItems.Add(visibleItem);
        item.DropDownItems.Add(new ToolStripSeparator());
        var bluetooth = new TrayCommand(AppText.Get("MenuBluetooth"), "\uE702");
        bluetooth.Click += (_, _) => OpenBluetoothSettings();
        item.DropDownItems.Add(bluetooth);

        return item;
    }

    private ToolStripMenuItem? BuildHiddenDevicesMenu()
    {
        var hidden = _settings.Devices
            .Where(entry => entry.Value.IsHidden)
            .OrderBy(entry => entry.Value.CustomName ?? entry.Value.LastKnownName ?? entry.Key)
            .ToArray();
        if (hidden.Length == 0)
        {
            return null;
        }

        var menu = new TrayCommand(AppText.Format("HiddenDevices", hidden.Length), "\uED1A");
        foreach (var entry in hidden)
        {
            var preferences = entry.Value;
            var restoreItem = new TrayCommand(
                preferences.CustomName ?? preferences.LastKnownName ?? AppText.Get("UnknownDevice"));
            restoreItem.Click += (_, _) =>
            {
                preferences.IsHidden = false;
                SaveDeviceSettings();
            };
            menu.DropDownItems.Add(restoreItem);
        }

        return menu;
    }
}

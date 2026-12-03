using System.Diagnostics;
using BTChargeIndicator.Localization;
using BTChargeIndicator.Models;
using BTChargeIndicator.Services;
using BTChargeIndicator.Settings;

namespace BTChargeIndicator.UI;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly BluetoothBatteryService _bluetoothService = new();
    private readonly BluetoothDeviceWatcher _deviceWatcher = new();
    private readonly DeviceConnectionTracker _connectionTracker = new(GetDeviceKey);
    private readonly ConnectionNotificationPresenter _connectionNotifications = new();
    private readonly UpdateService _updateService = new();
    private readonly SettingsStore _settingsStore = new();
    private readonly NotifyIcon _notifyIcon;
    private readonly Bitmap _appLogo = AppBranding.CreateLogoBitmap(24);
    private readonly System.Windows.Forms.Timer _refreshTimer;
    private readonly System.Windows.Forms.Timer _deviceChangeTimer;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly HashSet<string> _lowBatteryNotifications = new(StringComparer.OrdinalIgnoreCase);
    // Images are shared across rebuilt menus and owned by this context.
    private readonly Dictionary<(TrayIconStyle Style, int Threshold), Bitmap> _trayIconPreviews = [];

    private readonly BatteryHistory _history = new();
    private long _sessionBoundary;
    private long _handledBoundary;
    private TrayReading _rendered;
    private readonly List<(NotifyIcon Tray, Icon Image)> _extraIcons = [];
    private TrayReading[] _extraStates = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> _reconnections =
        new(StringComparer.OrdinalIgnoreCase);

    private AppSettings _settings;
    private IReadOnlyList<BluetoothBatteryDevice> _devices = [];
    private BluetoothAvailability _availability = BluetoothAvailability.Available;
    private string? _lastErrorMessage;
    private DateTime? _lastUpdated;
    private ReleaseInfo? _availableRelease;
    private Icon? _currentIcon;
    private bool _isExiting;
    private bool _automaticUpdateCheckStarted;
    private bool _isCheckingUpdates;
    private int _pendingDeviceChanges;
    private bool _processingDeviceChanges;
    private bool _deviceChangeRefreshPending;
    private bool _connectionRefreshPending;
    private DateTime? _connectionRetryAt;

    public TrayApplicationContext()
    {
        _settings = _settingsStore.Load();
        AppText.Apply(_settings.Language);
        DesktopNotificationService.Initialize();
        _currentIcon = TrayIconRenderer.Create(
            null,
            _settings.IconStyle,
            _settings.LowBatteryThreshold);
        _notifyIcon = new NotifyIcon
        {
            Icon = _currentIcon,
            Text = AppText.Get("Loading"),
            Visible = true,
            ContextMenuStrip = BuildContextMenu()
        };
        _notifyIcon.MouseClick += NotifyIcon_MouseClick;
        _notifyIcon.DoubleClick += (_, _) => OpenBluetoothSettings();
        _connectionNotifications.Idle += ConnectionNotifications_Idle;

        _refreshTimer = new System.Windows.Forms.Timer
        {
            Interval = _settings.RefreshIntervalSeconds * 1000,
            Enabled = true
        };
        _refreshTimer.Tick += async (_, _) => await RefreshAsync();

        _deviceChangeTimer = new System.Windows.Forms.Timer
        {
            Interval = 500,
            Enabled = true
        };
        _deviceChangeTimer.Tick += async (_, _) => await ProcessDeviceChangesAsync();
        _deviceWatcher.Changed += DeviceWatcher_Changed;
        Microsoft.Win32.SystemEvents.PowerModeChanged += PowerChanged;
        _deviceWatcher.Reconnected += RecordReconnect;
        _deviceWatcher.Start();

        _ = RefreshAsync(refreshGattBattery: true);
    }

    private void RecordReconnect(string id) => _reconnections[id] = DateTimeOffset.UtcNow;

    private void PowerChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs args)
    {
        if (args.Mode is Microsoft.Win32.PowerModes.Suspend or Microsoft.Win32.PowerModes.Resume)
        {
            Interlocked.Increment(ref _sessionBoundary);
            Interlocked.Or(ref _pendingDeviceChanges, (int)BluetoothDeviceChangeKind.Connected);
        }
    }

    private void DeviceWatcher_Changed(BluetoothDeviceChangeKind change)
    {
        // DeviceWatcher callbacks run on worker threads; the timer consumes the
        // flags on the UI thread and coalesces Classic/BLE notifications.
        Interlocked.Or(ref _pendingDeviceChanges, (int)change);
    }

    private async Task ProcessDeviceChangesAsync()
    {
        if (_isExiting || _processingDeviceChanges)
        {
            return;
        }

        _processingDeviceChanges = true;
        try
        {
            var boundary = Interlocked.Read(ref _sessionBoundary);
            if (_handledBoundary != boundary)
            {
                _history.EndSessions();
                _bluetoothService.ResetGattSession();
                _handledBoundary = boundary;
                UpdateTrayIcon();
            }
            if (!_extraStates.SequenceEqual(ExtraStates()) || _rendered != ReadingFor(TrayDevice()))
            {
                UpdateTrayIcon();
                ReplaceContextMenu();
            }
            var changes = (BluetoothDeviceChangeKind)Interlocked.Exchange(ref _pendingDeviceChanges, 0);
            _deviceChangeRefreshPending |= changes != BluetoothDeviceChangeKind.None;
            _connectionRefreshPending |= (changes & BluetoothDeviceChangeKind.Connected) ==
                                         BluetoothDeviceChangeKind.Connected;
            var retryDue = _connectionRetryAt.HasValue && DateTime.UtcNow >= _connectionRetryAt.Value;
            if (!_deviceChangeRefreshPending && !retryDue)
            {
                return;
            }

            if (!await RefreshAsync(refreshGattBattery: _connectionRefreshPending || retryDue) || _isExiting)
            {
                // Keep the request if a manual or scheduled scan is in progress.
                return;
            }

            _deviceChangeRefreshPending = false;
            if (_connectionRefreshPending)
            {
                // HFP/PnP battery data can arrive after the connection event.
                _connectionRefreshPending = false;
                _connectionRetryAt = DateTime.UtcNow.AddSeconds(5);
            }
            else if (retryDue)
            {
                _connectionRetryAt = null;
            }
        }
        finally
        {
            _processingDeviceChanges = false;
        }
    }

    private async Task<bool> RefreshAsync(bool refreshGattBattery = false)
    {
        if (_isExiting || !await _refreshLock.WaitAsync(0))
        {
            return false;
        }

        try
        {
            SetTrayText(AppText.Get("Refreshing"));
            var boundary = Interlocked.Read(ref _sessionBoundary);
            var start = DateTimeOffset.UtcNow;
            var result = await _bluetoothService.ScanAsync(refreshGattBattery);
            if (_isExiting)
            {
                return true;
            }
            if (boundary != Interlocked.Read(ref _sessionBoundary))
            {
                _bluetoothService.ResetGattSession();
                return false;
            }
            if (_handledBoundary != boundary || result.Availability != BluetoothAvailability.Available)
                _history.EndSessions();
            _handledBoundary = boundary;
            if (result.Availability == BluetoothAvailability.Available)
            {
                _history.ForgetMissing(result.Devices.Select(GetDeviceKey));
                var saveReadings = false;
                _devices = result.Devices.Select(d =>
                {
                    var key = GetDeviceKey(d);
                    if (_reconnections.TryRemove(d.Id, out var connectedAt))
                        _history.EndSession(key, connectedAt);
                    var preferences = GetDevicePreferences(d);
                    if (preferences.LastReading is { Percent: >= 0 and <= 100 } saved)
                        _history.Restore(key, d with { BatteryPercent = saved.Percent, MeasuredAt = saved.Time,
                            Components = saved.Components, BatterySource = saved.Source });
                    var resultDevice = _history.Observe(key, d, start);
                    if (resultDevice.MeasuredAt is { } time && resultDevice.BatteryPercent is int value)
                    {
                        var reading = new SavedBatteryReading(value, time, resultDevice.BatterySource, resultDevice.Components);
                        if (preferences.LastReading != reading)
                        {
                            preferences.LastReading = reading;
                            saveReadings = true;
                        }
                    }
                    return resultDevice;
                }).ToArray();
                if (_settings.SelectedTrayDevice is { } selectedKey && !_settings.TraySelectionMissing &&
                    !_devices.Any(d => StringComparer.OrdinalIgnoreCase.Equals(GetDeviceKey(d), selectedKey)))
                {
                    _settings.TraySelectionMissing = true;
                    saveReadings = true;
                }
                if (saveReadings) _settingsStore.Save(_settings);
            }
            else
            {
                _devices = _devices.Select(d => d with { IsConnected = null, Attempt = result.Availability is BluetoothAvailability.Error or BluetoothAvailability.AccessDenied ? ReadingAttempt.Error : ReadingAttempt.NoData }).ToArray();
            }
            _availability = result.Availability;
            _lastErrorMessage = result.ErrorMessage;
            _lastUpdated = DateTime.Now;

            ShowConnectionNotifications();

            UpdateTrayIcon();
            ReplaceContextMenu();
            ShowLowBatteryNotificationIfNeeded();

            if (!_automaticUpdateCheckStarted)
            {
                _automaticUpdateCheckStarted = true;
                _ = CheckForUpdatesIfNeededAsync();
            }
            return true;
        }
        finally
        {
            _refreshLock.Release();
            if (_isExiting)
            {
                _bluetoothService.Dispose();
                _refreshLock.Dispose();
            }
        }
    }

    private void ShowConnectionNotifications()
    {
        var changes = _connectionTracker.Observe(_availability == BluetoothAvailability.Available ? _devices : [], _availability);
        if (!_settings.ConnectionNotifications) return;
        foreach (var change in changes)
        {
            if (GetDevicePreferences(change.Device).IsHidden) continue;
            _connectionNotifications.Show(new ConnectionNotification(GetDeviceKey(change.Device),
                GetDisplayName(change.Device), change.IsConnected, IsCurrent(change.Device) ? change.Device.BatteryPercent : null));
        }
    }

    private void ShowConnectionPreview(bool connected)
    {
        var device = GetVisibleDevices().FirstOrDefault(item => item.IsConnected is true);
        _connectionNotifications.Show(new ConnectionNotification("preview",
            device is null ? AppText.Get("PreviewDevice") : GetDisplayName(device), connected,
            device is null ? 76 : device.BatteryPercent));
    }

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = true,
            MinimumSize = new Size(310, 0)
        };

        var title = new ToolStripLabel("BT Charge Indicator")
        {
            Image = _appLogo,
            ImageScaling = ToolStripItemImageScaling.None,
            Padding = new Padding(0, 4, 0, 4),
            Font = new Font(SystemFonts.MenuFont ?? SystemFonts.DefaultFont, FontStyle.Bold)
        };
        menu.Items.Add(title);
        menu.Items.Add(BuildStatusItem());
        menu.Items.Add(new ToolStripSeparator());

        var visibleDevices = GetVisibleDevices();
        if (visibleDevices.Count == 0)
        {
            menu.Items.Add(new ToolStripMenuItem(
                _devices.Count == 0 ? GetEmptyStateText() : AppText.Get("AllDevicesHidden"))
            {
                Enabled = false
            });

            if (_availability == BluetoothAvailability.Error && !string.IsNullOrWhiteSpace(_lastErrorMessage))
            {
                var detailsItem = new ToolStripMenuItem(AppText.Get("ErrorDetails"));
                detailsItem.Click += (_, _) => MessageBox.Show(
                    AppText.Format("ErrorWithLog", _lastErrorMessage, AppLogger.LogPath),
                    AppText.Get("BluetoothError"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                menu.Items.Add(detailsItem);
            }
        }
        else
        {
            foreach (var device in visibleDevices)
            {
                menu.Items.Add(BuildDeviceMenuItem(device));
            }
        }

        var hiddenDevicesMenu = BuildHiddenDevicesMenu();
        if (hiddenDevicesMenu is not null)
        {
            menu.Items.Add(hiddenDevicesMenu);
        }

        menu.Items.Add(new ToolStripSeparator());

        var refreshItem = new ToolStripMenuItem(AppText.Get("RefreshNow"));
        refreshItem.Click += async (_, _) => await RefreshAsync(refreshGattBattery: true);
        menu.Items.Add(refreshItem);

        var bluetoothSettingsItem = new ToolStripMenuItem(AppText.Get("BluetoothSettings"));
        bluetoothSettingsItem.Click += (_, _) => OpenBluetoothSettings();
        menu.Items.Add(bluetoothSettingsItem);

        var lowLatencyItem = new ToolStripMenuItem(AppText.Get("LowLatencyMenu"))
        {
            ToolTipText = AppText.Get("LowLatencyTooltip")
        };
        lowLatencyItem.Click += (_, _) => ShowLowLatencyModeHelp();
        menu.Items.Add(lowLatencyItem);

        menu.Items.Add(BuildLanguageMenu());
        menu.Items.Add(BuildRefreshIntervalMenu());
        var sourceMenu = new ToolStripMenuItem(AppText.Get("TraySource"));
        AddSource(null, AppText.Get("TrayMinimum"));
        foreach (var candidate in _devices.Where(d => GetDevicePreferences(d).IncludeInTrayIcon))
            AddSource(GetDeviceKey(candidate), GetDisplayName(candidate));
        void AddSource(string? key, string caption)
        {
            var item = new ToolStripMenuItem(caption) { Checked = !_settings.SeparateTrayIcons && !_settings.TraySelectionMissing && StringComparer.OrdinalIgnoreCase.Equals(key, _settings.SelectedTrayDevice) };
            item.Click += (_, _) => { _settings.SeparateTrayIcons = false; _settings.SelectedTrayDevice = key; _settings.TraySelectionMissing = false; SaveDeviceSettings(); };
            sourceMenu.DropDownItems.Add(item);
        }
        var separate = new ToolStripMenuItem(AppText.Get("SeparateIcons")) { Checked = _settings.SeparateTrayIcons };
        separate.Click += (_, _) => { _settings.SeparateTrayIcons = !_settings.SeparateTrayIcons; SaveDeviceSettings(); };
        sourceMenu.DropDownItems.Add(separate);
        var choices = new ToolStripMenuItem(AppText.Get("ChooseTrayDevices"));
        var keys = _devices.Select(GetDeviceKey).Concat(_settings.TrayDeviceKeys).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var key in keys)
        {
            var selected = _settings.TrayDeviceKeys.Contains(key, StringComparer.OrdinalIgnoreCase);
            _settings.Devices.TryGetValue(key, out var prefs);
            var choice = new ToolStripMenuItem(prefs?.CustomName ?? prefs?.LastKnownName ?? AppText.Get("ChooseAgain"))
            {
                Checked = selected, Enabled = selected || _settings.TrayDeviceKeys.Count < 3
            };
            choice.Click += (_, _) =>
            {
                if (selected) _settings.TrayDeviceKeys.RemoveAll(k => StringComparer.OrdinalIgnoreCase.Equals(k, key));
                else if (_settings.TrayDeviceKeys.Count < 3) _settings.TrayDeviceKeys.Add(key);
                SaveDeviceSettings();
            };
            choices.DropDownItems.Add(choice);
        }
        sourceMenu.DropDownItems.Add(choices);
        menu.Items.Add(sourceMenu);
        menu.Items.Add(BuildTrayIconStyleMenu());
        menu.Items.Add(BuildLowBatteryThresholdMenu());

        var notificationsItem = new ToolStripMenuItem(AppText.Get("LowBatteryNotifications"))
        {
            CheckOnClick = true,
            Checked = _settings.LowBatteryNotifications
        };
        notificationsItem.CheckedChanged += (_, _) =>
        {
            _settings.LowBatteryNotifications = notificationsItem.Checked;
            if (!notificationsItem.Checked)
            {
                _lowBatteryNotifications.Clear();
            }
            _settingsStore.Save(_settings);
        };
        menu.Items.Add(notificationsItem);

        var connectionMenu = new ToolStripMenuItem(AppText.Get("DeviceConnections"));
        var connectionNotificationsItem = new ToolStripMenuItem(AppText.Get("ShowAnimation"))
        {
            CheckOnClick = true,
            Checked = _settings.ConnectionNotifications
        };
        connectionNotificationsItem.CheckedChanged += (_, _) =>
        {
            _settings.ConnectionNotifications = connectionNotificationsItem.Checked;
            if (!_settings.ConnectionNotifications) _connectionNotifications.Clear();
            _settingsStore.Save(_settings);
        };
        connectionMenu.DropDownItems.Add(connectionNotificationsItem);
        var previewConnectionItem = new ToolStripMenuItem(AppText.Get("PreviewConnection"));
        previewConnectionItem.Click += (_, _) => ShowConnectionPreview(true);
        connectionMenu.DropDownItems.Add(previewConnectionItem);
        var previewDisconnectionItem = new ToolStripMenuItem(AppText.Get("PreviewDisconnection"));
        previewDisconnectionItem.Click += (_, _) => ShowConnectionPreview(false);
        connectionMenu.DropDownItems.Add(previewDisconnectionItem);
        menu.Items.Add(connectionMenu);

        var autoStartItem = new ToolStripMenuItem(AppText.Get("StartWithWindows"))
        {
            CheckOnClick = true,
            Checked = AutoStartManager.IsEnabled
        };
        var isRevertingAutoStart = false;
        autoStartItem.CheckedChanged += (_, _) =>
        {
            if (isRevertingAutoStart)
            {
                return;
            }

            try
            {
                AutoStartManager.SetEnabled(autoStartItem.Checked);
            }
            catch (Exception ex)
            {
                isRevertingAutoStart = true;
                autoStartItem.Checked = !autoStartItem.Checked;
                isRevertingAutoStart = false;
                MessageBox.Show(
                    AppText.Format("AutoStartError", ex.Message),
                    "BT Charge Indicator",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        };
        menu.Items.Add(autoStartItem);

        var automaticUpdatesItem = new ToolStripMenuItem(AppText.Get("AutomaticUpdates"))
        {
            CheckOnClick = true,
            Checked = _settings.CheckForUpdatesAutomatically
        };
        automaticUpdatesItem.CheckedChanged += (_, _) =>
        {
            _settings.CheckForUpdatesAutomatically = automaticUpdatesItem.Checked;
            _settingsStore.Save(_settings);
        };
        menu.Items.Add(automaticUpdatesItem);

        var updateItem = new ToolStripMenuItem(
            _availableRelease is null
                ? (_isCheckingUpdates ? AppText.Get("CheckingUpdates") : AppText.Get("CheckUpdates"))
                : AppText.Format("VersionAvailable", _availableRelease.Tag))
        {
            Enabled = !_isCheckingUpdates
        };
        updateItem.Click += async (_, _) =>
        {
            if (_availableRelease is not null)
            {
                OpenUrl(_availableRelease.Url);
                return;
            }

            await CheckForUpdatesAsync(showResult: true);
        };
        menu.Items.Add(updateItem);

        menu.Items.Add(new ToolStripSeparator());

        var aboutItem = new ToolStripMenuItem(AppText.Get("About"));
        aboutItem.Click += (_, _) => MessageBox.Show(
            AppText.Format("AboutText", Application.ProductVersion),
            AppText.Get("About"),
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
        menu.Items.Add(aboutItem);

        var exitItem = new ToolStripMenuItem(AppText.Get("Exit"));
        exitItem.Click += (_, _) => ExitThread();
        menu.Items.Add(exitItem);

        return menu;
    }

    private ToolStripMenuItem BuildStatusItem()
    {
        var status = _availability switch
        {
            BluetoothAvailability.TurnedOff => AppText.Get("BluetoothOff"),
            BluetoothAvailability.NotFound => AppText.Get("AdapterNotFound"),
            BluetoothAvailability.AccessDenied => AppText.Get("BluetoothAccessDenied"),
            BluetoothAvailability.Error => AppText.Get("DataUnavailable"),
            _ when _lastUpdated.HasValue => AppText.Format("UpdatedAt", _lastUpdated),
            _ => AppText.Get("ReadingData")
        };

        return new ToolStripMenuItem(status)
        {
            Enabled = false,
            ToolTipText = _lastErrorMessage ?? string.Empty
        };
    }

    private ToolStripMenuItem BuildDeviceMenuItem(BluetoothBatteryDevice device)
    {
        var preferences = GetDevicePreferences(device);
        var item = new ToolStripMenuItem(FormatDevice(device))
        {
            ToolTipText = device.IsConnected switch
            {
                true => AppText.Get("Connected"),
                false => AppText.Get("NotConnected"),
                _ => AppText.Get("ConnectionUnknown")
            }
        };

        var openItem = new ToolStripMenuItem(AppText.Get("BluetoothSettings"));
        openItem.Click += (_, _) => OpenBluetoothSettings();
        item.DropDownItems.Add(openItem);

        var diagnosticsItem = new ToolStripMenuItem(AppText.Get("DeviceDiagnosticsMenu"));
        diagnosticsItem.Click += async (_, _) => await ShowDeviceDiagnosticsAsync(device);
        item.DropDownItems.Add(diagnosticsItem);

        var renameItem = new ToolStripMenuItem(AppText.Get("Rename"));
        renameItem.Click += (_, _) =>
        {
            var value = TextPrompt.Show(
                AppText.Get("DeviceName"),
                AppText.Get("RenamePrompt"),
                preferences.CustomName ?? device.Name);
            if (value is null)
            {
                return;
            }

            preferences.CustomName = string.IsNullOrWhiteSpace(value) ||
                                     string.Equals(value, device.Name, StringComparison.CurrentCulture)
                ? null
                : value;
            SaveDeviceSettings();
        };
        item.DropDownItems.Add(renameItem);
        item.DropDownItems.Add(new ToolStripSeparator());

        var trayItem = new ToolStripMenuItem(AppText.Get("IncludeInTrayIcon"))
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

        var notificationItem = new ToolStripMenuItem(AppText.Get("DeviceLowBatteryNotifications"))
        {
            CheckOnClick = true,
            Checked = preferences.LowBatteryNotifications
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
        var thresholdMenu = new ToolStripMenuItem(AppText.Format("LowBatteryThreshold",
            preferences.EffectiveThreshold(_settings.LowBatteryThreshold)));
        foreach (var threshold in new int?[] { null, 5, 10, 15, 20, 25, 30, 40, 50 })
        {
            var option = new ToolStripMenuItem(threshold.HasValue ? $"{threshold}%" : AppText.Get("InheritThreshold"))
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

        var visibleItem = new ToolStripMenuItem(AppText.Get("ShowInList"))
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

        var menu = new ToolStripMenuItem(AppText.Format("HiddenDevices", hidden.Length));
        foreach (var entry in hidden)
        {
            var preferences = entry.Value;
            var restoreItem = new ToolStripMenuItem(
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

    private ToolStripMenuItem BuildLanguageMenu()
    {
        var menu = new ToolStripMenuItem(AppText.Get("Language"));
        foreach (var (language, key) in new[]
                 {
                     (AppLanguage.Auto, "LanguageAuto"),
                     (AppLanguage.Russian, "LanguageRussian"),
                     (AppLanguage.English, "LanguageEnglish")
                 })
        {
            var item = new ToolStripMenuItem(AppText.Get(key))
            {
                Checked = _settings.Language == language
            };
            item.Click += (_, _) =>
            {
                _settings.Language = language;
                _settingsStore.Save(_settings);
                AppText.Apply(language);
                UpdateTrayIcon();
                ReplaceContextMenu();
                _connectionNotifications.RefreshLanguage();
            };
            menu.DropDownItems.Add(item);
        }
        return menu;
    }

    private ToolStripMenuItem BuildLowBatteryThresholdMenu()
    {
        var menu = new ToolStripMenuItem(AppText.Format("LowBatteryThreshold", _settings.LowBatteryThreshold));
        foreach (var threshold in new[] { 10, 15, 20, 25, 30, 40, 50 })
        {
            var item = new ToolStripMenuItem($"{threshold}%")
            {
                Checked = _settings.LowBatteryThreshold == threshold
            };
            item.Click += (_, _) =>
            {
                _settings.LowBatteryThreshold = threshold;
                _settingsStore.Save(_settings);
                _lowBatteryNotifications.Clear();
                UpdateTrayIcon();
                ReplaceContextMenu();
            };
            menu.DropDownItems.Add(item);
        }

        return menu;
    }

    private ToolStripMenuItem BuildRefreshIntervalMenu()
    {
        var intervalMenu = new ToolStripMenuItem(AppText.Get("RefreshInterval"));
        AddIntervalItem(intervalMenu, AppText.Get("Seconds30"), 30);
        AddIntervalItem(intervalMenu, AppText.Get("Minute1"), 60);
        AddIntervalItem(intervalMenu, AppText.Get("Minutes5"), 300);
        return intervalMenu;
    }

    private void AddIntervalItem(ToolStripMenuItem parent, string text, int seconds)
    {
        var item = new ToolStripMenuItem(text)
        {
            Checked = _settings.RefreshIntervalSeconds == seconds
        };
        item.Click += (_, _) =>
        {
            _settings.RefreshIntervalSeconds = seconds;
            _settingsStore.Save(_settings);
            _refreshTimer.Interval = seconds * 1000;
            ReplaceContextMenu();
        };
        parent.DropDownItems.Add(item);
    }

    private ToolStripMenuItem BuildTrayIconStyleMenu()
    {
        var styleMenu = new ToolStripMenuItem(AppText.Get("TrayIconStyle"));
        if (styleMenu.DropDown is ToolStripDropDownMenu dropDown)
        {
            dropDown.ShowImageMargin = true;
            dropDown.ShowCheckMargin = true;
            dropDown.ImageScalingSize = new Size(20, 20);
        }
        AddTrayIconStyleItem(styleMenu, AppText.Get("StylePercentage"), TrayIconStyle.Percentage);
        AddTrayIconStyleItem(styleMenu, AppText.Get("StyleBattery"), TrayIconStyle.Battery);
        AddTrayIconStyleItem(styleMenu, AppText.Get("StyleRing"), TrayIconStyle.Ring);
        AddTrayIconStyleItem(styleMenu, AppText.Get("StyleSegmentedRing"), TrayIconStyle.SegmentedRing);
        AddTrayIconStyleItem(styleMenu, AppText.Get("StyleBars"), TrayIconStyle.Bars);
        AddTrayIconStyleItem(styleMenu, AppText.Get("StyleVerticalBattery"), TrayIconStyle.VerticalBattery);
        AddTrayIconStyleItem(styleMenu, AppText.Get("StyleMinimal"), TrayIconStyle.Minimal);
        AddTrayIconStyleItem(styleMenu, AppText.Get("StyleCapsule"), TrayIconStyle.Capsule);
        AddTrayIconStyleItem(styleMenu, AppText.Get("StyleGradient"), TrayIconStyle.Gradient);
        AddTrayIconStyleItem(styleMenu, AppText.Get("StyleGauge"), TrayIconStyle.Gauge);
        return styleMenu;
    }

    private void AddTrayIconStyleItem(ToolStripMenuItem parent, string text, TrayIconStyle style)
    {
        var key = (style, _settings.LowBatteryThreshold);
        if (!_trayIconPreviews.TryGetValue(key, out var preview))
        {
            preview = TrayIconRenderer.CreateBitmap(73, style, _settings.LowBatteryThreshold);
            _trayIconPreviews.Add(key, preview);
        }
        var item = new ToolStripMenuItem(text)
        {
            Checked = _settings.IconStyle == style,
            Image = preview
        };
        item.Click += (_, _) =>
        {
            _settings.IconStyle = style;
            _settingsStore.Save(_settings);
            UpdateTrayIcon();
            ReplaceContextMenu();
        };
        parent.DropDownItems.Add(item);
    }

    private void ReplaceContextMenu()
    {
        var previous = _notifyIcon.ContextMenuStrip;
        _notifyIcon.ContextMenuStrip = BuildContextMenu();
        foreach (var extra in _extraIcons) extra.Tray.ContextMenuStrip = _notifyIcon.ContextMenuStrip;
        previous?.Dispose();
        // Release outdated previews only after the menu using them is disposed.
        foreach (var key in _trayIconPreviews.Keys
                     .Where(key => key.Threshold != _settings.LowBatteryThreshold).ToArray())
        {
            _trayIconPreviews[key].Dispose();
            _trayIconPreviews.Remove(key);
        }
    }

    private void UpdateTrayIcon()
    {
        _rendered = ReadingFor(TrayDevice());
        var previousIcon = _currentIcon;
        _currentIcon = TrayIconRenderer.Create(_rendered.Device?.BatteryPercent, _settings.IconStyle,
            _rendered.Threshold, lastKnown: !_rendered.Current);
        _notifyIcon.Icon = _currentIcon;
        previousIcon?.Dispose();

        SetTrayText(BuildToolTip());
        RefreshExtraIcons();
    }

    private IEnumerable<BluetoothBatteryDevice> SeparateDevices()
    {
        if (!_settings.SeparateTrayIcons || _availability != BluetoothAvailability.Available) yield break;
        foreach (var key in _settings.TrayDeviceKeys)
        {
            var d = _devices.FirstOrDefault(d => d.IsConnected == true &&
                StringComparer.OrdinalIgnoreCase.Equals(key, GetDeviceKey(d)));
            if (d is not null) yield return d;
        }
    }

    private TrayReading ReadingFor(BluetoothBatteryDevice? device) => TrayReading.For(device,
        device is not null && IsCurrent(device), device is null ? null : GetDevicePreferences(device),
        _settings.LowBatteryThreshold);

    private TrayReading[] ExtraStates() =>
        SeparateDevices().Skip(1).Select(d => ReadingFor(d)).ToArray();

    private void RemoveLastExtra()
    {
        var extra = _extraIcons[^1];
        extra.Tray.Visible = false;
        extra.Tray.ContextMenuStrip = null;
        extra.Tray.Dispose();
        extra.Image.Dispose();
        _extraIcons.RemoveAt(_extraIcons.Count - 1);
    }

    private void RefreshExtraIcons()
    {
        _extraStates = ExtraStates();
        while (_extraIcons.Count > _extraStates.Length) RemoveLastExtra();
        for (var i = 0; i < _extraStates.Length; i++)
        {
            var (selected, current, threshold) = _extraStates[i];
            var device = selected!;
            var image = TrayIconRenderer.Create(device.BatteryPercent, _settings.IconStyle,
                threshold, lastKnown: !current);
            if (i == _extraIcons.Count)
            {
                var tray = new NotifyIcon { ContextMenuStrip = _notifyIcon.ContextMenuStrip, Icon = image };
                tray.MouseClick += NotifyIcon_MouseClick;
                tray.DoubleClick += (_, _) => OpenBluetoothSettings();
                _extraIcons.Add((tray, image));
            }
            else
            {
                var previous = _extraIcons[i];
                previous.Tray.Icon = image;
                previous.Image.Dispose();
                _extraIcons[i] = (previous.Tray, image);
            }
            var tip = DeviceToolTip(device);
            _extraIcons[i].Tray.Text = tip.Length <= 63 ? tip : tip[..60] + "…";
            _extraIcons[i].Tray.Visible = true;
        }
    }

    private string BuildToolTip()
    {
        if (_availability == BluetoothAvailability.TurnedOff)
        {
            return AppText.Get("TooltipBluetoothOff");
        }

        if (_availability != BluetoothAvailability.Available) return GetEmptyStateText();
        var current = TrayDevice();
        if (current is not null) return DeviceToolTip(current);
        if (_settings.SeparateTrayIcons) return AppText.Get("NoSelectedOnline");
        if (_settings.SelectedTrayDevice is { } key)
        {
            if (_settings.TraySelectionMissing) return AppText.Get("ChooseAgain");
            var selected = _devices.FirstOrDefault(d => StringComparer.OrdinalIgnoreCase.Equals(GetDeviceKey(d), key));
            if (selected is null) return AppText.Get("ChooseAgain");
            var reason = selected.IsConnected == false ? AppText.Get("NotConnectedState") : ReadingStatus(selected);
            return $"{GetDisplayName(selected)}: {reason}";
        }
        return _devices.Count == 0 ? AppText.Get("TooltipNoDevices") :
            AppText.Format("TooltipBatteryUnavailable", _devices.Count(d => GetDevicePreferences(d).IncludeInTrayIcon));
    }

    private bool IsCurrent(BluetoothBatteryDevice device) =>
        _availability == BluetoothAvailability.Available && _handledBoundary == Interlocked.Read(ref _sessionBoundary) &&
        !_reconnections.ContainsKey(device.Id) && _history.IsCurrent(GetDeviceKey(device), DateTimeOffset.UtcNow);

    private string DeviceToolTip(BluetoothBatteryDevice d)
    {
        var status = IsCurrent(d) ? AppText.Get("CurrentReading") :
            d.BatteryPercent.HasValue ? AppText.Get("LastKnown") : AppText.Get("NoData");
        var value = d.BatteryPercent.HasValue ? $" {d.BatteryPercent}%" : "";
        return $"{status}{value} · {GetDisplayName(d)}";
    }

    private BluetoothBatteryDevice? TrayDevice()
    {
        if (_settings.SeparateTrayIcons) return SeparateDevices().FirstOrDefault();
        if (_settings.TraySelectionMissing || _availability != BluetoothAvailability.Available) return null;
        var eligible = _devices.Where(d => d.IsConnected == true && d.BatteryPercent.HasValue &&
            GetDevicePreferences(d).IncludeInTrayIcon);
        return BatteryHistory.Select(eligible.Where(IsCurrent), _settings.SelectedTrayDevice, GetDeviceKey)
            ?? BatteryHistory.Select(eligible, _settings.SelectedTrayDevice, GetDeviceKey);
    }

    private string ReadingStatus(BluetoothBatteryDevice d) =>
        _availability != BluetoothAvailability.Available ? GetEmptyStateText() :
        d.ReadFailed ? AppText.Get("DeviceReadError") :
        IsCurrent(d) ? AppText.Get("CurrentReading") :
        d.BatteryPercent.HasValue ? AppText.Get("LastKnown") : AppText.Get("NoData");

    private void SetTrayText(string text)
    {
        _notifyIcon.Text = text.Length <= 63 ? text : text[..60] + "…";
    }

    private IReadOnlyList<BluetoothBatteryDevice> GetVisibleDevices()
    {
        return _devices
            .Where(device => !GetDevicePreferences(device).IsHidden)
            .ToArray();
    }

    private DevicePreferences GetDevicePreferences(BluetoothBatteryDevice device)
    {
        var key = GetDeviceKey(device);
        if (!_settings.Devices.TryGetValue(key, out var preferences))
        {
            preferences = new DevicePreferences();
            _settings.Devices[key] = preferences;
        }

        preferences.LastKnownName = device.Name;
        return preferences;
    }

    private static string GetDeviceKey(BluetoothBatteryDevice device)
    {
        if (!string.IsNullOrWhiteSpace(device.Address))
        {
            return $"address:{device.Address.Trim()}";
        }

        if (device.ContainerId.HasValue)
        {
            return $"container:{device.ContainerId.Value:D}";
        }

        return $"id:{device.Id}";
    }

    private string GetDisplayName(BluetoothBatteryDevice device)
    {
        return GetDevicePreferences(device).CustomName ?? device.Name;
    }

    private static string FormatBatteryComponents(BatteryComponents? components)
    {
        if (components is null)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        if (components.LeftPercent.HasValue)
        {
            parts.Add(AppText.Format("ComponentBattery", AppText.Get("LeftShort"), components.LeftPercent));
        }
        if (components.RightPercent.HasValue)
        {
            parts.Add(AppText.Format("ComponentBattery", AppText.Get("RightShort"), components.RightPercent));
        }
        if (components.CasePercent.HasValue)
        {
            parts.Add(AppText.Format("ComponentBattery", AppText.Get("CaseShort"), components.CasePercent));
        }

        return parts.Count == 0 ? string.Empty : $"  [{string.Join(" · ", parts)}]";
    }

    private static string FormatBatterySummary(BluetoothBatteryDevice device)
    {
        if (device.Components is null)
        {
            return device.BatteryPercent is int percentage ? $"{percentage}%" : AppText.Get("NoData");
        }

        var formatted = FormatBatteryComponents(device.Components).Trim();
        return formatted.Length >= 2 && formatted[0] == '[' && formatted[^1] == ']'
            ? formatted[1..^1]
            : formatted;
    }

    private void SaveDeviceSettings(bool updateIcon = true)
    {
        _settingsStore.Save(_settings);
        if (updateIcon)
        {
            UpdateTrayIcon();
        }
        ReplaceContextMenu();
    }

    private async Task ShowDeviceDiagnosticsAsync(BluetoothBatteryDevice device)
    {
        var adapter = await BluetoothBatteryService.GetAdapterProductAsync();
        if (_isExiting) return;
        var connection = AppText.Get(device.IsConnected switch
        {
            true => "ConnectedState", false => "NotConnectedState", _ => "UnknownState"
        });
        var report = DiagnosticReport.Build(device, adapter, ReadingStatus(device), connection,
            AppText.Get("DiagnosticReport"), AppText.Get("Unspecified"));
        using var dialog = new Form { Text = AppText.Get("DeviceDiagnostics"), ClientSize = new Size(510, 325),
            StartPosition = FormStartPosition.CenterScreen, MinimizeBox = false, MaximizeBox = false };
        var body = new TextBox { Multiline = true, ReadOnly = true, Text = report,
            Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical };
        var copy = new Button { Text = AppText.Get("CopyDiagnostics"), Dock = DockStyle.Bottom, Height = 38 };
        copy.Click += (_, _) =>
        {
            try
            {
                var content = new Windows.ApplicationModel.DataTransfer.DataPackage();
                content.SetText(report);
                var options = new Windows.ApplicationModel.DataTransfer.ClipboardContentOptions
                    { IsAllowedInHistory = false, IsRoamable = false };
                if (!Windows.ApplicationModel.DataTransfer.Clipboard.SetContentWithOptions(content, options))
                    MessageBox.Show(dialog, AppText.Get("ClipboardUnavailable"));
            }
            catch (Exception)
            {
                MessageBox.Show(dialog, AppText.Get("ClipboardUnavailable"));
            }
        };
        dialog.Controls.Add(body);
        dialog.Controls.Add(copy);
        dialog.ShowDialog();
    }

    private async Task CheckForUpdatesIfNeededAsync()
    {
        if (!_settings.CheckForUpdatesAutomatically ||
            _settings.LastUpdateCheckUtc is DateTimeOffset lastCheck &&
            DateTimeOffset.UtcNow - lastCheck < TimeSpan.FromHours(24))
        {
            return;
        }

        await CheckForUpdatesAsync(showResult: false);
    }

    private async Task CheckForUpdatesAsync(bool showResult)
    {
        if (_isCheckingUpdates)
        {
            return;
        }

        _isCheckingUpdates = true;
        ReplaceContextMenu();
        try
        {
            var release = await _updateService.GetLatestReleaseAsync();
            _settings.LastUpdateCheckUtc = DateTimeOffset.UtcNow;
            _settingsStore.Save(_settings);

            if (release is not null && UpdateService.IsNewerThanCurrent(release))
            {
                _availableRelease = release;
                if (showResult)
                {
                    var open = MessageBox.Show(
                        AppText.Format("UpdatePrompt", release.Tag),
                        AppText.Get("UpdateTitle"),
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Information);
                    if (open == DialogResult.Yes)
                    {
                        OpenUrl(release.Url);
                    }
                }
                else if (!DesktopNotificationService.TryShow(
                             AppText.Get("UpdateAvailableTitle"),
                             AppText.Format("UpdateAvailableBody", release.Tag),
                             AppText.Get("OpenPage"),
                             release.Url))
                {
                    _notifyIcon.ShowBalloonTip(
                        5000,
                        AppText.Get("UpdateAvailableTitle"),
                        AppText.Format("UpdateAvailableBody", release.Tag),
                        ToolTipIcon.Info);
                }
            }
            else if (showResult)
            {
                MessageBox.Show(
                    AppText.Get("UpToDate"),
                    AppText.Get("UpdateTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("Update check failed.", ex);
            if (showResult)
            {
                MessageBox.Show(
                    AppText.Format("UpdateCheckError", ex.Message),
                    AppText.Get("UpdateTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
        finally
        {
            _isCheckingUpdates = false;
            if (!_isExiting)
            {
                ReplaceContextMenu();
            }
        }
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                AppText.Format("OpenLinkError", ex.Message),
                "BT Charge Indicator",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private string FormatDevice(BluetoothBatteryDevice device)
    {
        var connection = device.IsConnected switch
        {
            true => "●",
            false => "○",
            null => "◌"
        };
        var battery = device.BatteryPercent is int percent ? $"{percent,3}%" : "  — ";
        var components = FormatBatteryComponents(device.Components);
        return $"{connection}  {battery}   {GetDisplayName(device)}{components} · {ReadingStatus(device)}";
    }

    private string GetEmptyStateText()
    {
        return _availability switch
        {
            BluetoothAvailability.TurnedOff => AppText.Get("EnableBluetooth"),
            BluetoothAvailability.NotFound => AppText.Get("AdapterNotFound"),
            BluetoothAvailability.AccessDenied => AppText.Get("WindowsDeniedBluetooth"),
            BluetoothAvailability.Error => AppText.Get("DeviceReadError"),
            _ => AppText.Get("NoPairedDevices")
        };
    }

    private void ConnectionNotifications_Idle(object? sender, EventArgs e)
    {
        if (!_isExiting) ShowLowBatteryNotificationIfNeeded();
    }

    private void ShowLowBatteryNotificationIfNeeded()
    {
        var currentlyLow = _devices
            .Where(device => device is { IsConnected: true, BatteryPercent: not null } &&
                             GetDevicePreferences(device).ShouldWarn(device.BatteryPercent, IsCurrent(device), _settings.LowBatteryThreshold))
            .ToArray();

        var recoveredIds = _lowBatteryNotifications
            .Where(id => currentlyLow.All(device => !string.Equals(device.Id, id, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        foreach (var id in recoveredIds)
        {
            _lowBatteryNotifications.Remove(id);
        }

        // Re-evaluate after the final connection card closes. Do not mark devices
        // as notified while waiting: they may disconnect, recover, or be muted.
        if (!_settings.LowBatteryNotifications || _connectionNotifications.IsBusy)
        {
            return;
        }

        var newLowDevices = currentlyLow
            .Where(device => _lowBatteryNotifications.Add(device.Id))
            .ToArray();
        if (newLowDevices.Length == 0)
        {
            return;
        }

        var details = string.Join(", ", newLowDevices.Select(FormatLowBatteryDevice));
        if (!DesktopNotificationService.TryShow(
                AppText.Get("LowBatteryTitle"),
                details,
                AppText.Get("OpenBluetooth"),
                "ms-settings:bluetooth",
                allowSnooze: true))
        {
            _notifyIcon.ShowBalloonTip(
                5000,
                AppText.Get("LowBatteryTitle"),
                details,
                ToolTipIcon.Warning);
        }
    }

    private void NotifyIcon_MouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        var visibleDevices = GetVisibleDevices();
        var text = visibleDevices.Count == 0
            ? GetEmptyStateText()
            : string.Join(
                Environment.NewLine,
                visibleDevices.Take(5).Select(device =>
                    $"{GetDisplayName(device)}: {FormatBatterySummary(device)} · {ReadingStatus(device)}"));

        _notifyIcon.ShowBalloonTip(4000, "BT Charge Indicator", text, ToolTipIcon.Info);
    }

    private string FormatLowBatteryDevice(BluetoothBatteryDevice device)
    {
        if (device.Components is null)
        {
            return $"{GetDisplayName(device)}: {device.BatteryPercent}%";
        }

        var lowComponents = new[]
            {
                (Name: AppText.Get("LeftShort"), Percentage: device.Components.LeftPercent),
                (Name: AppText.Get("RightShort"), Percentage: device.Components.RightPercent),
                (Name: AppText.Get("CaseShort"), Percentage: device.Components.CasePercent)
            }
            .Where(component => component.Percentage.HasValue &&
                                component.Percentage <= GetDevicePreferences(device).EffectiveThreshold(_settings.LowBatteryThreshold))
            .Select(component => $"{component.Name} {component.Percentage}%")
            .ToArray();

        return lowComponents.Length == 0
            ? $"{GetDisplayName(device)}: {device.BatteryPercent}%"
            : $"{GetDisplayName(device)}: {string.Join(" · ", lowComponents)}";
    }

    private static void OpenBluetoothSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                AppText.Format("BluetoothSettingsError", ex.Message),
                "BT Charge Indicator",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private static void ShowLowLatencyModeHelp()
    {
        var openSettings = MessageBox.Show(
            AppText.Get("LowLatencyHelp"),
            AppText.Get("LowLatencyTitle"),
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Information);

        if (openSettings == DialogResult.Yes)
        {
            OpenBluetoothSettings();
        }
    }

    protected override void ExitThreadCore()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= PowerChanged;
        _refreshTimer.Stop();
        _deviceChangeTimer.Stop();
        _deviceWatcher.Changed -= DeviceWatcher_Changed;
        _deviceWatcher.Reconnected -= RecordReconnect;
        _deviceWatcher.Dispose();
        _connectionNotifications.Idle -= ConnectionNotifications_Idle;
        _connectionNotifications.Dispose();
        while (_extraIcons.Count > 0) RemoveLastExtra();
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        foreach (var preview in _trayIconPreviews.Values)
        {
            preview.Dispose();
        }
        _trayIconPreviews.Clear();
        _appLogo.Dispose();
        _currentIcon?.Dispose();
        _refreshTimer.Dispose();
        _deviceChangeTimer.Dispose();
        if (_refreshLock.CurrentCount > 0)
        {
            _bluetoothService.Dispose();
            _refreshLock.Dispose();
        }
        _updateService.Dispose();
        base.ExitThreadCore();
    }
}

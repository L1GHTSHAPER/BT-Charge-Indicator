using System.Diagnostics;
using BTChargeIndicator.Localization;
using BTChargeIndicator.Models;
using BTChargeIndicator.Services;
using BTChargeIndicator.Settings;

namespace BTChargeIndicator.UI;

internal sealed partial class TrayApplicationContext : ApplicationContext
{
    private readonly BluetoothBatteryService _bluetoothService = new();
    private readonly BluetoothDeviceWatcher _deviceWatcher = new();
    private readonly DeviceConnectionTracker _connectionTracker = new(GetDeviceKey);
    private readonly ConnectionNotificationPresenter _connectionNotifications = new();
    private readonly UpdateService _updateService = new();
    private readonly SettingsStore _settingsStore = new();
    private readonly NotifyIcon _notifyIcon;
    private readonly TrayMenuController _trayMenu;
    private readonly Bitmap _appLogo = AppBranding.CreateLogoBitmap(24);
    private readonly System.Windows.Forms.Timer _refreshTimer;
    private readonly System.Windows.Forms.Timer _deviceChangeTimer;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly HashSet<string> _lowBatteryNotifications = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, GamingModeResult> _gamingModes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _gamingModeCheckedAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task> _gamingModeTasks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CancellationTokenSource> _gamingModeOperations = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _gamingModeRequested = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _gamingModeConnectionEpoch = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _gamingModeConnected = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _gamingModeRestoreAttempted = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _gamingModeCancellation = new();
    private BatteryFlyout? _flyout;
    private SettingsWindow? _preferences;
    private event Action? _devicesChanged;

    private readonly BatteryHistory _history = new();
    private readonly ChargeLog _log = new();
    private long _nextViewRefresh;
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
        _trayMenu = new TrayMenuController(_notifyIcon.ContextMenuStrip!, BuildContextMenu, () => { });
        _notifyIcon.ContextMenuStrip!.Opening += (_, _) =>
            AppTheme.Resolve(_settings.PanelTheme).ApplyMenu(_notifyIcon.ContextMenuStrip);
        BindTrayClicks(_notifyIcon);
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

    private void BindTrayClicks(NotifyIcon icon)
    {
        icon.MouseClick += NotifyIcon_MouseClick;
        icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            _flyout?.Hide();
            OpenBluetoothSettings();
        };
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
                _log.EndAll();
                _bluetoothService.ResetGattSession();
                _handledBoundary = boundary;
                UpdateTrayIcon();
            }
            if (!_extraStates.SequenceEqual(ExtraStates()) || _rendered != ReadingFor(TrayDevice()))
            {
                UpdateTrayIcon();
                ReplaceContextMenu();
            }
            RefreshGamingModesInBackground();
            // Readings can expire between scans, including while the panel is open.
            if (Environment.TickCount64 >= _nextViewRefresh)
            {
                _nextViewRefresh = Environment.TickCount64 + 15_000;
                UpdatePanel();
                if (_preferences is { Visible: true, ActivePage: 4 }) _devicesChanged?.Invoke();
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
            UpdatePanel();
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
            {
                _history.EndSessions();
                _log.EndAll();
            }
            _handledBoundary = boundary;
            if (result.Availability == BluetoothAvailability.Available)
            {
                _history.ForgetMissing(result.Devices.Select(GetDeviceKey));
                foreach (var missing in _log.Keys.Except(result.Devices.Select(GetDeviceKey), StringComparer.OrdinalIgnoreCase))
                    _log.EndSession(missing);
                var saveReadings = false;
                _devices = result.Devices.Select(d =>
                {
                    var key = GetDeviceKey(d);
                    if (_reconnections.TryRemove(d.Id, out var connectedAt))
                    {
                        _history.EndSession(key, connectedAt);
                        _log.EndSession(key);
                    }
                    var preferences = GetDevicePreferences(d);
                    if (preferences.LastReading is { Percent: >= 0 and <= 100 } saved)
                        _history.Restore(key, d with { BatteryPercent = saved.Percent, MeasuredAt = saved.Time,
                            Components = saved.Components, BatterySource = saved.Source });
                    var resultDevice = _history.Observe(key, d, start);
                    _log.Record(key, resultDevice, DateTimeOffset.UtcNow);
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
            _log.Save(DateTimeOffset.UtcNow);
            _availability = result.Availability;
            _lastErrorMessage = result.ErrorMessage;
            _lastUpdated = DateTime.Now;
            _devicesChanged?.Invoke();

            ShowConnectionNotifications();
            RefreshGamingModesInBackground();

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
            UpdatePanel();
            if (_isExiting)
            {
                _bluetoothService.Dispose();
                _refreshLock.Dispose();
            }
        }
    }

    private bool QuietMode => _settings.QuietFullscreen && DesktopNotificationService.IsFullscreenOrPresenting();

    private void ShowConnectionNotifications()
    {
        var changes = _connectionTracker.Observe(_availability == BluetoothAvailability.Available ? _devices : [], _availability);
        if (!_settings.ConnectionNotifications || _flyout is { Visible: true } || QuietMode) return;
        foreach (var change in changes)
        {
            if (GetDevicePreferences(change.Device).IsHidden) continue;
            _connectionNotifications.Show(new ConnectionNotification(GetDeviceKey(change.Device),
                GetDisplayName(change.Device), change.IsConnected, IsCurrent(change.Device) ? change.Device.BatteryPercent : null,
                BatteryFlyout.DeviceGlyph(change.Device), IsCurrent(change.Device) ? change.Device.Components : null));
        }
    }

    private void ShowConnectionPreview(bool connected)
    {
        var device = GetVisibleDevices().FirstOrDefault(item => item.IsConnected is true);
        _connectionNotifications.Show(new ConnectionNotification("preview",
            device is null ? AppText.Get("PreviewDevice") : GetDisplayName(device), connected,
            device is null ? 76 : device.BatteryPercent, device is null ? "\uE7F6" : BatteryFlyout.DeviceGlyph(device),
            device is null ? new BatteryComponents(82, 76, 91) : device.Components));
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
        var devicesMenu = new ToolStripMenuItem(AppText.Get("Devices"));
        if (visibleDevices.Count == 0)
        {
            devicesMenu.DropDownItems.Add(new ToolStripMenuItem(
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
                devicesMenu.DropDownItems.Add(detailsItem);
            }
        }
        else
        {
            foreach (var device in visibleDevices)
            {
                devicesMenu.DropDownItems.Add(BuildDeviceMenuItem(device));
            }
        }

        var hiddenDevicesMenu = BuildHiddenDevicesMenu();
        if (hiddenDevicesMenu is not null)
        {
            devicesMenu.DropDownItems.Add(hiddenDevicesMenu);
        }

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
        if (choices.DropDownItems.Count > 0)
        {
            devicesMenu.DropDownItems.Add(new ToolStripSeparator());
            devicesMenu.DropDownItems.Add(choices);
        }
        menu.Items.Add(devicesMenu);

        var refreshItem = new ToolStripMenuItem(AppText.Get("RefreshNow"));
        refreshItem.Click += async (_, _) => await RefreshAsync(refreshGattBattery: true);
        menu.Items.Add(refreshItem);

        var bluetoothSettingsItem = new ToolStripMenuItem(AppText.Get("BluetoothSettings"));
        bluetoothSettingsItem.Click += (_, _) => OpenBluetoothSettings();
        menu.Items.Add(bluetoothSettingsItem);

        var settingsItem = new ToolStripMenuItem(AppText.Get("AppSettings") + "…");
        settingsItem.Click += (_, _) => ShowSettings();
        menu.Items.Add(settingsItem);
        menu.Items.Add(new ToolStripSeparator());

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

    private string StatusText() => _availability switch
    {
        BluetoothAvailability.TurnedOff => AppText.Get("BluetoothOff"),
        BluetoothAvailability.NotFound => AppText.Get("AdapterNotFound"),
        BluetoothAvailability.AccessDenied => AppText.Get("BluetoothAccessDenied"),
        BluetoothAvailability.Error => AppText.Get("DataUnavailable"),
        _ when _lastUpdated.HasValue => AppText.Format("UpdatedAt", _lastUpdated),
        _ => AppText.Get("ReadingData")
    };

    private ToolStripMenuItem BuildStatusItem()
    {
        return new ToolStripMenuItem(StatusText())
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

        if (BluetoothBatteryService.CanControlLowLatency(device))
        {
            AddGamingModeItems(item, device);
        }

        var renameItem = new ToolStripMenuItem(AppText.Get("Rename"));
        renameItem.Click += (_, _) => RenameDevice(device);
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

    private void RenameDevice(BluetoothBatteryDevice device)
    {
        var preferences = GetDevicePreferences(device);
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
    }

    private ToolStripMenuItem BuildGamingModeToggle(BluetoothBatteryDevice device)
    {
        var key = GetDeviceKey(device);
        var item = new ToolStripMenuItem();
        void Update()
        {
            if (_isExiting || item.IsDisposed) return;
            var connected = IsGamingDeviceConnected(key);
            _gamingModes.TryGetValue(key, out var mode);
            var changing = _gamingModeRequested.TryGetValue(key, out var requested);
            var state = AppText.Get(!connected ? "GamingModeShortDisconnected" : changing ?
                requested ? "GamingModeEnabling" : "GamingModeDisabling" :
                mode?.Enabled switch { true => "GamingModeShortOn", false => "GamingModeShortOff", _ => "GamingModeShortUnknown" });
            item.Text = AppText.Format("GamingModeInline", state);
            item.Checked = connected && mode?.Enabled is true;
            // A background read never blocks a click. The click cancels it and
            // queues a write with its own fresh preflight and verified readback.
            item.Enabled = connected && !changing;
            item.ToolTipText = mode?.Enabled.HasValue is true ? AppText.Get("GamingModeCachedHelp") :
                AppText.Get("GamingModeUnavailableHelp");
        }
        item.Tag = new GamingModeMenuBinding(key, Update);
        item.Click += async (_, _) => await RequestGamingModeAsync(device);
        Update();
        return item;
    }

    private void AddGamingModeItems(ToolStripMenuItem parent, BluetoothBatteryDevice device)
    {
        var key = GetDeviceKey(device);
        var preferences = GetDevicePreferences(device);
        parent.DropDownItems.Add(BuildGamingModeToggle(device));
        var automatic = new ToolStripMenuItem(AppText.Get("GamingModeAuto"));
        void Update()
        {
            if (_isExiting || automatic.IsDisposed) return;
            automatic.Checked = preferences.EnableGamingModeOnConnect;
            automatic.Enabled = !_gamingModeRequested.ContainsKey(key);
        }
        automatic.Tag = new GamingModeMenuBinding(key, Update);
        automatic.Click += async (_, _) =>
        {
            preferences.EnableGamingModeOnConnect = !preferences.EnableGamingModeOnConnect;
            _settingsStore.Save(_settings);
            UpdateGamingModeMenuItems(key);
            if (preferences.EnableGamingModeOnConnect && IsGamingDeviceConnected(key))
            {
                _gamingModeRestoreAttempted.Add(key);
                await RequestGamingModeAsync(device, true);
            }
        };
        parent.DropDownItems.Add(automatic);
        var refresh = new ToolStripMenuItem(AppText.Get("GamingModeRefresh"));
        void UpdateRefresh()
        {
            if (!_isExiting && !refresh.IsDisposed)
                refresh.Enabled = IsGamingDeviceConnected(key) && !_gamingModeTasks.ContainsKey(key) &&
                                  !_gamingModeRequested.ContainsKey(key);
        }
        refresh.Tag = new GamingModeMenuBinding(key, UpdateRefresh);
        refresh.Click += async (_, _) => await RunGamingModeAsync(device);
        parent.DropDownItems.Add(refresh);
        parent.DropDownItems.Add(new ToolStripSeparator());
        Update();
        UpdateRefresh();
    }

    private bool IsGamingDeviceConnected(string key) => _devices.Any(device =>
        GetDeviceKey(device).Equals(key, StringComparison.OrdinalIgnoreCase) && device.IsConnected is true);

    private void UpdateGamingModeMenuItems(string? key = null)
    {
        if (_isExiting || _notifyIcon.ContextMenuStrip is not { IsDisposed: false } menu) return;
        void Visit(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                if (item.Tag is GamingModeMenuBinding binding &&
                    (key is null || binding.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
                    binding.Update();
                if (item is ToolStripMenuItem parent) Visit(parent.DropDownItems);
            }
        }
        Visit(menu.Items);
        if (key is not null) UpdatePanel();
    }

    private async Task RequestGamingModeAsync(BluetoothBatteryDevice device, bool? requestedMode = null, bool notify = true)
    {
        var key = GetDeviceKey(device);
        if (_isExiting || !IsGamingDeviceConnected(key) || _gamingModeRequested.ContainsKey(key)) return;
        _gamingModes.TryGetValue(key, out var mode);
        var target = requestedMode ?? (mode?.Enabled is not true);
        var epoch = _gamingModeConnectionEpoch.GetValueOrDefault(key);
        _gamingModeRequested[key] = target;
        UpdateGamingModeMenuItems(key);
        try
        {
            if (_gamingModeTasks.TryGetValue(key, out var pending))
            {
                // Give an explicit click priority over a periodic read.
                if (_gamingModeOperations.TryGetValue(key, out var operation)) operation.Cancel();
                await pending;
            }
            if (!_isExiting && IsGamingDeviceConnected(key) && _gamingModeConnectionEpoch.GetValueOrDefault(key) == epoch)
                await RunGamingModeAsync(device, target, notify);
        }
        finally
        {
            _gamingModeRequested.Remove(key);
            UpdateGamingModeMenuItems(key);
        }
    }

    private Task RunGamingModeAsync(BluetoothBatteryDevice device, bool? requestedMode = null, bool notify = false)
    {
        var key = GetDeviceKey(device);
        if (_isExiting || !IsGamingDeviceConnected(key)) return Task.CompletedTask;
        if (_gamingModeTasks.TryGetValue(key, out var existing)) return existing;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_gamingModeCancellation.Token);
        _gamingModeOperations[key] = cancellation;
        _gamingModeTasks[key] = completion.Task;
        UpdateGamingModeMenuItems(key);
        var epoch = _gamingModeConnectionEpoch.GetValueOrDefault(key);
        _ = ExecuteGamingModeAsync();
        return completion.Task;

        async Task ExecuteGamingModeAsync()
        {
            try
            {
                var result = await _bluetoothService.GetLowLatencyModeAsync(device, requestedMode, cancellation.Token);
                if (_isExiting || !IsGamingDeviceConnected(key) ||
                    _gamingModeConnectionEpoch.GetValueOrDefault(key) != epoch) return;
                _gamingModes[key] = result;
                _gamingModeCheckedAt[key] = DateTimeOffset.UtcNow;
                UpdateGamingModeMenuItems(key);
                if (notify && requestedMode.HasValue)
                {
                    if (result.Verified && result.Enabled.HasValue)
                    {
                        _notifyIcon.ShowBalloonTip(3000,
                            AppText.Get(result.Enabled.Value ? "GamingModeOn" : "GamingModeOff"),
                            AppText.Format("GamingModeConfirmed", GetDisplayName(device)), ToolTipIcon.Info);
                    }
                    else
                    {
                        MessageBox.Show(AppText.Format("GamingModeFailed", GetDisplayName(device)),
                            AppText.Get("GamingMode"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                AppLogger.Error("Gaming mode operation failed.", ex);
            }
            finally
            {
                _gamingModeOperations.Remove(key);
                _gamingModeTasks.Remove(key);
                cancellation.Dispose();
                UpdateGamingModeMenuItems(key);
                completion.SetResult();
            }
        }
    }

    internal static HashSet<string> GamingSessionKeys(BluetoothAvailability availability,
        IReadOnlyList<BluetoothBatteryDevice> devices, HashSet<string> previous)
    {
        // The retained device list has unknown connection flags when the radio is off.
        // Unlike a transient missing reading, this always ends the previous session.
        if (availability is BluetoothAvailability.TurnedOff or BluetoothAvailability.NotFound)
            return new(StringComparer.OrdinalIgnoreCase);
        if (availability != BluetoothAvailability.Available) return previous;
        return devices.Where(d => d.IsConnected == true || d.IsConnected is null && previous.Contains(GetDeviceKey(d)))
            .Select(GetDeviceKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private void RefreshGamingModesInBackground()
    {
        if (_isExiting) return;
        var connected = GamingSessionKeys(_availability, _devices, _gamingModeConnected);
        foreach (var key in _gamingModeConnected.Except(connected).ToArray())
        {
            _gamingModeConnectionEpoch[key] = _gamingModeConnectionEpoch.GetValueOrDefault(key) + 1;
            _gamingModes.Remove(key);
            _gamingModeCheckedAt.Remove(key);
            _gamingModeRestoreAttempted.Remove(key);
            if (_gamingModeOperations.TryGetValue(key, out var operation)) operation.Cancel();
        }
        foreach (var key in connected.Except(_gamingModeConnected))
            _gamingModeConnectionEpoch[key] = _gamingModeConnectionEpoch.GetValueOrDefault(key) + 1;
        _gamingModeConnected = connected;
        if (_availability != BluetoothAvailability.Available) return;

        foreach (var device in GetVisibleDevices().Where(device => device.IsConnected is true &&
                     BluetoothBatteryService.CanControlLowLatency(device)))
        {
            var key = GetDeviceKey(device);
            if (_gamingModeTasks.ContainsKey(key) || _gamingModeRequested.ContainsKey(key)) continue;
            if (GetDevicePreferences(device).EnableGamingModeOnConnect && _gamingModeRestoreAttempted.Add(key))
                _ = RequestGamingModeAsync(device, true, notify: false);
            else if (!_gamingModeCheckedAt.TryGetValue(key, out var checkedAt) ||
                     DateTimeOffset.UtcNow - checkedAt >= TimeSpan.FromSeconds(30))
                _ = RunGamingModeAsync(device);
        }
        UpdateGamingModeMenuItems();
    }

    private sealed record GamingModeMenuBinding(string Key, Action Update);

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

    private void ReplaceContextMenu()
    {
        if (_isExiting) return;
        _trayMenu.RequestRebuild();
        UpdatePanel();
        UpdateGamingModeMenuItems();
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
        if (_settings.TrayDeviceKeys.Count == 0)
        {
            foreach (var d in _devices.Where(d => GetDevicePreferences(d).IncludeInTrayIcon)
                .Select(ForTray).OfType<BluetoothBatteryDevice>().Take(3)) yield return d;
            yield break;
        }
        foreach (var key in _settings.TrayDeviceKeys)
        {
            var d = _devices.FirstOrDefault(d => d.IsConnected == true &&
                StringComparer.OrdinalIgnoreCase.Equals(key, GetDeviceKey(d)));
            if (d is not null) yield return ForTray(d) ?? d with { BatteryPercent = null };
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
                BindTrayClicks(tray);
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
        var status = !d.BatteryPercent.HasValue ? AppText.Get("NoData") :
            IsCurrent(d) ? AppText.Get("CurrentReading") : AppText.Get("LastKnown");
        var value = d.BatteryPercent.HasValue ? $" {d.BatteryPercent}%" : "";
        var part = TrayCharge.FromDevice(d, _settings.IncludeCaseInTray)?.Component;
        var component = part is null ? "" : " · " + AppText.Get(part);
        return $"{status}{value}{component} · {GetDisplayName(d)}";
    }

    private BluetoothBatteryDevice? ForTray(BluetoothBatteryDevice device) =>
        TrayCharge.FromDevice(device, _settings.IncludeCaseInTray) is { } reading
            ? device with { BatteryPercent = reading.Percent } : null;

    private BluetoothBatteryDevice? TrayDevice()
    {
        if (_settings.SeparateTrayIcons) return SeparateDevices().FirstOrDefault();
        if (_availability != BluetoothAvailability.Available) return null;
        var eligible = _devices.Where(d => GetDevicePreferences(d).IncludeInTrayIcon).ToArray();
        bool Preferred(BluetoothBatteryDevice d) => !_settings.TraySelectionMissing &&
            StringComparer.OrdinalIgnoreCase.Equals(GetDeviceKey(d), _settings.SelectedTrayDevice);
        var reading = TrayCharge.Select(eligible, _settings.IncludeCaseInTray, Preferred, IsCurrent);
        return reading is null ? null : reading.Device with { BatteryPercent = reading.Percent };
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
        if (device.IsConnected == false) return $"{connection}  {GetDisplayName(device)}";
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
        if (!_settings.LowBatteryNotifications || _connectionNotifications.IsBusy || QuietMode)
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
                allowSnooze: true, silent: !_settings.BatterySound))
        {
            _notifyIcon.ShowBalloonTip(
                5000,
                AppText.Get("LowBatteryTitle"),
                details,
                ToolTipIcon.Warning);
        }
    }

    private PanelState GetPanelState()
    {
        var devices = (_availability == BluetoothAvailability.Available ? GetVisibleDevices() : []).Select(device =>
        {
            var key = GetDeviceKey(device);
            return new PanelDevice(device, GetDisplayName(device), device.IsConnected == true &&
                BluetoothBatteryService.CanControlLowLatency(device), _gamingModes.GetValueOrDefault(key)?.Enabled,
                _gamingModeRequested.TryGetValue(key, out var requested) ? requested : null,
                GetDevicePreferences(device).EffectiveThreshold(_settings.LowBatteryThreshold),
                device.BatteryPercent.HasValue && !IsCurrent(device), EstimateFor(device));
        }).ToArray();
        var empty = !_lastUpdated.HasValue ? AppText.Get("ReadingData") :
            _availability != BluetoothAvailability.Available || _devices.Count == 0 ? GetEmptyStateText() :
            devices.Length == 0 ? AppText.Get("AllDevicesHidden") : AppText.Get("NoConnected");
        return new PanelState(devices, empty, StatusText(), _refreshLock.CurrentCount == 0,
            _settings.LowBatteryThreshold, _settings.PanelTheme);
    }

    private void UpdatePanel()
    {
        if (!_isExiting && _flyout is { Visible: true }) _flyout.UpdateState(GetPanelState());
    }

    private string? EstimateFor(BluetoothBatteryDevice device)
    {
        if (!IsCurrent(device) || _log.Estimate(GetDeviceKey(device), DateTimeOffset.UtcNow) is not { } time)
            return null;
        return AppText.Format("EstimatedRuntime", (int)time.TotalHours, time.Minutes);
    }

    private void NotifyIcon_MouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || _isExiting) return;
        if (_flyout is { Visible: true }) { _flyout.Hide(); return; }
        ShowPanel(Cursor.Position);
    }

    private void ShowPanel(Point anchor)
    {
        _connectionNotifications.Clear();
        if (_flyout is null || _flyout.IsDisposed)
            _flyout = new BatteryFlyout(ShowSettings, () => _ = RefreshAsync(true),
                OpenBluetoothSettings, device => _ = RequestGamingModeAsync(device), ShowHistory);
        _flyout.Present(GetPanelState(), anchor);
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
        _gamingModeCancellation.Cancel();
        _refreshTimer.Stop();
        _deviceChangeTimer.Stop();
        _deviceWatcher.Changed -= DeviceWatcher_Changed;
        _deviceWatcher.Reconnected -= RecordReconnect;
        _deviceWatcher.Dispose();
        _connectionNotifications.Idle -= ConnectionNotifications_Idle;
        _connectionNotifications.Dispose();
        while (_extraIcons.Count > 0) RemoveLastExtra();
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip = null;
        _trayMenu.Dispose();
        _notifyIcon.Dispose();
        _flyout?.Dispose();
        _preferences?.Dispose();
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

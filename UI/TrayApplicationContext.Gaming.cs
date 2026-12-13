using BTChargeIndicator.Localization;
using BTChargeIndicator.Models;
using BTChargeIndicator.Services;

namespace BTChargeIndicator.UI;

internal sealed partial class TrayApplicationContext
{
    private sealed record GamingModeMenuBinding(string Key, Action Update);
    private readonly GamingModeSessions _gamingSessions = new(GetDeviceKey);
    private long _nextGamingCheck = long.MaxValue;

    private ToolStripMenuItem BuildGamingModeToggle(BluetoothBatteryDevice device)
    {
        var key = GetDeviceKey(device);
        var item = new TrayCommand("", "\uE7FC");
        void Update()
        {
            if (_isExiting || item.IsDisposed) return;
            var connected = IsGamingDeviceConnected(key);
            var session = _gamingSessions.Find(key);
            var mode = session?.Mode;
            var changing = session?.Requested.HasValue == true;
            var requested = session?.Requested == true;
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
        var automatic = new TrayCommand(AppText.Get("MenuGamingAuto"), "\uE768", toggle: true)
        {
            ToolTipText = AppText.Get("GamingModeAuto")
        };
        void Update()
        {
            if (_isExiting || automatic.IsDisposed) return;
            automatic.Checked = preferences.EnableGamingModeOnConnect;
            automatic.Enabled = _gamingSessions.Find(key)?.Requested is null;
        }
        automatic.Tag = new GamingModeMenuBinding(key, Update);
        automatic.Click += async (_, _) =>
        {
            preferences.EnableGamingModeOnConnect = !preferences.EnableGamingModeOnConnect;
            SaveSettings();
            UpdateGamingModeMenuItems(key);
            if (preferences.EnableGamingModeOnConnect && IsGamingDeviceConnected(key))
            {
                if (_gamingSessions.Find(key) is { } session) session.RestoreAttempted = true;
                await RequestGamingModeAsync(device, true);
            }
        };
        parent.DropDownItems.Add(automatic);
        var refresh = new TrayCommand(AppText.Get("GamingModeRefresh"), "\uE72C");
        void UpdateRefresh()
        {
            if (!_isExiting && !refresh.IsDisposed)
                refresh.Enabled = IsGamingDeviceConnected(key) && _gamingSessions.Find(key)?.Running is null &&
                                  _gamingSessions.Find(key)?.Requested is null;
        }
        refresh.Tag = new GamingModeMenuBinding(key, UpdateRefresh);
        refresh.Click += async (_, _) => await RunGamingModeAsync(device);
        parent.DropDownItems.Add(refresh);
        Update();
        UpdateRefresh();
    }

    private bool IsGamingDeviceConnected(string key) => _devices.Any(device =>
        GetDeviceKey(device).Equals(key, StringComparison.OrdinalIgnoreCase) && device.IsConnected is true);

    private void UpdateGamingModeMenuItems(string? key = null, bool opening = false)
    {
        if (_isExiting || _notifyIcon.ContextMenuStrip is not { IsDisposed: false } menu) return;
        void Visit(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                if (item.Tag is GamingModeMenuBinding binding &&
                    (key is null || binding.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
                    binding.Update();
                if (item is ToolStripMenuItem { HasDropDownItems: true } parent) Visit(parent.DropDownItems);
            }
        }
        if (opening || menu.Visible) Visit(menu.Items);
        if (key is not null) UpdatePanel();
    }

    private async Task RequestGamingModeAsync(BluetoothBatteryDevice device, bool? requestedMode = null, bool notify = true)
    {
        var key = GetDeviceKey(device);
        if (_isExiting || !IsGamingDeviceConnected(key) ||
            _gamingSessions.Find(key) is not { Requested: null } session) return;
        var target = requestedMode ?? (session.Mode?.Enabled is not true);
        session.Requested = target;
        UpdateGamingModeMenuItems(key);
        try
        {
            if (session.Running is { } pending)
            {
                session.Operation?.Cancel();
                await pending;
            }
            if (_gamingSessions.Find(key) == session)
                await RunGamingModeAsync(device, target, notify);
        }
        finally
        {
            session.Requested = null;
            UpdateGamingModeMenuItems(key);
        }
    }

    private Task RunGamingModeAsync(BluetoothBatteryDevice device, bool? requestedMode = null, bool notify = false)
    {
        var key = GetDeviceKey(device);
        if (_isExiting || !IsGamingDeviceConnected(key) || _gamingSessions.Find(key) is not { } session)
            return Task.CompletedTask;
        if (session.Running is { } existing) return existing;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellation = new CancellationTokenSource();
        session.Operation = cancellation;
        session.Running = completion.Task;
        UpdateGamingModeMenuItems(key);
        _ = ExecuteAsync();
        return completion.Task;

        async Task ExecuteAsync()
        {
            try
            {
                var result = await _bluetoothService.GetLowLatencyModeAsync(device, requestedMode, cancellation.Token);
                if (_isExiting || cancellation.IsCancellationRequested || _gamingSessions.Find(key) != session ||
                    !IsGamingDeviceConnected(key)) return;
                session.Mode = result;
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
            catch (Exception ex) { AppLogger.Error("Gaming mode operation failed.", ex); }
            finally
            {
                session.Operation = null;
                session.Running = null;
                cancellation.Dispose();
                completion.SetResult();
                if (!_isExiting && _gamingSessions.Find(key) == session)
                {
                    session.NextPoll = Environment.TickCount64 + 30_000;
                    _nextGamingCheck = Math.Min(_nextGamingCheck, session.NextPoll);
                    UpdateGamingModeMenuItems(key);
                }
            }
        }
    }

    private void RefreshGamingModesInBackground()
    {
        if (_isExiting) return;
        _gamingSessions.Observe(_availability, _devices);
        PollGamingModes();
    }

    private void PollGamingModes()
    {
        _nextGamingCheck = long.MaxValue;
        if (_availability != BluetoothAvailability.Available || _isExiting) return;
        foreach (var device in _devices)
        {
            if (device.IsConnected != true || !BluetoothBatteryService.CanControlLowLatency(device)) continue;
            var session = _gamingSessions.Find(GetDeviceKey(device));
            if (session is not { Running: null, Requested: null }) continue;
            var preferences = GetDevicePreferences(device);
            if (preferences.IsHidden) continue;
            if (preferences.EnableGamingModeOnConnect && !session.RestoreAttempted)
            {
                session.RestoreAttempted = true;
                _ = RequestGamingModeAsync(device, true, notify: false);
            }
            else if (Environment.TickCount64 >= session.NextPoll)
                _ = RunGamingModeAsync(device);
            else
                _nextGamingCheck = Math.Min(_nextGamingCheck, session.NextPoll);
        }
    }
}

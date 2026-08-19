using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BluetoothEditor.Models;
using BluetoothEditor.Services;
using BluetoothEditor.Helpers;

namespace BluetoothEditor.ViewModels;

public partial class MainViewModel : ObservableObject
{
    /// <summary>How long a banner we raised ourselves keeps the endpoint notifier from raising a duplicate.</summary>
    private static readonly TimeSpan BannerSuppressionWindow = TimeSpan.FromSeconds(3);

    /// <summary>A connect banner covers the default-device switch that Windows performs right after it.</summary>
    private static readonly TimeSpan ConnectCoversSwitchWindow = TimeSpan.FromSeconds(10);

    /// <summary>Endpoints are not always ready to become default the instant they report Active.</summary>
    private static readonly TimeSpan AutoSwitchSettleDelay = TimeSpan.FromMilliseconds(600);

    private const int MinBluetoothNameMatchLength = 4;

    private readonly AudioDeviceService _audioService;
    private readonly BluetoothService _bluetoothService;
    private readonly SettingsService _settingsService;
    private readonly GlobalHotkeyService _hotkeyService;
    private readonly AppSettings _settings;

    private AudioEndpointNotifier? _endpointNotifier;
    private DispatcherTimer? _statusResetTimer;

    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private bool _refreshQueued;

    private string? _suppressBannerForId;
    private DateTime _suppressBannerUntil;
    private string? _recentlyConnectedMac;
    private DateTime _recentlyConnectedUntil;

    private string? _currentOutputId;
    private string? _currentInputId;
    private string? _revertOutputToId;
    private string? _revertInputToId;

    private bool _isApplyingSettings;
    private bool _hiddenNamesDirty;

    /// <summary>Fired whenever a banner should be shown.</summary>
    public event Action<DeviceNotification>? DeviceNotified;

    /// <summary>Fired when the active device changes for any reason, so the tray tooltip can follow.</summary>
    public event Action? ActiveDeviceChanged;

    public ObservableCollection<AudioDeviceInfo> AudioDevices { get; } = new();
    public ObservableCollection<AudioDeviceInfo> InputAudioDevices { get; } = new();
    public ObservableCollection<BluetoothDeviceInfo> BluetoothDevices { get; } = new();
    public ObservableCollection<string> AllAvailableIcons { get; } = new();
    public ObservableCollection<HiddenDeviceEntry> HiddenDevices { get; } = new();

    [ObservableProperty]
    private string _hotkeyDisplayText = "Not configured";

    [ObservableProperty]
    private bool _isCapturingHotkey;

    [ObservableProperty]
    private string _inputHotkeyDisplayText = "Not configured";

    [ObservableProperty]
    private bool _isCapturingInputHotkey;

    [ObservableProperty]
    private string _statusText = "Ready";

    [ObservableProperty]
    private string _currentAudioDevice = "";

    [ObservableProperty]
    private string _currentInputDevice = "";

    [ObservableProperty]
    private bool _isLoadingAudio = true;

    [ObservableProperty]
    private bool _isLoadingInputAudio = true;

    [ObservableProperty]
    private bool _isLoadingBluetooth = true;

    [ObservableProperty]
    private bool _startWithWindows;

    [ObservableProperty]
    private bool _minimizeToTray = true;

    [ObservableProperty]
    private bool _showNotificationOnSwitch = true;

    [ObservableProperty]
    private int _selectedNotificationPositionIndex = 2; // TopRight

    [ObservableProperty]
    private int _selectedNotificationMonitorIndex; // Primary

    [ObservableProperty]
    private double _notificationDurationSeconds = 3.0;

    [ObservableProperty]
    private bool _revertOnDisconnect = true;

    public bool HasHiddenDevices => HiddenDevices.Count > 0;

    public MainViewModel()
    {
        _audioService = new AudioDeviceService();
        _bluetoothService = new BluetoothService();
        _settingsService = new SettingsService();
        _hotkeyService = new GlobalHotkeyService();
        _settings = _settingsService.Load();

        _hotkeyService.HotkeyPressed += OnHotkeyPressed;
        _hotkeyService.InputHotkeyPressed += OnInputHotkeyPressed;

        DeviceIconHelper.EnsureIconsFolder();
        LoadAvailableIcons();

        _isApplyingSettings = true;
        // The registry is authoritative for startup — the installer can write the entry before we ever run.
        _startWithWindows = StartupRegistryHelper.IsEnabled();
        _minimizeToTray = _settings.MinimizeToTray;
        _showNotificationOnSwitch = _settings.ShowNotificationOnSwitch;
        _selectedNotificationPositionIndex = (int)_settings.NotificationPosition;
        _selectedNotificationMonitorIndex = (int)_settings.NotificationMonitor;
        _notificationDurationSeconds = _settings.NotificationDurationSeconds;
        _revertOnDisconnect = _settings.RevertOnDisconnect;
        _isApplyingSettings = false;

        if (_settings.StartWithWindows != _startWithWindows)
        {
            _settings.StartWithWindows = _startWithWindows;
            _settingsService.Save(_settings);
        }

        // Repair an installer-written entry that would otherwise launch the window on every login.
        if (_startWithWindows && StartupRegistryHelper.NeedsMinimizedFlag())
            StartupRegistryHelper.SetEnabled(true);

        if (_settings.CycleHotkey != null)
            HotkeyDisplayText = _settings.CycleHotkey.DisplayString;

        if (_settings.InputCycleHotkey != null)
            InputHotkeyDisplayText = _settings.InputCycleHotkey.DisplayString;

        RebuildHiddenDevices();

        // Silent, unelevated check — see RefreshRadios. Only ever raises a message, never a prompt.
        RefreshRadios();
    }

    public void Initialize(Window window)
    {
        _hotkeyService.Initialize(window);

        if (_settings.CycleHotkey != null && !_hotkeyService.Register(_settings.CycleHotkey))
            StatusText = "Failed to register output hotkey — may be in use by another app";

        if (_settings.InputCycleHotkey != null && !_hotkeyService.RegisterInput(_settings.InputCycleHotkey))
            StatusText = "Failed to register input hotkey — may be in use by another app";

        // Listen for changes the app didn't make: headsets connecting, docks unplugging,
        // Windows re-pointing the default endpoint on its own.
        _endpointNotifier = new AudioEndpointNotifier(window.Dispatcher);
        _endpointNotifier.DefaultDeviceChanged += OnDefaultDeviceChanged;
        _endpointNotifier.DeviceListChanged += OnDeviceListChanged;
        _endpointNotifier.DeviceBecameActive += OnDeviceBecameActive;
        _endpointNotifier.DeviceBecameInactive += OnDeviceBecameInactive;
        _endpointNotifier.Start();

        _bluetoothService.DeviceConnected += OnBluetoothDeviceConnected;
        _bluetoothService.DeviceDisconnected += OnBluetoothDeviceDisconnected;
        _bluetoothService.StartWatching();

        _ = RefreshAllAsync();
    }

    // ───────────────────────────── settings persistence ─────────────────────────────

    partial void OnShowNotificationOnSwitchChanged(bool value)
    {
        if (_isApplyingSettings) return;
        _settings.ShowNotificationOnSwitch = value;
        _settingsService.Save(_settings);
    }

    partial void OnSelectedNotificationPositionIndexChanged(int value)
    {
        if (_isApplyingSettings) return;
        _settings.NotificationPosition = (NotificationPosition)value;
        _settingsService.Save(_settings);
    }

    partial void OnSelectedNotificationMonitorIndexChanged(int value)
    {
        if (_isApplyingSettings) return;
        _settings.NotificationMonitor = (NotificationMonitor)value;
        _settingsService.Save(_settings);
    }

    partial void OnNotificationDurationSecondsChanged(double value)
    {
        if (_isApplyingSettings) return;
        _settings.NotificationDurationSeconds = value;
        _settingsService.Save(_settings);
    }

    partial void OnMinimizeToTrayChanged(bool value)
    {
        if (_isApplyingSettings) return;
        _settings.MinimizeToTray = value;
        _settingsService.Save(_settings);
    }

    partial void OnRevertOnDisconnectChanged(bool value)
    {
        if (_isApplyingSettings) return;
        _settings.RevertOnDisconnect = value;
        _settingsService.Save(_settings);
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (_isApplyingSettings) return;
        _settings.StartWithWindows = value;
        _settingsService.Save(_settings);
        StartupRegistryHelper.SetEnabled(value);
    }

    /// <summary>Clears a transient status message so the bar doesn't keep showing stale text forever.</summary>
    partial void OnStatusTextChanged(string value)
    {
        _statusResetTimer?.Stop();
        if (value == "Ready") return;

        _statusResetTimer ??= CreateStatusResetTimer();
        _statusResetTimer.Start();
    }

    private DispatcherTimer CreateStatusResetTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            StatusText = "Ready";
        };
        return timer;
    }

    // ───────────────────────────────── refreshing ─────────────────────────────────

    [RelayCommand]
    private async Task RefreshAllAsync()
    {
        // Initialize() calls this directly, bypassing the command's own guard, so a Refresh click during
        // startup could otherwise interleave two passes of Clear/Add over the same collections.
        if (!await _refreshGate.WaitAsync(0))
        {
            _refreshQueued = true;
            return;
        }

        try
        {
            do
            {
                _refreshQueued = false;
                await RefreshCoreAsync();
            }
            while (_refreshQueued);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task RefreshCoreAsync()
    {
        // Phase 1: Show audio devices instantly (NAudio is fast)
        IsLoadingAudio = true;
        IsLoadingInputAudio = true;
        IsLoadingBluetooth = true;

        try
        {
            var audioDevices = await Task.Run(_audioService.GetAllOutputDevices);

            AudioDevices.Clear();
            foreach (var device in SortRotationFirst(audioDevices, _settings.RotationDeviceIds))
            {
                if (_settings.DevicesMovedToBluetoothTab.Contains(device.Id))
                {
                    // Devices hidden before HiddenDeviceNames existed have no label; grab it while
                    // the device is in front of us, otherwise the restore list shows a raw endpoint id.
                    RememberHiddenDeviceName(device.Id, device.FriendlyName);
                    continue;
                }
                device.IsInRotation = _settings.RotationDeviceIds.Contains(device.Id);
                device.AutoSwitchEnabled = _settings.AutoSwitchDeviceIds.Contains(device.Id);
                device.Alias = _settings.DeviceAliases.GetValueOrDefault(device.Id, "");
                device.IconKey = _settings.DeviceIconOverrides.GetValueOrDefault(device.Id,
                    DeviceIconHelper.GuessIcon(device.Name, device.FriendlyName, false));
                device.PropertyChanged += OnAudioDevicePropertyChanged;
                if (device.IsDefault)
                {
                    CurrentAudioDevice = device.DisplayName;
                    _currentOutputId = device.Id;
                }
                AudioDevices.Add(device);
            }
            IsLoadingAudio = false;
        }
        catch (Exception ex)
        {
            StatusText = $"Error loading audio devices: {ex.Message}";
            IsLoadingAudio = false;
        }

        try
        {
            var inputDevices = await Task.Run(_audioService.GetAllInputDevices);

            InputAudioDevices.Clear();
            foreach (var device in inputDevices)
            {
                device.IsInRotation = _settings.InputRotationDeviceIds.Contains(device.Id);
                device.AutoSwitchEnabled = _settings.AutoSwitchInputDeviceIds.Contains(device.Id);
                device.Alias = _settings.DeviceAliases.GetValueOrDefault(device.Id, "");
                device.IconKey = _settings.DeviceIconOverrides.GetValueOrDefault(device.Id,
                    DeviceIconHelper.GuessIcon(device.Name, device.FriendlyName, true));
                device.PropertyChanged += OnInputAudioDevicePropertyChanged;
                if (device.IsDefault)
                {
                    CurrentInputDevice = device.DisplayName;
                    _currentInputId = device.Id;
                }
                InputAudioDevices.Add(device);
            }
            IsLoadingInputAudio = false;
        }
        catch (Exception ex)
        {
            StatusText = $"Error loading input devices: {ex.Message}";
            IsLoadingInputAudio = false;
        }

        // Phase 2: BT enumeration in background (slow WinRT call)
        try
        {
            var btDevices = await _bluetoothService.GetPairedDevicesAsync();

            // Enrich audio devices with BT info (auto-connect toggle)
            EnrichAudioDevicesWithBluetooth(AudioDevices, btDevices, OnAudioDevicePropertyChanged, setAutoConnect: true);
            EnrichAudioDevicesWithBluetooth(InputAudioDevices, btDevices, handler: null, setAutoConnect: false);

            // Populate BT list
            BluetoothDevices.Clear();
            foreach (var device in btDevices)
            {
                if (_settings.DevicesMovedToAudioTab.Contains(device.Id))
                {
                    RememberHiddenDeviceName(device.Id, device.Name);
                    continue;
                }
                device.PropertyChanged += OnBluetoothDevicePropertyChanged;
                BluetoothDevices.Add(device);
            }
        }
        catch (Exception ex)
        {
            StatusText = $"Error loading Bluetooth devices: {ex.Message}";
        }
        finally
        {
            IsLoadingBluetooth = false;
        }

        FlushHiddenDeviceNames();
        ActiveDeviceChanged?.Invoke();
    }

    /// <summary>
    /// Puts the devices in the rotation at the top of the list. Everything else keeps the order Windows
    /// enumerated it in — OrderByDescending is a stable sort, so the two groups stay internally ordered.
    /// </summary>
    /// <remarks>
    /// Applied when the list is rebuilt rather than as a live view sort, so ticking a checkbox doesn't
    /// yank the row out from under the cursor mid-click. The next refresh settles it into place.
    /// </remarks>
    public static IEnumerable<AudioDeviceInfo> SortRotationFirst(
        IEnumerable<AudioDeviceInfo> devices,
        ICollection<string> rotationIds)
    {
        return devices.OrderByDescending(d => rotationIds.Contains(d.Id));
    }

    /// <summary>Records a label for a hidden device, deferring the save until the refresh finishes.</summary>
    private void RememberHiddenDeviceName(string id, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        if (_settings.HiddenDeviceNames.GetValueOrDefault(id) == name) return;

        _settings.HiddenDeviceNames[id] = name;
        _hiddenNamesDirty = true;
    }

    private void FlushHiddenDeviceNames()
    {
        if (!_hiddenNamesDirty) return;
        _hiddenNamesDirty = false;

        _settingsService.Save(_settings);
        RebuildHiddenDevices();
    }

    /// <summary>
    /// Pairs an audio endpoint with the Bluetooth device it belongs to. The container id is the reliable
    /// signal; the name fallback exists only for adapters that don't report one, and is deliberately
    /// narrow because a wrong match sends the wrong MAC to an elevated registry write.
    /// </summary>
    public static BluetoothDeviceInfo? FindMatchingBtDevice(
        AudioDeviceInfo audioDevice,
        IReadOnlyList<BluetoothDeviceInfo> btDevices)
    {
        if (audioDevice.ContainerId != null)
        {
            var byContainer = btDevices.FirstOrDefault(bt => bt.ContainerId == audioDevice.ContainerId);
            if (byContainer != null) return byContainer;

            // The endpoint has a container id and it matches none of the paired devices. That is a
            // definitive "not a Bluetooth device", so don't fall through and guess by name.
            if (btDevices.Any(bt => bt.ContainerId != null)) return null;
        }

        // Windows names Bluetooth endpoints after the device ("WH-1000XM4 Stereo"), so the device name
        // should appear inside the endpoint name — never the reverse, which would let a generic endpoint
        // name like "Headphones" swallow any similarly named device.
        return btDevices.FirstOrDefault(bt =>
            bt.Name.Length >= MinBluetoothNameMatchLength && (
                audioDevice.Name.Contains(bt.Name, StringComparison.OrdinalIgnoreCase) ||
                audioDevice.FriendlyName.Contains(bt.Name, StringComparison.OrdinalIgnoreCase)));
    }

    private void EnrichAudioDevicesWithBluetooth(
        ObservableCollection<AudioDeviceInfo> devices,
        List<BluetoothDeviceInfo> btDevices,
        PropertyChangedEventHandler? handler,
        bool setAutoConnect)
    {
        foreach (var audioDevice in devices)
        {
            var matchingBt = FindMatchingBtDevice(audioDevice, btDevices);
            if (matchingBt == null) continue;

            audioDevice.IsBluetooth = true;
            audioDevice.MacAddress = matchingBt.MacAddress;
            audioDevice.Profile = AudioDeviceInfo.DetectProfile(audioDevice.Name, audioDevice.FriendlyName);

            if (setAutoConnect && handler != null)
            {
                audioDevice.PropertyChanged -= handler;
                audioDevice.AutoConnectEnabled = _bluetoothService.ReadAutoConnectFromRegistry(matchingBt.MacAddress);
                audioDevice.PropertyChanged += handler;
            }
        }
    }

    // ─────────────────────────── live device-change handling ───────────────────────────

    private void OnDeviceListChanged() => _ = RefreshAllAsync();

    private void OnDefaultDeviceChanged(string deviceId, bool isInput)
    {
        if (isInput) _currentInputId = deviceId;
        else _currentOutputId = deviceId;

        var devices = isInput ? InputAudioDevices : AudioDevices;
        foreach (var d in devices)
            d.IsDefault = d.Id == deviceId;

        var matched = devices.FirstOrDefault(d => d.Id == deviceId);
        var displayName = matched?.DisplayName;

        if (displayName != null)
        {
            if (isInput) CurrentInputDevice = displayName;
            else CurrentAudioDevice = displayName;
        }

        ActiveDeviceChanged?.Invoke();

        // We already raised a banner for this one on the way in.
        if (ConsumeBannerSuppression(deviceId)) return;

        // A Bluetooth device that just connected already got a banner; the switch is its consequence.
        if (matched?.MacAddress != null && IsRecentlyConnected(matched.MacAddress)) return;

        if (displayName == null)
        {
            // The lists haven't caught up with a brand-new endpoint yet — the refresh will name it.
            return;
        }

        RaiseNotification(new DeviceNotification(
            displayName,
            matched?.IconKey ?? (isInput ? "Icon.Microphone" : "Icon.SpeakerHifi"),
            isInput,
            DeviceNotificationKind.Switched));
    }

    private void OnDeviceBecameActive(string deviceId)
    {
        var isOutputRule = _settings.AutoSwitchDeviceIds.Contains(deviceId);
        var isInputRule = _settings.AutoSwitchInputDeviceIds.Contains(deviceId);
        if (!isOutputRule && !isInputRule) return;

        _ = AutoSwitchToAsync(deviceId, isInput: isInputRule && !isOutputRule);
    }

    private async Task AutoSwitchToAsync(string deviceId, bool isInput)
    {
        // An endpoint that just reported Active isn't always ready to be made default yet.
        await Task.Delay(AutoSwitchSettleDelay);

        if (!AudioDeviceService.IsDeviceActive(deviceId)) return;

        var previous = isInput ? _currentInputId : _currentOutputId;
        if (previous == deviceId) return;

        try
        {
            _audioService.SetDefaultDevice(deviceId);
        }
        catch (Exception ex)
        {
            StatusText = $"Auto-switch failed: {ex.Message}";
            return;
        }

        if (isInput) _revertInputToId = previous;
        else _revertOutputToId = previous;
    }

    private void OnDeviceBecameInactive(string deviceId)
    {
        if (!_settings.RevertOnDisconnect) return;

        if (deviceId == _currentOutputId && _revertOutputToId != null)
        {
            RevertTo(_revertOutputToId, isInput: false);
            _revertOutputToId = null;
        }
        else if (deviceId == _currentInputId && _revertInputToId != null)
        {
            RevertTo(_revertInputToId, isInput: true);
            _revertInputToId = null;
        }
    }

    private void RevertTo(string deviceId, bool isInput)
    {
        if (!AudioDeviceService.IsDeviceActive(deviceId)) return;

        try
        {
            _audioService.SetDefaultDevice(deviceId);
            var label = isInput ? "input" : "output";
            StatusText = $"Restored previous {label} device";
        }
        catch (Exception ex)
        {
            StatusText = $"Failed to restore previous device: {ex.Message}";
        }
    }

    private void OnBluetoothDeviceConnected(string mac, string name)
    {
        Dispatch(() =>
        {
            _recentlyConnectedMac = mac;
            _recentlyConnectedUntil = DateTime.UtcNow + ConnectCoversSwitchWindow;

            UpdateBluetoothConnectionState(mac, connected: true);

            RaiseNotification(new DeviceNotification(
                ResolveBluetoothDisplayName(mac, name),
                ResolveBluetoothIcon(mac, name),
                IsInput: false,
                Kind: DeviceNotificationKind.Connected));

            _ = RefreshAllAsync();
        });
    }

    private void OnBluetoothDeviceDisconnected(string mac, string name)
    {
        Dispatch(() =>
        {
            UpdateBluetoothConnectionState(mac, connected: false);

            RaiseNotification(new DeviceNotification(
                ResolveBluetoothDisplayName(mac, name),
                ResolveBluetoothIcon(mac, name),
                IsInput: false,
                Kind: DeviceNotificationKind.Disconnected));

            _ = RefreshAllAsync();
        });
    }

    private void UpdateBluetoothConnectionState(string mac, bool connected)
    {
        foreach (var bt in BluetoothDevices)
        {
            if (bt.MacAddress.Equals(mac, StringComparison.OrdinalIgnoreCase))
                bt.IsConnected = connected;
        }
    }

    /// <summary>Prefers the alias the user gave the matching audio endpoint over the raw Bluetooth name.</summary>
    private string ResolveBluetoothDisplayName(string mac, string fallback)
    {
        var match = AudioDevices.FirstOrDefault(d =>
            d.MacAddress != null && d.MacAddress.Equals(mac, StringComparison.OrdinalIgnoreCase));

        if (match != null && !string.IsNullOrEmpty(match.Alias)) return match.Alias;
        return string.IsNullOrWhiteSpace(fallback) ? (match?.DisplayName ?? "Bluetooth device") : fallback;
    }

    private string ResolveBluetoothIcon(string mac, string name)
    {
        var match = AudioDevices.FirstOrDefault(d =>
            d.MacAddress != null && d.MacAddress.Equals(mac, StringComparison.OrdinalIgnoreCase));

        return match?.IconKey ?? DeviceIconHelper.GuessIcon(name, name, isInput: false);
    }

    private bool IsRecentlyConnected(string mac) =>
        _recentlyConnectedMac != null
        && _recentlyConnectedMac.Equals(mac, StringComparison.OrdinalIgnoreCase)
        && DateTime.UtcNow < _recentlyConnectedUntil;

    private void SuppressNextBannerFor(string deviceId)
    {
        _suppressBannerForId = deviceId;
        _suppressBannerUntil = DateTime.UtcNow + BannerSuppressionWindow;
    }

    private bool ConsumeBannerSuppression(string deviceId)
    {
        if (_suppressBannerForId != deviceId || DateTime.UtcNow >= _suppressBannerUntil) return false;
        _suppressBannerForId = null;
        return true;
    }

    private void RaiseNotification(DeviceNotification notification) => DeviceNotified?.Invoke(notification);

    private static void Dispatch(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;

        try
        {
            dispatcher.BeginInvoke(action);
        }
        catch (TaskCanceledException) { }
    }

    // ──────────────────────────── per-device property changes ────────────────────────────

    private void OnBluetoothDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BluetoothDeviceInfo.AutoConnectEnabled) && sender is BluetoothDeviceInfo device)
        {
            _ = HandleAutoConnectToggleAsync(device);
        }
    }

    private async Task HandleAutoConnectToggleAsync(BluetoothDeviceInfo device)
    {
        await ToggleAutoConnectAsync(
            device.AutoConnectEnabled, device.Name, device.MacAddress,
            handler: OnBluetoothDevicePropertyChanged,
            setEnabled: v => device.AutoConnectEnabled = v,
            subscribe: h => device.PropertyChanged += h,
            unsubscribe: h => device.PropertyChanged -= h);
    }

    private void OnAudioDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not AudioDeviceInfo device) return;

        switch (e.PropertyName)
        {
            case nameof(AudioDeviceInfo.IsInRotation):
                UpdateIdList(_settings.RotationDeviceIds, device.Id, device.IsInRotation);
                break;

            case nameof(AudioDeviceInfo.AutoSwitchEnabled):
                UpdateIdList(_settings.AutoSwitchDeviceIds, device.Id, device.AutoSwitchEnabled);
                StatusText = device.AutoSwitchEnabled
                    ? $"{device.DisplayName} will become default when it connects"
                    : $"Auto-switch disabled for {device.DisplayName}";
                break;

            case nameof(AudioDeviceInfo.Alias):
                UpdateAlias(device);
                break;

            case nameof(AudioDeviceInfo.AutoConnectEnabled) when device.IsBluetooth && device.MacAddress != null:
                _ = ToggleAutoConnectAsync(
                    device.AutoConnectEnabled, device.DisplayName, device.MacAddress,
                    handler: OnAudioDevicePropertyChanged,
                    setEnabled: v => device.AutoConnectEnabled = v,
                    subscribe: h => device.PropertyChanged += h,
                    unsubscribe: h => device.PropertyChanged -= h);
                return; // ToggleAutoConnectAsync owns persistence for this one
        }
    }

    private void OnInputAudioDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not AudioDeviceInfo device) return;

        switch (e.PropertyName)
        {
            case nameof(AudioDeviceInfo.IsInRotation):
                UpdateIdList(_settings.InputRotationDeviceIds, device.Id, device.IsInRotation);
                break;

            case nameof(AudioDeviceInfo.AutoSwitchEnabled):
                UpdateIdList(_settings.AutoSwitchInputDeviceIds, device.Id, device.AutoSwitchEnabled);
                break;

            case nameof(AudioDeviceInfo.Alias):
                UpdateAlias(device);
                break;
        }
    }

    private void UpdateIdList(List<string> list, string id, bool include)
    {
        if (include)
        {
            if (!list.Contains(id)) list.Add(id);
        }
        else
        {
            list.Remove(id);
        }
        _settingsService.Save(_settings);
    }

    private void UpdateAlias(AudioDeviceInfo device)
    {
        if (string.IsNullOrWhiteSpace(device.Alias))
            _settings.DeviceAliases.Remove(device.Id);
        else
            _settings.DeviceAliases[device.Id] = device.Alias.Trim();

        _settingsService.Save(_settings);

        if (device.IsDefault)
        {
            if (InputAudioDevices.Contains(device)) CurrentInputDevice = device.DisplayName;
            else CurrentAudioDevice = device.DisplayName;
            ActiveDeviceChanged?.Invoke();
        }
    }

    private async Task ToggleAutoConnectAsync(
        bool newValue, string displayName, string macAddress,
        PropertyChangedEventHandler handler,
        Action<bool> setEnabled,
        Action<PropertyChangedEventHandler> subscribe,
        Action<PropertyChangedEventHandler> unsubscribe)
    {
        if (!ShowAutoConnectWarning(newValue, displayName))
        {
            unsubscribe(handler);
            setEnabled(!newValue);
            subscribe(handler);
            return;
        }

        StatusText = $"Requesting admin permission for {displayName}...";
        var success = await ElevationHelper.SetAutoConnectAsync(macAddress, newValue);

        if (success)
        {
            var verified = _bluetoothService.ReadAutoConnectFromRegistry(macAddress) == newValue;
            if (verified)
            {
                var extra = newValue ? "Bluetooth adapter restarted." : "Bluetooth service restarted.";
                StatusText = $"Auto-connect {(newValue ? "enabled" : "disabled")} for {displayName}. {extra}";
            }
            else
            {
                StatusText = $"Warning: registry write returned success but verification failed for {displayName}";
            }
        }
        else
        {
            unsubscribe(handler);
            setEnabled(!newValue);
            subscribe(handler);
            StatusText = "Auto-connect change cancelled or failed";
        }
    }

    // ─────────────────────────────────── icons ───────────────────────────────────

    private void LoadAvailableIcons()
    {
        AllAvailableIcons.Clear();
        foreach (var icon in DeviceIconHelper.BuiltInIcons)
            AllAvailableIcons.Add(icon);
        foreach (var icon in DeviceIconHelper.GetCustomIcons())
            AllAvailableIcons.Add(icon);
    }

    public void AddCustomIcon(string path)
    {
        if (!AllAvailableIcons.Contains(path))
            AllAvailableIcons.Add(path);
    }

    public void SetDeviceIcon(AudioDeviceInfo device, string iconKey)
    {
        device.IconKey = iconKey;
        _settings.DeviceIconOverrides[device.Id] = iconKey;
        _settingsService.Save(_settings);
    }

    // ────────────────────────────────── commands ──────────────────────────────────

    [RelayCommand]
    private void SetDefaultAudioDevice(AudioDeviceInfo device) => SetDefault(device, isInput: false);

    [RelayCommand]
    private void SetDefaultInputDevice(AudioDeviceInfo device) => SetDefault(device, isInput: true);

    private void SetDefault(AudioDeviceInfo device, bool isInput)
    {
        try
        {
            _audioService.SetDefaultDevice(device.Id);

            var devices = isInput ? InputAudioDevices : AudioDevices;
            foreach (var d in devices)
                d.IsDefault = d.Id == device.Id;

            if (isInput)
            {
                CurrentInputDevice = device.DisplayName;
                _currentInputId = device.Id;
            }
            else
            {
                CurrentAudioDevice = device.DisplayName;
                _currentOutputId = device.Id;
            }

            var label = isInput ? "Default input set to" : "Default audio set to";
            StatusText = $"{label}: {device.DisplayName}";

            // Raise the banner here for immediate feedback, and stop the endpoint notifier
            // from raising a second one for the same change a moment later.
            SuppressNextBannerFor(device.Id);
            RaiseNotification(new DeviceNotification(
                device.DisplayName, device.IconKey, isInput, DeviceNotificationKind.Switched));

            ActiveDeviceChanged?.Invoke();
        }
        catch (Exception ex)
        {
            StatusText = $"Failed to set default device: {ex.Message}";
        }
    }

    [RelayCommand]
    private void TestNotification()
    {
        var sample = AudioDevices.FirstOrDefault(d => d.IsDefault) ?? AudioDevices.FirstOrDefault();
        RaiseNotification(new DeviceNotification(
            sample?.DisplayName ?? "Test Device",
            sample?.IconKey ?? "Icon.SpeakerHifi",
            IsInput: false,
            Kind: DeviceNotificationKind.Switched));
    }

    [RelayCommand]
    private void StartHotkeyCapture()
    {
        IsCapturingHotkey = true;
        HotkeyDisplayText = "Press a key combination...";
    }

    [RelayCommand]
    private void StartInputHotkeyCapture()
    {
        IsCapturingInputHotkey = true;
        InputHotkeyDisplayText = "Press a key combination...";
    }

    public void OnHotkeyCaptured(Key key, ModifierKeys modifiers) =>
        ProcessHotkeyCapture(key, modifiers, isInput: false);

    public void OnInputHotkeyCaptured(Key key, ModifierKeys modifiers) =>
        ProcessHotkeyCapture(key, modifiers, isInput: true);

    /// <summary>Maps WPF modifiers onto the RegisterHotKey MOD_* flags.</summary>
    public static uint ToHotkeyModifiers(ModifierKeys modifiers)
    {
        uint mod = 0;
        if (modifiers.HasFlag(ModifierKeys.Control)) mod |= Interop.HotkeyInterop.MOD_CONTROL;
        if (modifiers.HasFlag(ModifierKeys.Alt)) mod |= Interop.HotkeyInterop.MOD_ALT;
        if (modifiers.HasFlag(ModifierKeys.Shift)) mod |= Interop.HotkeyInterop.MOD_SHIFT;
        if (modifiers.HasFlag(ModifierKeys.Windows)) mod |= Interop.HotkeyInterop.MOD_WIN;
        return mod;
    }

    private void ProcessHotkeyCapture(Key key, ModifierKeys modifiers, bool isInput)
    {
        if (isInput ? !IsCapturingInputHotkey : !IsCapturingHotkey) return;

        if (key == Key.Escape)
        {
            EndHotkeyCapture(isInput);
            RestoreHotkeyDisplay(isInput);
            return;
        }

        // Ignore modifier-only keys — the user is still assembling the combination.
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System)
            return;

        var mod = ToHotkeyModifiers(modifiers);

        // A bare key would be swallowed globally, everywhere in Windows, with no way out but the
        // Clear button. Keep waiting instead of registering it.
        if (mod == 0)
        {
            var label = isInput ? "input hotkey" : "hotkey";
            StatusText = $"Add Ctrl, Alt, Shift or Win to the {label} — a plain key would block that key system-wide";
            return;
        }

        EndHotkeyCapture(isInput);

        var binding = new HotkeyBinding { Modifiers = mod, VirtualKey = (uint)KeyInterop.VirtualKeyFromKey(key) };
        var registered = isInput ? _hotkeyService.RegisterInput(binding) : _hotkeyService.Register(binding);

        if (registered)
        {
            if (isInput)
            {
                _settings.InputCycleHotkey = binding;
                InputHotkeyDisplayText = binding.DisplayString;
            }
            else
            {
                _settings.CycleHotkey = binding;
                HotkeyDisplayText = binding.DisplayString;
            }
            _settingsService.Save(_settings);
            StatusText = $"{(isInput ? "Input hotkey" : "Hotkey")} set to: {binding.DisplayString}";
        }
        else
        {
            RestoreHotkeyDisplay(isInput);
            StatusText = $"Failed to register {(isInput ? "input hotkey" : "hotkey")} — may be in use by another app";
        }
    }

    private void EndHotkeyCapture(bool isInput)
    {
        if (isInput) IsCapturingInputHotkey = false;
        else IsCapturingHotkey = false;
    }

    private void RestoreHotkeyDisplay(bool isInput)
    {
        var fallback = (isInput ? _settings.InputCycleHotkey : _settings.CycleHotkey)?.DisplayString ?? "Not configured";
        if (isInput) InputHotkeyDisplayText = fallback;
        else HotkeyDisplayText = fallback;
    }

    [RelayCommand]
    private void ClearHotkey()
    {
        _hotkeyService.Unregister();
        _settings.CycleHotkey = null;
        HotkeyDisplayText = "Not configured";
        _settingsService.Save(_settings);
        StatusText = "Hotkey cleared";
    }

    [RelayCommand]
    private void ClearInputHotkey()
    {
        _hotkeyService.UnregisterInput();
        _settings.InputCycleHotkey = null;
        InputHotkeyDisplayText = "Not configured";
        _settingsService.Save(_settings);
        StatusText = "Input hotkey cleared";
    }

    // ──────────────────────── hiding devices between tabs ────────────────────────

    [RelayCommand]
    private void MoveToBluetoothTab(AudioDeviceInfo device)
    {
        if (!_settings.DevicesMovedToBluetoothTab.Contains(device.Id))
            _settings.DevicesMovedToBluetoothTab.Add(device.Id);

        _settings.HiddenDeviceNames[device.Id] = device.DisplayName;
        _settings.RotationDeviceIds.Remove(device.Id);
        _settings.AutoSwitchDeviceIds.Remove(device.Id);
        _settingsService.Save(_settings);

        AudioDevices.Remove(device);
        RebuildHiddenDevices();
        StatusText = $"Moved {device.DisplayName} to Bluetooth tab — undo it under Settings › Hidden Devices";
    }

    [RelayCommand]
    private void MoveToAudioTab(BluetoothDeviceInfo device)
    {
        if (!_settings.DevicesMovedToAudioTab.Contains(device.Id))
            _settings.DevicesMovedToAudioTab.Add(device.Id);

        _settings.HiddenDeviceNames[device.Id] = device.Name;
        _settingsService.Save(_settings);

        BluetoothDevices.Remove(device);
        RebuildHiddenDevices();
        StatusText = $"Moved {device.Name} to Audio tab — undo it under Settings › Hidden Devices";
    }

    [RelayCommand]
    private void RestoreHiddenDevice(HiddenDeviceEntry entry)
    {
        _settings.DevicesMovedToAudioTab.Remove(entry.Id);
        _settings.DevicesMovedToBluetoothTab.Remove(entry.Id);
        _settings.HiddenDeviceNames.Remove(entry.Id);
        _settingsService.Save(_settings);

        RebuildHiddenDevices();
        StatusText = $"Restored {entry.Name}";
        _ = RefreshAllAsync();
    }

    [RelayCommand]
    private void RestoreAllHiddenDevices()
    {
        _settings.DevicesMovedToAudioTab.Clear();
        _settings.DevicesMovedToBluetoothTab.Clear();
        _settings.HiddenDeviceNames.Clear();
        _settingsService.Save(_settings);

        RebuildHiddenDevices();
        StatusText = "Restored all hidden devices";
        _ = RefreshAllAsync();
    }

    private void RebuildHiddenDevices()
    {
        HiddenDevices.Clear();

        foreach (var id in _settings.DevicesMovedToBluetoothTab)
            HiddenDevices.Add(new HiddenDeviceEntry(id, _settings.HiddenDeviceNames.GetValueOrDefault(id, id), "Bluetooth tab"));

        foreach (var id in _settings.DevicesMovedToAudioTab)
            HiddenDevices.Add(new HiddenDeviceEntry(id, _settings.HiddenDeviceNames.GetValueOrDefault(id, id), "Audio tab"));

        OnPropertyChanged(nameof(HasHiddenDevices));
    }

    // ─────────────────────────────────── cycling ───────────────────────────────────

    private void OnHotkeyPressed() => CycleDevice(isInput: false);

    private void OnInputHotkeyPressed() => CycleDevice(isInput: true);

    private void CycleDevice(bool isInput)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            var rotationIds = isInput ? _settings.InputRotationDeviceIds : _settings.RotationDeviceIds;
            var deviceName = isInput
                ? _audioService.CycleNextInput(rotationIds)
                : _audioService.CycleNext(rotationIds);

            if (deviceName == null)
            {
                StatusText = $"No connected {(isInput ? "input devices" : "devices")} in rotation";
                return;
            }

            StatusText = $"{(isInput ? "Input switched to" : "Switched to")}: {deviceName}";

            var defaultId = isInput ? _audioService.GetDefaultInputDeviceId() : _audioService.GetDefaultDeviceId();
            var devices = isInput ? InputAudioDevices : AudioDevices;
            foreach (var d in devices)
                d.IsDefault = d.Id == defaultId;

            var matchedDevice = devices.FirstOrDefault(d => d.Id == defaultId);
            var displayName = matchedDevice?.DisplayName ?? deviceName;

            if (isInput)
            {
                CurrentInputDevice = displayName;
                _currentInputId = defaultId;
            }
            else
            {
                CurrentAudioDevice = displayName;
                _currentOutputId = defaultId;
            }

            if (defaultId != null) SuppressNextBannerFor(defaultId);

            RaiseNotification(new DeviceNotification(
                displayName,
                matchedDevice?.IconKey ?? (isInput ? "Icon.Microphone" : "Icon.SpeakerHifi"),
                isInput,
                DeviceNotificationKind.Switched));

            ActiveDeviceChanged?.Invoke();
        });
    }

    // ─────────────────────────────────── misc ───────────────────────────────────

    private bool ShowAutoConnectWarning(bool enabling, string deviceName)
    {
        if (_settings.SuppressAutoConnectWarning) return true;

        var action = enabling ? "enable" : "disable";
        var detail = enabling
            ? "Bluetooth adapter needs to restart for this to take effect. Restart the driver? (All devices will briefly disconnect and reconnect)"
            : "Disabling auto-connect will restart the Bluetooth service, which briefly disconnects all Bluetooth devices.";

        var dialog = new WarningDialog(
            $"Are you sure you want to {action} auto-connect for {deviceName}?",
            detail);

        var result = dialog.ShowDialog() == true;

        if (dialog.DontShowAgain)
        {
            _settings.SuppressAutoConnectWarning = true;
            _settingsService.Save(_settings);
        }

        return result;
    }

    [RelayCommand]
    private void ResetWarnings()
    {
        _settings.SuppressAutoConnectWarning = false;
        _settingsService.Save(_settings);
        StatusText = "All warning messages have been reset";
    }

    [RelayCommand]
    private void OpenIconsFolder()
    {
        try
        {
            DeviceIconHelper.EnsureIconsFolder();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = DeviceIconHelper.IconsFolder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            StatusText = $"Couldn't open the icons folder: {ex.Message}";
        }
    }

    public void Cleanup()
    {
        _statusResetTimer?.Stop();

        if (_endpointNotifier != null)
        {
            _endpointNotifier.DefaultDeviceChanged -= OnDefaultDeviceChanged;
            _endpointNotifier.DeviceListChanged -= OnDeviceListChanged;
            _endpointNotifier.DeviceBecameActive -= OnDeviceBecameActive;
            _endpointNotifier.DeviceBecameInactive -= OnDeviceBecameInactive;
            _endpointNotifier.Dispose();
            _endpointNotifier = null;
        }

        _bluetoothService.DeviceConnected -= OnBluetoothDeviceConnected;
        _bluetoothService.DeviceDisconnected -= OnBluetoothDeviceDisconnected;
        _bluetoothService.Dispose();

        _settingsService.SaveImmediate(_settings);
        _hotkeyService.Dispose();
    }

    // ─────────────────────── bluetooth radios ───────────────────────

    public ObservableCollection<BluetoothRadioInfo> BluetoothRadios { get; } = new();

    /// <summary>Only worth surfacing the radio UI when there is more than one adapter to choose between.</summary>
    public bool HasMultipleRadios => BluetoothRadios.Count > 1;

    public bool HasPreferredRadio => BluetoothRadios.Any(r => r.IsPreferred);

    /// <summary>
    /// Raised when the active adapter has drifted from the preference. The window turns this into a
    /// tray balloon — a message on a tab nobody has open is not a warning.
    /// </summary>
    public event Action<string>? RadioAttentionRequested;

    /// <summary>
    /// Re-announces a warning found during construction. The startup check runs before the window is
    /// loaded, so the tray icon does not exist yet and the event would go nowhere.
    /// </summary>
    public void AnnouncePendingRadioWarning()
    {
        if (HasRadioWarning && !string.IsNullOrEmpty(RadioStatusMessage))
            RadioAttentionRequested?.Invoke(RadioStatusMessage);
    }

    [ObservableProperty]
    private string _radioStatusMessage = string.Empty;

    /// <summary>True when the drift is something the user can actually act on.</summary>
    [ObservableProperty]
    private bool _hasRadioWarning;

    /// <summary>
    /// Re-reads the radios and compares them against the stored preference.
    /// </summary>
    /// <remarks>
    /// Deliberately unelevated and silent: this runs at startup, so it must never raise a UAC prompt
    /// of its own. When the layout has drifted it only sets a message — acting on it stays an explicit
    /// user click. In the steady state (rival radio disabled, which persists across reboots) this is
    /// a no-op forever.
    /// </remarks>
    public void RefreshRadios()
    {
        var previousMessage = RadioStatusMessage;
        var preferredId = _settings.PreferredRadioInstanceId;
        var radios = BluetoothRadioService.GetRadios(preferredId);

        BluetoothRadios.Clear();
        foreach (var radio in radios)
            BluetoothRadios.Add(radio);

        OnPropertyChanged(nameof(HasMultipleRadios));
        OnPropertyChanged(nameof(HasPreferredRadio));

        var preferredName = radios.FirstOrDefault(r => r.IsPreferred)?.Name ?? "The preferred adapter";
        var activeName = radios.FirstOrDefault(r => r.IsHealthy)?.Name ?? "no adapter";

        var (message, warn) = BluetoothRadioService.Evaluate(radios, preferredId) switch
        {
            RadioState.PreferredNotActive =>
                ($"{preferredName} is set as preferred but Windows is using {activeName}.", true),

            // Not actionable: disabling the remaining radio while the preferred one is unplugged
            // would leave the machine with no Bluetooth at all.
            RadioState.PreferredMissing =>
                ($"Preferred Bluetooth adapter isn't connected — Windows is using {activeName}.", false),

            RadioState.NotHardened when !_settings.SuppressRadioHardenPrompt =>
                ($"{preferredName} works, but another adapter is still enabled and can take over on the next restart.", true),

            _ => (string.Empty, false)
        };

        var isNewWarning = warn && message != previousMessage;

        RadioStatusMessage = message;
        HasRadioWarning = warn;

        // Only on a change, so a manual refresh doesn't re-balloon what the user already saw.
        if (isNewWarning)
            RadioAttentionRequested?.Invoke(message);
    }

    [RelayCommand]
    private async Task MakeRadioPreferredAsync(BluetoothRadioInfo? radio)
    {
        if (radio == null) return;

        if (!BluetoothRadioService.IsValidRadioInstanceId(radio.InstanceId))
        {
            StatusText = $"Refusing to act on a malformed instance ID for {radio.Name}";
            return;
        }

        var rivals = BluetoothRadios.Where(r => !ReferenceEquals(r, radio)).ToList();
        if (rivals.Count > 0 && !ConfirmRadioSwitch(radio, rivals)) return;

        StatusText = $"Requesting admin permission to switch to {radio.Name}...";
        var success = await ElevationHelper.SetActiveRadioAsync(radio.InstanceId);

        if (!success)
        {
            // The helper restores the previous adapter rather than leaving the machine with none,
            // so the UI has to re-read: the layout may well have changed even though this failed.
            RefreshRadios();

            StatusText = $"Couldn't bring up {radio.Name} — previous adapter restored. " +
                         "Unplug and replug it, or restart, then try again";
            return;
        }

        _settings.PreferredRadioInstanceId = radio.InstanceId;
        _settings.SuppressRadioHardenPrompt = false;
        _settingsService.Save(_settings);

        RefreshRadios();

        // Windows does not always bring the radio up the instant pnputil returns.
        var live = BluetoothRadios.FirstOrDefault(r => r.IsPreferred)?.IsHealthy == true;
        StatusText = live
            ? $"{radio.Name} is now the active Bluetooth radio — paired devices must be paired again to it"
            : $"Switched to {radio.Name}, but Windows hasn't brought it up yet — a restart may be needed";
    }

    [RelayCommand]
    private void ClearPreferredRadio()
    {
        _settings.PreferredRadioInstanceId = null;
        _settings.SuppressRadioHardenPrompt = false;
        _settingsService.Save(_settings);

        RefreshRadios();
        StatusText = "Cleared the preferred adapter — the app will no longer manage Bluetooth radios";
    }

    /// <summary>Stops the "another adapter is still enabled" nudge without changing any hardware state.</summary>
    [RelayCommand]
    private void DismissRadioWarning()
    {
        _settings.SuppressRadioHardenPrompt = true;
        _settingsService.Save(_settings);

        RadioStatusMessage = string.Empty;
        HasRadioWarning = false;
    }

    private static bool ConfirmRadioSwitch(BluetoothRadioInfo target, IReadOnlyList<BluetoothRadioInfo> rivals)
    {
        var names = string.Join(", ", rivals.Select(r => r.Name));

        var dialog = new WarningDialog(
            $"Make {target.Name} the only Bluetooth adapter?",
            $"This disables {names}. The disable persists across restarts, which is what stops the " +
            "other adapter from taking over at boot — re-enable it here or in Device Manager to undo." +
            Environment.NewLine + Environment.NewLine +
            "Pairings are stored on the adapter itself, not in Windows, so every device you have paired " +
            "will need pairing again. Remove them from Windows Bluetooth settings first, otherwise they " +
            "will look paired but refuse to connect.");

        return dialog.ShowDialog() == true;
    }
}

/// <param name="Id">Device id as stored in settings.</param>
/// <param name="Name">Last known display name, so the entry is recognisable.</param>
/// <param name="MovedTo">Which tab it was moved to.</param>
public record HiddenDeviceEntry(string Id, string Name, string MovedTo);

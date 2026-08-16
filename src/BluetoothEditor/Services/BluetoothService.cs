using BluetoothEditor.Models;
using Microsoft.Win32;
using Windows.Devices.Enumeration;

namespace BluetoothEditor.Services;

public class BluetoothService : IDisposable
{
    private const string BthPortRegistryPath = @"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices";
    private const string BluetoothProtocolId = "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}";

    private const string AepAddress = "System.Devices.Aep.DeviceAddress";
    private const string AepIsConnected = "System.Devices.Aep.IsConnected";
    private const string AepContainerId = "System.Devices.ContainerId";

    private static readonly string[] RequestedProperties =
    {
        AepAddress,
        AepIsConnected,
        "System.Devices.Aep.IsPaired",
        AepContainerId
    };

    private static string Selector =>
        $"System.Devices.Aep.ProtocolId:=\"{BluetoothProtocolId}\" AND " +
        "System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True";

    private readonly object _gate = new();

    /// <summary>Per association endpoint: the MAC and name it belongs to, plus its last known connected state.</summary>
    private readonly Dictionary<string, (string Mac, string Name, bool Connected)> _endpoints = new();

    /// <summary>MACs currently considered connected — a device is connected if any of its endpoints is.</summary>
    private readonly HashSet<string> _connectedMacs = new(StringComparer.OrdinalIgnoreCase);

    private DeviceWatcher? _watcher;

    /// <summary>Suppresses events during the watcher's initial enumeration, which replays existing state.</summary>
    private bool _initialEnumerationComplete;

    /// <summary>Raised when a paired device finishes connecting. Args: (macAddress, deviceName).</summary>
    public event Action<string, string>? DeviceConnected;

    /// <summary>Raised when a paired device drops off. Args: (macAddress, deviceName).</summary>
    public event Action<string, string>? DeviceDisconnected;

    public async Task<List<BluetoothDeviceInfo>> GetPairedDevicesAsync()
    {
        // Deduplicate by MAC — WinRT returns multiple endpoints per device (A2DP, HFP, etc.)
        var seen = new Dictionary<string, BluetoothDeviceInfo>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var foundDevices = await DeviceInformation.FindAllAsync(
                Selector, RequestedProperties, DeviceInformationKind.AssociationEndpoint);

            foreach (var device in foundDevices)
            {
                var mac = NormalizeMac(device.Properties.TryGetValue(AepAddress, out var macObj) ? macObj?.ToString() : null);
                if (string.IsNullOrEmpty(mac)) continue;

                var isConnected = device.Properties.TryGetValue(AepIsConnected, out var connObj)
                    && connObj is bool conn && conn;

                Guid? containerId = device.Properties.TryGetValue(AepContainerId, out var cidObj) && cidObj is Guid cid
                    ? cid
                    : null;

                // Keep the entry with the best info (prefer connected, prefer named)
                if (seen.TryGetValue(mac, out var existing))
                {
                    if (isConnected && !existing.IsConnected)
                        existing.IsConnected = true;
                    if (string.IsNullOrEmpty(existing.Name) && !string.IsNullOrEmpty(device.Name))
                        existing.Name = device.Name;
                    if (existing.ContainerId == null && containerId != null)
                        existing.ContainerId = containerId;
                    continue;
                }

                seen[mac] = new BluetoothDeviceInfo
                {
                    Id = device.Id,
                    Name = device.Name,
                    MacAddress = mac,
                    IsPaired = true,
                    IsConnected = isConnected,
                    AutoConnectEnabled = ReadAutoConnectFromRegistry(mac),
                    ContainerId = containerId
                };
            }
        }
        catch
        {
            // WinRT enumeration failed
        }

        return seen.Values.ToList();
    }

    /// <summary>
    /// Starts a live watcher so connect/disconnect is observed as it happens rather than on the next
    /// manual refresh. Events fire on a WinRT worker thread — subscribers must marshal.
    /// </summary>
    public void StartWatching()
    {
        if (_watcher != null) return;

        try
        {
            _watcher = DeviceInformation.CreateWatcher(
                Selector, RequestedProperties, DeviceInformationKind.AssociationEndpoint);

            _watcher.Added += OnWatcherAdded;
            _watcher.Updated += OnWatcherUpdated;
            _watcher.Removed += OnWatcherRemoved;
            _watcher.EnumerationCompleted += (_, _) => _initialEnumerationComplete = true;

            _watcher.Start();
        }
        catch
        {
            // Watching is an enhancement; manual refresh still works without it.
            _watcher = null;
        }
    }

    private void OnWatcherAdded(DeviceWatcher sender, DeviceInformation info)
    {
        var mac = NormalizeMac(info.Properties.TryGetValue(AepAddress, out var macObj) ? macObj?.ToString() : null);
        if (string.IsNullOrEmpty(mac)) return;

        var connected = info.Properties.TryGetValue(AepIsConnected, out var connObj) && connObj is bool c && c;

        lock (_gate)
        {
            _endpoints[info.Id] = (mac, info.Name ?? "", connected);
        }

        Reconcile(mac, info.Name ?? "");
    }

    private void OnWatcherUpdated(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        string mac, name;

        lock (_gate)
        {
            if (!_endpoints.TryGetValue(update.Id, out var known)) return;

            // Updates only carry the properties that actually changed.
            var connected = update.Properties.TryGetValue(AepIsConnected, out var connObj) && connObj is bool c
                ? c
                : known.Connected;

            _endpoints[update.Id] = (known.Mac, known.Name, connected);
            mac = known.Mac;
            name = known.Name;
        }

        Reconcile(mac, name);
    }

    private void OnWatcherRemoved(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        string mac, name;

        lock (_gate)
        {
            if (!_endpoints.TryGetValue(update.Id, out var known)) return;
            _endpoints.Remove(update.Id);
            mac = known.Mac;
            name = known.Name;
        }

        Reconcile(mac, name);
    }

    /// <summary>
    /// Recomputes whether a MAC is connected across all its endpoints and raises an event only on a
    /// genuine transition, so the three-or-so endpoints of one headset produce one notification.
    /// </summary>
    private void Reconcile(string mac, string fallbackName)
    {
        bool nowConnected;
        bool wasConnected;
        string name = fallbackName;

        lock (_gate)
        {
            nowConnected = false;
            foreach (var entry in _endpoints.Values)
            {
                if (!entry.Mac.Equals(mac, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(entry.Name)) name = entry.Name;
                if (entry.Connected) nowConnected = true;
            }

            wasConnected = _connectedMacs.Contains(mac);
            if (nowConnected == wasConnected) return;

            if (nowConnected) _connectedMacs.Add(mac);
            else _connectedMacs.Remove(mac);
        }

        // The initial enumeration replays existing state; it isn't news.
        if (!_initialEnumerationComplete) return;

        if (nowConnected)
            DeviceConnected?.Invoke(mac, name);
        else
            DeviceDisconnected?.Invoke(mac, name);
    }

    private static string NormalizeMac(string? raw) =>
        raw?.Replace(":", "").Replace("-", "").ToUpperInvariant() ?? "";

    public bool ReadAutoConnectFromRegistry(string mac)
    {
        if (string.IsNullOrEmpty(mac)) return false;

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"{BthPortRegistryPath}\{mac}");
            if (key == null) return false;

            var value = key.GetValue("ConnectOnStart");
            return value is int intVal && intVal != 0;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_watcher == null) return;

        try
        {
            _watcher.Added -= OnWatcherAdded;
            _watcher.Updated -= OnWatcherUpdated;
            _watcher.Removed -= OnWatcherRemoved;

            if (_watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                _watcher.Stop();
        }
        catch { }

        _watcher = null;
    }
}

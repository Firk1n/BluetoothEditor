using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

// WinForms is referenced for the tray icon, which brings its own Timer into scope.
using Timer = System.Threading.Timer;

namespace BluetoothEditor.Services;

/// <summary>
/// Wraps the Core Audio <see cref="IMMNotificationClient"/> so the app learns about endpoint changes
/// it did not make itself — a headset connecting, a dock being unplugged, Windows re-pointing the default.
/// </summary>
/// <remarks>
/// Every callback arrives on a Core Audio worker thread. We do nothing there but stash a string and
/// arm a timer: calling back into <see cref="MMDeviceEnumerator"/> from inside a callback can deadlock,
/// and all consumers of these events touch the UI. Events are therefore always raised on the dispatcher.
/// </remarks>
public sealed class AudioEndpointNotifier : IMMNotificationClient, IDisposable
{
    // Windows raises OnDefaultDeviceChanged once per role, and SetDefaultDevice sets all three,
    // so a single logical switch can produce a burst. Coalesce it.
    private const int DefaultChangeDebounceMs = 250;
    private const int ListChangeDebounceMs = 600;

    private readonly Dispatcher _dispatcher;
    private readonly MMDeviceEnumerator _enumerator;
    private readonly object _gate = new();

    private Timer? _defaultChangeTimer;
    private Timer? _listChangeTimer;
    private string? _pendingRenderDefaultId;
    private string? _pendingCaptureDefaultId;
    private bool _registered;
    private bool _disposed;

    /// <summary>Raised when the default endpoint changes. Args: (deviceId, isInput).</summary>
    public event Action<string, bool>? DefaultDeviceChanged;

    /// <summary>Raised when endpoints are added, removed, or change state — the lists need rebuilding.</summary>
    public event Action? DeviceListChanged;

    /// <summary>Raised when an endpoint transitions into the Active state (device plugged in / connected).</summary>
    public event Action<string>? DeviceBecameActive;

    /// <summary>Raised when an endpoint leaves the Active state (unplugged, disabled, or removed).</summary>
    public event Action<string>? DeviceBecameInactive;

    public AudioEndpointNotifier(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _enumerator = new MMDeviceEnumerator();
    }

    public void Start()
    {
        if (_registered) return;
        try
        {
            _enumerator.RegisterEndpointNotificationCallback(this);
            _registered = true;
        }
        catch
        {
            // Without this the app still works, it just falls back to manual refresh.
        }
    }

    // ─────────────────────────── IMMNotificationClient ───────────────────────────
    // These run on a Core Audio thread. Keep them allocation-light and non-blocking.

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        // One role is enough to represent the change; Multimedia is what the rest of the app reads.
        if (role != Role.Multimedia) return;
        if (string.IsNullOrEmpty(defaultDeviceId)) return;

        lock (_gate)
        {
            if (_disposed) return;

            if (flow == DataFlow.Capture)
                _pendingCaptureDefaultId = defaultDeviceId;
            else
                _pendingRenderDefaultId = defaultDeviceId;

            _defaultChangeTimer ??= new Timer(FlushDefaultChange, null, Timeout.Infinite, Timeout.Infinite);
            _defaultChangeTimer.Change(DefaultChangeDebounceMs, Timeout.Infinite);
        }
    }

    public void OnDeviceStateChanged(string deviceId, DeviceState newState)
    {
        if (newState == DeviceState.Active)
            Post(() => DeviceBecameActive?.Invoke(deviceId));
        else
            Post(() => DeviceBecameInactive?.Invoke(deviceId));

        ScheduleListChange();
    }

    public void OnDeviceAdded(string pwstrDeviceId)
    {
        Post(() => DeviceBecameActive?.Invoke(pwstrDeviceId));
        ScheduleListChange();
    }

    public void OnDeviceRemoved(string deviceId)
    {
        Post(() => DeviceBecameInactive?.Invoke(deviceId));
        ScheduleListChange();
    }

    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
    {
        // Fires constantly (volume, format, ...). Nothing here needs it.
    }

    // ───────────────────────────────── plumbing ─────────────────────────────────

    private void ScheduleListChange()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _listChangeTimer ??= new Timer(FlushListChange, null, Timeout.Infinite, Timeout.Infinite);
            _listChangeTimer.Change(ListChangeDebounceMs, Timeout.Infinite);
        }
    }

    private void FlushDefaultChange(object? _)
    {
        string? render, capture;
        lock (_gate)
        {
            if (_disposed) return;
            render = _pendingRenderDefaultId;
            capture = _pendingCaptureDefaultId;
            _pendingRenderDefaultId = null;
            _pendingCaptureDefaultId = null;
        }

        if (render != null) Post(() => DefaultDeviceChanged?.Invoke(render, false));
        if (capture != null) Post(() => DefaultDeviceChanged?.Invoke(capture, true));
    }

    private void FlushListChange(object? _) => Post(() => DeviceListChanged?.Invoke());

    /// <summary>Hops to the UI thread, tolerating a dispatcher that is already shutting down.</summary>
    private void Post(Action action)
    {
        if (_disposed || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished) return;

        try
        {
            _dispatcher.BeginInvoke(action, DispatcherPriority.Background);
        }
        catch (TaskCanceledException)
        {
            // Dispatcher shut down between the check and the post.
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _defaultChangeTimer?.Dispose();
            _listChangeTimer?.Dispose();
            _defaultChangeTimer = null;
            _listChangeTimer = null;
        }

        try
        {
            if (_registered)
            {
                _enumerator.UnregisterEndpointNotificationCallback(this);
                _registered = false;
            }
        }
        catch { }

        _enumerator.Dispose();
    }
}

using System.Text.Json.Serialization;

namespace BluetoothEditor.Models;

public class AppSettings
{
    public List<string> RotationDeviceIds { get; set; } = new();
    public HotkeyBinding? CycleHotkey { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public List<string> InputRotationDeviceIds { get; set; } = new();
    public HotkeyBinding? InputCycleHotkey { get; set; }
    public List<string> DevicesMovedToAudioTab { get; set; } = new();
    public List<string> DevicesMovedToBluetoothTab { get; set; } = new();

    /// <summary>Display names for hidden/moved devices, so the restore UI can label them. Keyed by device id.</summary>
    public Dictionary<string, string> HiddenDeviceNames { get; set; } = new();

    public bool SuppressAutoConnectWarning { get; set; }

    /// <summary>
    /// PnP instance ID of the Bluetooth radio that should own the stack on a machine with more than
    /// one. Null means "no opinion" and the app leaves radio configuration alone entirely.
    /// </summary>
    public string? PreferredRadioInstanceId { get; set; }

    /// <summary>Stops the startup check from offering to disable a rival radio again.</summary>
    public bool SuppressRadioHardenPrompt { get; set; }
    public Dictionary<string, string> DeviceIconOverrides { get; set; } = new();
    public Dictionary<string, string> DeviceAliases { get; set; } = new();

    // Auto-switch rules — endpoints that should become default the moment they go active
    public List<string> AutoSwitchDeviceIds { get; set; } = new();
    public List<string> AutoSwitchInputDeviceIds { get; set; } = new();

    /// <summary>When an auto-switched device drops out, restore the device that was default before it arrived.</summary>
    public bool RevertOnDisconnect { get; set; } = true;

    // Notification banner settings
    public bool ShowNotificationOnSwitch { get; set; } = true;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public NotificationPosition NotificationPosition { get; set; } = NotificationPosition.TopRight;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public NotificationMonitor NotificationMonitor { get; set; } = NotificationMonitor.Primary;

    public double NotificationDurationSeconds { get; set; } = 3.0;
}

public enum NotificationPosition
{
    TopLeft,
    TopCenter,
    TopRight,
    BottomLeft,
    BottomCenter,
    BottomRight
}

public enum NotificationMonitor
{
    /// <summary>Always the main display.</summary>
    Primary,

    /// <summary>Whichever display the mouse cursor is currently on.</summary>
    Cursor,

    /// <summary>Whichever display holds the foreground window.</summary>
    ActiveWindow
}

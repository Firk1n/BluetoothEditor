namespace BluetoothEditor.Models;

/// <summary>What caused a banner to be raised. Drives the banner's accent colour and caption.</summary>
public enum DeviceNotificationKind
{
    /// <summary>The default endpoint changed — by hotkey, by the UI, or by Windows itself.</summary>
    Switched,

    /// <summary>A Bluetooth device finished connecting.</summary>
    Connected,

    /// <summary>A Bluetooth device dropped off.</summary>
    Disconnected
}

/// <param name="DisplayName">Device name to show, alias-aware.</param>
/// <param name="IconKey">Built-in "Icon.*" resource key, or an absolute path to a custom icon.</param>
/// <param name="IsInput">True for capture endpoints, false for render.</param>
/// <param name="Kind">Why the banner is being shown.</param>
public record DeviceNotification(
    string DisplayName,
    string IconKey,
    bool IsInput,
    DeviceNotificationKind Kind);

using CommunityToolkit.Mvvm.ComponentModel;

namespace BluetoothEditor.Models;

/// <summary>
/// Config Manager problem codes we care about. Windows exposes these as
/// <c>Win32_PnPEntity.ConfigManagerErrorCode</c>.
/// </summary>
public static class RadioProblem
{
    public const int None = 0;

    /// <summary>CM_PROB_DISABLED — switched off in Device Manager. Persists across reboots.</summary>
    public const int Disabled = 22;

    /// <summary>
    /// CM_PROB_FAILED_INSTALL — Windows would not load a driver. On a machine with two Bluetooth
    /// radios this is what the losing radio reports, because the stack only drives one at a time.
    /// </summary>
    public const int FailedInstall = 31;
}

/// <summary>
/// A physical Bluetooth radio — the USB/PCI node itself, not the BTHENUM/BTHLE peripherals
/// paired to it.
/// </summary>
public partial class BluetoothRadioInfo : ObservableObject
{
    public string Name { get; set; } = string.Empty;

    /// <summary>PnP instance ID, e.g. <c>USB\VID_33FA&amp;PID_0010\A&amp;33EE9320&amp;0&amp;4</c>.</summary>
    public string InstanceId { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHealthy))]
    [NotifyPropertyChangedFor(nameof(IsDisabled))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private int _problemCode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private bool _isPreferred;

    /// <summary>True when this radio is the one Windows is actually driving.</summary>
    public bool IsHealthy => ProblemCode == RadioProblem.None;

    public bool IsDisabled => ProblemCode == RadioProblem.Disabled;

    public string StatusText => ProblemCode switch
    {
        RadioProblem.None => IsPreferred ? "Active (preferred)" : "Active",
        RadioProblem.Disabled => "Disabled",
        RadioProblem.FailedInstall => "Driver not loaded (31)",
        var code => $"Problem {code}"
    };
}

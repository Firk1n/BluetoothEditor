using System.Management;
using BluetoothEditor.Models;

namespace BluetoothEditor.Services;

/// <summary>How the current radio layout compares to the user's preference.</summary>
public enum RadioState
{
    /// <summary>No preferred radio has been chosen — the app stays out of the way.</summary>
    NoPreference,

    /// <summary>The preferred radio isn't plugged in. Deliberately not actionable: disabling the
    /// remaining radio while the dongle is absent would leave the machine with no Bluetooth at all.</summary>
    PreferredMissing,

    /// <summary>Preferred radio is driving the stack and every other radio is disabled.</summary>
    Satisfied,

    /// <summary>Preferred radio is present but not the one Windows is driving. Bluetooth is either
    /// broken or running off the wrong adapter.</summary>
    PreferredNotActive,

    /// <summary>Preferred radio works, but a rival radio is still enabled and can win the next boot.</summary>
    NotHardened
}

/// <summary>
/// Enumerates the physical Bluetooth radios. Read-only and unelevated — WMI needs no admin, which
/// is what lets the startup check run silently without a UAC prompt.
/// </summary>
public static class BluetoothRadioService
{
    /// <summary>
    /// Instance IDs cross an elevation boundary as command-line arguments, so they are constrained to
    /// the characters real PnP IDs actually use. The helper re-validates independently — it must not
    /// trust its unelevated caller — and this is the early reject so the UI never prompts for UAC on
    /// input that would be refused anyway.
    /// </summary>
    public static bool IsValidRadioInstanceId(string? instanceId)
    {
        if (string.IsNullOrWhiteSpace(instanceId)) return false;
        if (instanceId.Length > 200) return false;
        if (!IsRadioNode(instanceId)) return false;

        return instanceId.All(c => char.IsAsciiLetterOrDigit(c) || c is '\\' or '&' or '_' or '-' or '.');
    }

    /// <summary>
    /// The radio is the USB/PCI-attached node; BTHENUM and BTHLE nodes are the peripherals hanging
    /// off it and must not be mistaken for adapters.
    /// </summary>
    public static bool IsRadioNode(string? instanceId) =>
        instanceId != null &&
        (instanceId.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) ||
         instanceId.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase));

    public static List<BluetoothRadioInfo> GetRadios(string? preferredInstanceId = null)
    {
        var radios = new List<BluetoothRadioInfo>();

        try
        {
            // Property names in WMI are invariant, unlike the localized labels pnputil prints.
            using var searcher = new ManagementObjectSearcher(
                @"root\CIMV2",
                "SELECT Name, DeviceID, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE PNPClass = 'Bluetooth'");

            foreach (var device in searcher.Get().Cast<ManagementObject>())
            {
                using (device)
                {
                    var instanceId = device["DeviceID"]?.ToString();
                    if (!IsRadioNode(instanceId)) continue;

                    radios.Add(new BluetoothRadioInfo
                    {
                        Name = device["Name"]?.ToString() ?? "Bluetooth Radio",
                        InstanceId = instanceId!,
                        ProblemCode = device["ConfigManagerErrorCode"] is uint code ? (int)code : 0,
                        IsPreferred = string.Equals(instanceId, preferredInstanceId, StringComparison.OrdinalIgnoreCase)
                    });
                }
            }
        }
        catch
        {
            // A failed WMI query means we simply don't offer radio management this session.
        }

        return radios.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// Decides whether the current layout matches the preference. Pure so the startup watchdog's
    /// behaviour is testable without touching real hardware.
    /// </summary>
    public static RadioState Evaluate(IReadOnlyList<BluetoothRadioInfo> radios, string? preferredInstanceId)
    {
        if (string.IsNullOrWhiteSpace(preferredInstanceId))
            return RadioState.NoPreference;

        var preferred = radios.FirstOrDefault(r =>
            string.Equals(r.InstanceId, preferredInstanceId, StringComparison.OrdinalIgnoreCase));

        if (preferred == null)
            return RadioState.PreferredMissing;

        if (!preferred.IsHealthy)
            return RadioState.PreferredNotActive;

        var rivals = radios.Where(r => !ReferenceEquals(r, preferred));
        return rivals.All(r => r.IsDisabled) ? RadioState.Satisfied : RadioState.NotHardened;
    }
}

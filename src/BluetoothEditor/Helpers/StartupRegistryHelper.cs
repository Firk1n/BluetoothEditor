using Microsoft.Win32;

namespace BluetoothEditor.Helpers;

/// <summary>
/// Reads and writes the HKCU Run entry. The registry — not settings.json — is the source of truth here,
/// because the installer can create the entry before the app has ever written a settings file.
/// </summary>
public static class StartupRegistryHelper
{
    private const string KeyName = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "BluetoothEditor";
    public const string MinimizedArgument = "--minimized";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyName);
            return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// True when the entry exists but doesn't pass --minimized — the installer writes it that way,
    /// which makes the window pop up on every login.
    /// </summary>
    public static bool NeedsMinimizedFlag()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyName);
            return key?.GetValue(ValueName) is string value
                && !string.IsNullOrWhiteSpace(value)
                && !value.Contains(MinimizedArgument, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static void SetEnabled(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyName, writable: true);
            if (key == null) return;

            if (enable)
            {
                var exePath = Environment.ProcessPath
                    ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
                if (exePath != null)
                    key.SetValue(ValueName, $"\"{exePath}\" {MinimizedArgument}");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Non-critical — HKCU doesn't need admin but could still fail in edge cases
        }
    }
}

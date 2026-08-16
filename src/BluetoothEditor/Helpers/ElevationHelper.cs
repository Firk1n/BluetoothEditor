using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace BluetoothEditor.Helpers;

public static class ElevationHelper
{
    private const string HelperExeName = "BluetoothEditor.ElevatedHelper.exe";

    public static async Task<bool> SetAutoConnectAsync(string mac, bool enable)
    {
        var helperPath = ResolveHelperPath();
        if (helperPath == null) return false;

        // When disabling, restart BT service so it takes effect immediately
        // When enabling, restart the BT adapter (driver) so the change takes effect without reboot
        var command = enable ? "set-autoconnect-and-restart-adapter" : "set-autoconnect-and-restart";

        var psi = new ProcessStartInfo
        {
            FileName = helperPath,
            Arguments = $"{command} {mac} {(enable ? "1" : "0")}",
            Verb = "runas",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        try
        {
            using var process = Process.Start(psi);
            if (process == null) return false;
            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            // User cancelled UAC prompt
            return false;
        }
    }

    /// <summary>
    /// Finds the elevated helper next to the app (the installed layout), falling back to the sibling
    /// project's build output for dev runs — under whichever configuration actually got built.
    /// </summary>
    private static string? ResolveHelperPath()
    {
        var installed = Path.Combine(AppContext.BaseDirectory, HelperExeName);
        if (File.Exists(installed)) return installed;

        var projectBin = Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..",
            "BluetoothEditor.ElevatedHelper", "bin");

        try
        {
            if (!Directory.Exists(projectBin)) return null;

            // Newest build wins, so it follows whichever configuration/TFM was last compiled.
            return Directory.EnumerateFiles(projectBin, HelperExeName, SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }
}

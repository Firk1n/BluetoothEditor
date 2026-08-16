using System.Diagnostics;
using System.Management;
using System.ServiceProcess;
using Microsoft.Win32;

namespace BluetoothEditor.ElevatedHelper;

internal class Program
{
    static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("Usage:");
            Console.Error.WriteLine("  set-autoconnect <MAC> <0|1>");
            Console.Error.WriteLine("  set-autoconnect-and-restart <MAC> <0|1>");
            Console.Error.WriteLine("  set-autoconnect-and-restart-adapter <MAC> <0|1>");
            Console.Error.WriteLine("  restart-bluetooth");
            Console.Error.WriteLine("  restart-bt-adapter");
            return 1;
        }

        return args[0] switch
        {
            "set-autoconnect" => HandleSetAutoConnect(args),
            "set-autoconnect-and-restart" => HandleSetAutoConnectAndRestart(args),
            "set-autoconnect-and-restart-adapter" => HandleSetAutoConnectAndRestartAdapter(args),
            "restart-bluetooth" => HandleRestartBluetooth(),
            "restart-bt-adapter" => RestartBluetoothAdapter(),
            _ => Error($"Unknown command: {args[0]}")
        };
    }

    static int HandleSetAutoConnect(string[] args)
    {
        if (args.Length < 3)
            return Error("Usage: set-autoconnect <MAC> <0|1>");

        var (mac, value) = ParseMacAndValue(args);
        if (mac == null) return 1;

        return WriteConnectOnStart(mac, value);
    }

    static int HandleSetAutoConnectAndRestart(string[] args)
    {
        if (args.Length < 3)
            return Error("Usage: set-autoconnect-and-restart <MAC> <0|1>");

        var (mac, value) = ParseMacAndValue(args);
        if (mac == null) return 1;

        var result = WriteConnectOnStart(mac, value);
        if (result != 0) return result;

        return RestartBluetoothService();
    }

    static int HandleSetAutoConnectAndRestartAdapter(string[] args)
    {
        if (args.Length < 3)
            return Error("Usage: set-autoconnect-and-restart-adapter <MAC> <0|1>");

        var (mac, value) = ParseMacAndValue(args);
        if (mac == null) return 1;

        var result = WriteConnectOnStart(mac, value);
        if (result != 0) return result;

        return RestartBluetoothAdapter();
    }

    static int HandleRestartBluetooth()
    {
        return RestartBluetoothService();
    }

    static (string? mac, int value) ParseMacAndValue(string[] args)
    {
        var mac = args[1].ToUpperInvariant().Replace(":", "").Replace("-", "");
        if (mac.Length != 12 || !mac.All(c => "0123456789ABCDEF".Contains(c)))
        {
            Console.Error.WriteLine("Invalid MAC address format. Expected 12 hex characters.");
            return (null, 0);
        }

        if (!int.TryParse(args[2], out var value) || (value != 0 && value != 1))
        {
            Console.Error.WriteLine("Value must be 0 or 1.");
            return (null, 0);
        }

        return (mac, value);
    }

    static int WriteConnectOnStart(string mac, int value)
    {
        try
        {
            var keyPath = $@"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices\{mac}";
            using var key = Registry.LocalMachine.OpenSubKey(keyPath, writable: true);
            if (key == null)
            {
                Console.Error.WriteLine($"Registry key not found: HKLM\\{keyPath}");
                return 1;
            }

            key.SetValue("ConnectOnStart", value, RegistryValueKind.DWord);
            Console.WriteLine($"Set ConnectOnStart={value} for device {mac}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to write registry: {ex.Message}");
            return 1;
        }
    }

    static int RestartBluetoothService()
    {
        try
        {
            using var sc = new ServiceController("bthserv");
            if (sc.Status == ServiceControllerStatus.Running)
            {
                Console.WriteLine("Stopping Bluetooth service...");
                sc.Stop();
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
            }

            Console.WriteLine("Starting Bluetooth service...");
            sc.Start();
            sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
            Console.WriteLine("Bluetooth service restarted.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to restart Bluetooth service: {ex.Message}");
            return 1;
        }
    }

    static int RestartBluetoothAdapter()
    {
        var adapters = FindBluetoothRadios();

        if (adapters.Count == 0)
        {
            Console.Error.WriteLine("Could not find a Bluetooth radio to restart.");
            return 1;
        }

        if (adapters.Count > 1)
            Console.WriteLine($"Found {adapters.Count} Bluetooth radios; restarting all of them.");

        var failures = 0;
        foreach (var adapter in adapters)
        {
            Console.WriteLine($"Restarting Bluetooth radio: {adapter.Name} ({adapter.InstanceId})");
            if (RestartDevice(adapter.InstanceId) != 0)
                failures++;
        }

        return failures == adapters.Count ? 1 : 0;
    }

    /// <summary>
    /// Locates the physical Bluetooth radio(s) via WMI.
    /// </summary>
    /// <remarks>
    /// This used to scrape <c>pnputil /enum-devices</c> for "Instance ID:", but that label is localized
    /// and the scrape silently found nothing on a non-English Windows. WMI property names are invariant.
    /// The radio is the USB/PCI-attached node; BTHENUM/BTHLE nodes are the paired peripherals hanging off it.
    /// </remarks>
    static List<(string Name, string InstanceId)> FindBluetoothRadios()
    {
        var radios = new List<(string, string)>();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\CIMV2",
                "SELECT Name, DeviceID FROM Win32_PnPEntity WHERE PNPClass = 'Bluetooth'");

            foreach (var device in searcher.Get().Cast<ManagementObject>())
            {
                using (device)
                {
                    var instanceId = device["DeviceID"]?.ToString();
                    if (string.IsNullOrEmpty(instanceId)) continue;

                    if (!instanceId.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) &&
                        !instanceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase))
                        continue;

                    radios.Add((device["Name"]?.ToString() ?? "Bluetooth Radio", instanceId));
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"WMI query for Bluetooth radios failed: {ex.Message}");
        }

        return radios;
    }

    static int RestartDevice(string instanceId)
    {
        try
        {
            var psi = new ProcessStartInfo("pnputil", $"/restart-device \"{instanceId}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return Error("Failed to start pnputil");

            // Read both pipes concurrently. Draining one to completion before touching the other
            // deadlocks if the process fills the buffer of the one we aren't reading.
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            Task.WaitAll(stdoutTask, stderrTask);
            proc.WaitForExit();

            if (proc.ExitCode != 0)
            {
                Console.Error.WriteLine($"pnputil restart failed (exit {proc.ExitCode}): {stderrTask.Result.Trim()}");
                return 1;
            }

            Console.WriteLine($"Bluetooth radio restarted. {stdoutTask.Result.Trim()}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to restart Bluetooth radio: {ex.Message}");
            return 1;
        }
    }

    static int Error(string msg)
    {
        Console.Error.WriteLine(msg);
        return 1;
    }
}

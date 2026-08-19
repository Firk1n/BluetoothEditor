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
            Console.Error.WriteLine("  set-active-radio <instanceId>");
            Console.Error.WriteLine("  enable-radio <instanceId>");
            Console.Error.WriteLine("  disable-radio <instanceId>");
            return 1;
        }

        return args[0] switch
        {
            "set-autoconnect" => HandleSetAutoConnect(args),
            "set-autoconnect-and-restart" => HandleSetAutoConnectAndRestart(args),
            "set-autoconnect-and-restart-adapter" => HandleSetAutoConnectAndRestartAdapter(args),
            "restart-bluetooth" => HandleRestartBluetooth(),
            "restart-bt-adapter" => RestartBluetoothAdapter(),
            "set-active-radio" => HandleSetActiveRadio(args),
            "enable-radio" => HandleSingleRadioVerb(args, "/enable-device"),
            "disable-radio" => HandleSingleRadioVerb(args, "/disable-device"),
            _ => Error($"Unknown command: {args[0]}")
        };
    }

    /// <summary>
    /// Makes one radio the only enabled one: disables every rival, then enables and restarts the target.
    /// </summary>
    /// <remarks>
    /// The disable is the load-bearing part. It persists across reboots exactly like a Device Manager
    /// disable, so once applied there is no longer a second radio to lose the boot race to — the
    /// caller's startup check becomes a silent no-op rather than a per-boot repair.
    /// </remarks>
    static int HandleSetActiveRadio(string[] args)
    {
        if (args.Length < 2)
            return Error("Usage: set-active-radio <instanceId>");

        var target = args[1];
        if (!IsValidRadioInstanceId(target))
            return Error("Invalid radio instance ID.");

        var radios = FindBluetoothRadios();
        if (radios.Count == 0)
            return Error("No Bluetooth radios found.");

        if (!radios.Any(r => r.InstanceId.Equals(target, StringComparison.OrdinalIgnoreCase)))
            return Error($"Radio not present: {target}");

        // Only rivals this run actually switches off get restored if it goes wrong; one the user
        // disabled themselves earlier should stay disabled.
        var disabledHere = new List<(string Name, string InstanceId, int ProblemCode)>();

        // Disable rivals first. Enabling the target while another radio still holds the stack is
        // what leaves it at problem code 31.
        foreach (var radio in radios)
        {
            if (radio.InstanceId.Equals(target, StringComparison.OrdinalIgnoreCase)) continue;
            if (radio.ProblemCode == RadioProblemDisabled) continue;

            Console.WriteLine($"Disabling rival radio: {radio.Name} ({radio.InstanceId})");
            if (RunPnpUtil("/disable-device", radio.InstanceId) != 0)
            {
                RestoreRadios(disabledHere);
                return Error($"Failed to disable {radio.Name}; no adapter was left switched off.");
            }

            disabledHere.Add(radio);
        }

        // Enable is a no-op if the target was never disabled; restart is what re-runs driver load.
        Console.WriteLine($"Enabling preferred radio: {target}");
        RunPnpUtil("/enable-device", target);
        RunPnpUtil("/restart-device", target);

        if (WaitForRadioHealthy(target))
        {
            Console.WriteLine("Preferred radio is up.");
            return 0;
        }

        // Problem code 31 is sticky: having lost the boot race once, Windows will not retry the
        // driver load until the device re-enumerates. This is the software equivalent of unplugging
        // the dongle and plugging it back in, which is what actually clears it.
        Console.WriteLine("Preferred radio still faulted; forcing a re-enumeration.");
        RunPnpUtil("/remove-device", target);
        RunPnpUtil("/scan-devices", null);

        if (WaitForRadioHealthy(target))
        {
            Console.WriteLine("Preferred radio is up after re-enumeration.");
            return 0;
        }

        // Never leave the machine with every radio switched off.
        Console.Error.WriteLine("Could not bring up the preferred radio; restoring the previous adapter.");
        RestoreRadios(disabledHere);
        return 1;
    }

    const int RadioProblemDisabled = 22;

    static int GetRadioProblemCode(string instanceId)
    {
        var match = FindBluetoothRadios()
            .FirstOrDefault(r => r.InstanceId.Equals(instanceId, StringComparison.OrdinalIgnoreCase));

        return match.InstanceId == null ? -1 : match.ProblemCode;
    }

    /// <summary>
    /// pnputil returns as soon as the request is queued, so the radio is not necessarily up by the
    /// time the command exits. Poll rather than assume.
    /// </summary>
    static bool WaitForRadioHealthy(string instanceId, int timeoutSeconds = 12)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);

        while (DateTime.UtcNow < deadline)
        {
            if (GetRadioProblemCode(instanceId) == 0) return true;
            Thread.Sleep(500);
        }

        return false;
    }

    static void RestoreRadios(List<(string Name, string InstanceId, int ProblemCode)> radios)
    {
        foreach (var radio in radios)
        {
            Console.WriteLine($"Re-enabling {radio.Name} ({radio.InstanceId})");
            RunPnpUtil("/enable-device", radio.InstanceId);
        }
    }

    static int HandleSingleRadioVerb(string[] args, string pnpVerb)
    {
        if (args.Length < 2)
            return Error($"Usage: {(pnpVerb == "/enable-device" ? "enable" : "disable")}-radio <instanceId>");

        if (!IsValidRadioInstanceId(args[1]))
            return Error("Invalid radio instance ID.");

        return RunPnpUtil(pnpVerb, args[1]);
    }

    /// <summary>
    /// This process runs elevated on behalf of an unelevated caller, so an instance ID arriving as an
    /// argument is untrusted input. Constrain it to the shape real PnP radio IDs take.
    /// </summary>
    static bool IsValidRadioInstanceId(string? instanceId)
    {
        if (string.IsNullOrWhiteSpace(instanceId)) return false;
        if (instanceId.Length > 200) return false;

        if (!instanceId.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) &&
            !instanceId.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase))
            return false;

        return instanceId.All(c => char.IsAsciiLetterOrDigit(c) || c is '\\' or '&' or '_' or '-' or '.');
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

        // Only one radio ever drives the stack, so restarting every radio needlessly cycles adapters
        // that are disabled or already faulted — and on a two-radio machine that can hand the stack
        // to the wrong one. Target the healthy radio; fall back to all only if none is healthy.
        var targets = adapters.Where(a => a.ProblemCode == 0).ToList();
        if (targets.Count == 0)
        {
            Console.WriteLine("No healthy Bluetooth radio; attempting a restart of all of them.");
            targets = adapters;
        }

        var failures = 0;
        foreach (var adapter in targets)
        {
            Console.WriteLine($"Restarting Bluetooth radio: {adapter.Name} ({adapter.InstanceId})");
            if (RunPnpUtil("/restart-device", adapter.InstanceId) != 0)
                failures++;
        }

        return failures == targets.Count ? 1 : 0;
    }

    /// <summary>
    /// Locates the physical Bluetooth radio(s) via WMI.
    /// </summary>
    /// <remarks>
    /// This used to scrape <c>pnputil /enum-devices</c> for "Instance ID:", but that label is localized
    /// and the scrape silently found nothing on a non-English Windows. WMI property names are invariant.
    /// The radio is the USB/PCI-attached node; BTHENUM/BTHLE nodes are the paired peripherals hanging off it.
    /// </remarks>
    static List<(string Name, string InstanceId, int ProblemCode)> FindBluetoothRadios()
    {
        var radios = new List<(string, string, int)>();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\CIMV2",
                "SELECT Name, DeviceID, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE PNPClass = 'Bluetooth'");

            foreach (var device in searcher.Get().Cast<ManagementObject>())
            {
                using (device)
                {
                    var instanceId = device["DeviceID"]?.ToString();
                    if (string.IsNullOrEmpty(instanceId)) continue;

                    if (!instanceId.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) &&
                        !instanceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var problemCode = device["ConfigManagerErrorCode"] is uint code ? (int)code : 0;
                    radios.Add((device["Name"]?.ToString() ?? "Bluetooth Radio", instanceId, problemCode));
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"WMI query for Bluetooth radios failed: {ex.Message}");
        }

        return radios;
    }

    /// <summary><paramref name="instanceId"/> is null for verbs that take no device, such as /scan-devices.</summary>
    static int RunPnpUtil(string verb, string? instanceId)
    {
        try
        {
            var arguments = string.IsNullOrEmpty(instanceId) ? verb : $"{verb} \"{instanceId}\"";

            var psi = new ProcessStartInfo("pnputil", arguments)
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
                Console.Error.WriteLine($"pnputil {verb} failed (exit {proc.ExitCode}): {stderrTask.Result.Trim()}");
                return 1;
            }

            Console.WriteLine($"pnputil {verb} succeeded. {stdoutTask.Result.Trim()}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to run pnputil {verb}: {ex.Message}");
            return 1;
        }
    }

    static int Error(string msg)
    {
        Console.Error.WriteLine(msg);
        return 1;
    }
}

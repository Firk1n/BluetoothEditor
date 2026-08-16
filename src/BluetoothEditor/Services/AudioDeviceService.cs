using System.Runtime.InteropServices;
using BluetoothEditor.Interop;
using BluetoothEditor.Models;
using NAudio.CoreAudioApi;

namespace BluetoothEditor.Services;

public class AudioDeviceService
{
    // PKEY_Device_ContainerId — shared between BT device and its audio endpoint
    private static readonly PropertyKey ContainerIdKey = new(
        new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);

    public List<AudioDeviceInfo> GetAllOutputDevices() => GetAllDevices(DataFlow.Render);

    public List<AudioDeviceInfo> GetAllInputDevices() => GetAllDevices(DataFlow.Capture);

    /// <remarks>
    /// The enumerator is created per call rather than cached in a field. It is an STA COM object, and
    /// these methods run on the thread pool — a cached one built on the UI thread would marshal every
    /// call back to the UI thread, which both stalls the UI and defeats the point of the background work.
    /// </remarks>
    private static List<AudioDeviceInfo> GetAllDevices(DataFlow dataFlow)
    {
        var devices = new List<AudioDeviceInfo>();

        using var enumerator = new MMDeviceEnumerator();

        string? defaultId = null;
        try
        {
            defaultId = enumerator.GetDefaultAudioEndpoint(dataFlow, Role.Multimedia).ID;
        }
        catch { }

        var states = DeviceState.Active | DeviceState.Disabled | DeviceState.Unplugged;
        foreach (var device in enumerator.EnumerateAudioEndPoints(dataFlow, states))
        {
            // One endpoint in a bad state must not take the whole list down with it.
            try
            {
                Guid? containerId = null;
                try
                {
                    if (device.Properties.Contains(ContainerIdKey))
                        containerId = device.Properties[ContainerIdKey].Value as Guid?;
                }
                catch { }

                devices.Add(new AudioDeviceInfo
                {
                    Id = device.ID,
                    Name = device.DeviceFriendlyName,
                    FriendlyName = device.FriendlyName,
                    IsActive = device.State == DeviceState.Active,
                    IsDefault = device.ID == defaultId,
                    ContainerId = containerId
                });
            }
            catch { }
        }

        return devices;
    }

    public string? GetDefaultDeviceId() => GetDefaultId(DataFlow.Render);

    public string? GetDefaultInputDeviceId() => GetDefaultId(DataFlow.Capture);

    private static string? GetDefaultId(DataFlow dataFlow)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            return enumerator.GetDefaultAudioEndpoint(dataFlow, Role.Multimedia).ID;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Returns true when the endpoint exists and is currently Active (plugged in / connected).</summary>
    public static bool IsDeviceActive(string deviceId)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var device = enumerator.GetDevice(deviceId);
            return device.State == DeviceState.Active;
        }
        catch
        {
            return false;
        }
    }

    public void SetDefaultDevice(string deviceId)
    {
        var policyConfig = (IPolicyConfig)new CPolicyConfigClient();
        try
        {
            policyConfig.SetDefaultEndpoint(deviceId, ERole.eConsole);
            policyConfig.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            policyConfig.SetDefaultEndpoint(deviceId, ERole.eCommunications);
        }
        finally
        {
            Marshal.ReleaseComObject(policyConfig);
        }
    }

    /// <summary>
    /// Picks the endpoint that follows <paramref name="currentDefaultId"/> in the rotation, skipping
    /// anything not currently active. Pure and side-effect free so the wrap-around behaviour is testable.
    /// </summary>
    /// <returns>The next device id, or null when nothing in the rotation is available.</returns>
    public static string? PickNextDeviceId(
        IEnumerable<string> rotationIds,
        IReadOnlyCollection<string> activeDeviceIds,
        string? currentDefaultId)
    {
        var candidates = rotationIds.Where(activeDeviceIds.Contains).ToList();
        if (candidates.Count == 0) return null;

        // IndexOf returns -1 when the current default isn't in the rotation, which lands us on index 0.
        var currentPos = candidates.IndexOf(currentDefaultId ?? "");
        return candidates[(currentPos + 1) % candidates.Count];
    }

    public string? CycleNext(List<string> rotationIds) => Cycle(rotationIds, isInput: false);

    public string? CycleNextInput(List<string> rotationIds) => Cycle(rotationIds, isInput: true);

    private string? Cycle(List<string> rotationIds, bool isInput)
    {
        if (rotationIds.Count == 0) return null;

        var allDevices = isInput ? GetAllInputDevices() : GetAllOutputDevices();

        // Only Active endpoints are switchable — a disconnected headset would silently eat the audio.
        var activeIds = allDevices.Where(d => d.IsActive).Select(d => d.Id).ToHashSet();

        var currentDefault = isInput ? GetDefaultInputDeviceId() : GetDefaultDeviceId();
        var nextId = PickNextDeviceId(rotationIds, activeIds, currentDefault);
        if (nextId == null) return null;

        SetDefaultDevice(nextId);

        var device = allDevices.FirstOrDefault(d => d.Id == nextId);
        return device?.FriendlyName ?? nextId;
    }
}

using BluetoothEditor.Models;
using BluetoothEditor.ViewModels;

namespace BluetoothEditor.Tests;

/// <summary>Covers <see cref="MainViewModel.SortRotationFirst"/>.</summary>
public class DeviceSortingTests
{
    private static AudioDeviceInfo Device(string id) => new() { Id = id, FriendlyName = id };

    private static string[] Order(IEnumerable<AudioDeviceInfo> devices) =>
        devices.Select(d => d.Id).ToArray();

    [Fact]
    public void MovesRotationDevicesToTheTop()
    {
        var devices = new[] { Device("a"), Device("b"), Device("c"), Device("d") };
        var rotation = new List<string> { "c" };

        var sorted = MainViewModel.SortRotationFirst(devices, rotation);

        Assert.Equal(new[] { "c", "a", "b", "d" }, Order(sorted));
    }

    [Fact]
    public void KeepsTheOriginalOrderWithinEachGroup()
    {
        // Stability matters: the non-rotation devices must stay in Windows' enumeration order.
        var devices = new[] { Device("a"), Device("b"), Device("c"), Device("d"), Device("e") };
        var rotation = new List<string> { "d", "b" };

        var sorted = MainViewModel.SortRotationFirst(devices, rotation);

        Assert.Equal(new[] { "b", "d", "a", "c", "e" }, Order(sorted));
    }

    [Fact]
    public void LeavesTheListAloneWhenNothingIsInRotation()
    {
        var devices = new[] { Device("a"), Device("b"), Device("c") };

        var sorted = MainViewModel.SortRotationFirst(devices, new List<string>());

        Assert.Equal(new[] { "a", "b", "c" }, Order(sorted));
    }

    [Fact]
    public void LeavesTheListAloneWhenEverythingIsInRotation()
    {
        var devices = new[] { Device("a"), Device("b"), Device("c") };
        var rotation = new List<string> { "c", "b", "a" };

        var sorted = MainViewModel.SortRotationFirst(devices, rotation);

        Assert.Equal(new[] { "a", "b", "c" }, Order(sorted));
    }

    [Fact]
    public void IgnoresRotationEntriesForDevicesThatAreNotPresent()
    {
        var devices = new[] { Device("a"), Device("b") };
        var rotation = new List<string> { "long-gone-device", "b" };

        var sorted = MainViewModel.SortRotationFirst(devices, rotation);

        Assert.Equal(new[] { "b", "a" }, Order(sorted));
    }

    [Fact]
    public void HandlesAnEmptyDeviceList()
    {
        var sorted = MainViewModel.SortRotationFirst(
            Array.Empty<AudioDeviceInfo>(), new List<string> { "a" });

        Assert.Empty(sorted);
    }
}

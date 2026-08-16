using System.Windows.Input;
using BluetoothEditor.Models;
using BluetoothEditor.ViewModels;

namespace BluetoothEditor.Tests;

public class DeviceModelTests
{
    [Fact]
    public void DisplayNameFallsBackToTheWindowsName()
    {
        var device = new AudioDeviceInfo { FriendlyName = "WH-1000XM4 Stereo" };

        Assert.Equal("WH-1000XM4 Stereo", device.DisplayName);
    }

    [Fact]
    public void DisplayNamePrefersTheAlias()
    {
        var device = new AudioDeviceInfo { FriendlyName = "WH-1000XM4 Stereo", Alias = "Headphones" };

        Assert.Equal("Headphones", device.DisplayName);
    }

    [Fact]
    public void ClearingTheAliasRestoresTheWindowsName()
    {
        var device = new AudioDeviceInfo { FriendlyName = "WH-1000XM4 Stereo", Alias = "Headphones" };

        device.Alias = "";

        Assert.Equal("WH-1000XM4 Stereo", device.DisplayName);
    }

    [Fact]
    public void ChangingTheAliasRaisesDisplayNameChange()
    {
        var device = new AudioDeviceInfo { FriendlyName = "Speakers" };
        var raised = new List<string?>();
        device.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        device.Alias = "Desk Speakers";

        Assert.Contains(nameof(AudioDeviceInfo.DisplayName), raised);
    }

    [Theory]
    [InlineData("Headset", "Jabra Evolve2 Hands-Free AG Audio", BluetoothAudioProfile.HandsFree)]
    [InlineData("Headphones", "WH-1000XM4 Hands-Free AG Audio", BluetoothAudioProfile.HandsFree)]
    [InlineData("Headphones", "WH-1000XM4 Stereo", BluetoothAudioProfile.Stereo)]
    [InlineData("Headphones", "Some Speaker", BluetoothAudioProfile.Stereo)]
    public void DetectsBluetoothProfile(string name, string friendlyName, BluetoothAudioProfile expected)
    {
        Assert.Equal(expected, AudioDeviceInfo.DetectProfile(name, friendlyName));
    }

    [Fact]
    public void ProfileLabelIsEmptyForNonBluetoothEndpoints()
    {
        var device = new AudioDeviceInfo { Profile = BluetoothAudioProfile.None };

        Assert.Equal("", device.ProfileLabel);
        Assert.False(device.HasProfile);
    }

    [Theory]
    [InlineData(0x0002u, 0x41u, "Ctrl + A")]
    [InlineData(0x0003u, 0x41u, "Ctrl + Alt + A")]
    [InlineData(0x0006u, 0x70u, "Ctrl + Shift + F1")]
    [InlineData(0x0008u, 0x20u, "Win + Space")]
    public void FormatsHotkeyBindings(uint modifiers, uint virtualKey, string expected)
    {
        var binding = new HotkeyBinding { Modifiers = modifiers, VirtualKey = virtualKey };

        Assert.Equal(expected, binding.DisplayString);
    }

    [Theory]
    [InlineData(ModifierKeys.Control, 0x0002u)]
    [InlineData(ModifierKeys.Alt, 0x0001u)]
    [InlineData(ModifierKeys.Shift, 0x0004u)]
    [InlineData(ModifierKeys.Windows, 0x0008u)]
    [InlineData(ModifierKeys.Control | ModifierKeys.Shift, 0x0006u)]
    [InlineData(ModifierKeys.None, 0u)]
    public void MapsWpfModifiersToRegisterHotKeyFlags(ModifierKeys modifiers, uint expected)
    {
        Assert.Equal(expected, MainViewModel.ToHotkeyModifiers(modifiers));
    }
}

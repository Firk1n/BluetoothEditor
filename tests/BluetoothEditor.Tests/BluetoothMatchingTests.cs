using BluetoothEditor.Models;
using BluetoothEditor.ViewModels;

namespace BluetoothEditor.Tests;

/// <summary>
/// Covers <see cref="MainViewModel.FindMatchingBtDevice"/>. A wrong match here sends the wrong MAC to
/// an elevated registry write, so the false-positive cases matter more than the happy path.
/// </summary>
public class BluetoothMatchingTests
{
    private static readonly Guid HeadsetContainer = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SpeakerContainer = new("22222222-2222-2222-2222-222222222222");

    private static BluetoothDeviceInfo Bt(string name, string mac, Guid? container = null) =>
        new() { Name = name, MacAddress = mac, ContainerId = container };

    private static AudioDeviceInfo Endpoint(string name, string friendlyName, Guid? container = null) =>
        new() { Name = name, FriendlyName = friendlyName, ContainerId = container };

    [Fact]
    public void MatchesOnContainerId()
    {
        var endpoint = Endpoint("Headphones", "WH-1000XM4 Stereo", HeadsetContainer);
        var devices = new List<BluetoothDeviceInfo>
        {
            Bt("Some Speaker", "AABBCCDDEEFF", SpeakerContainer),
            Bt("WH-1000XM4", "112233445566", HeadsetContainer)
        };

        var match = MainViewModel.FindMatchingBtDevice(endpoint, devices);

        Assert.NotNull(match);
        Assert.Equal("112233445566", match.MacAddress);
    }

    [Fact]
    public void ReturnsNullWhenContainerIdsAreKnownButNoneMatch()
    {
        // A wired endpoint carries a container id too. Since the paired devices all report theirs,
        // a non-match is conclusive and must not fall through to name guessing.
        var endpoint = Endpoint("Headphones", "Headphones (Realtek Audio)", SpeakerContainer);
        var devices = new List<BluetoothDeviceInfo>
        {
            Bt("Headphones Pro", "112233445566", HeadsetContainer)
        };

        Assert.Null(MainViewModel.FindMatchingBtDevice(endpoint, devices));
    }

    [Fact]
    public void FallsBackToNameWhenNoContainerIdsAreAvailable()
    {
        var endpoint = Endpoint("Headphones", "WH-1000XM4 Stereo");
        var devices = new List<BluetoothDeviceInfo> { Bt("WH-1000XM4", "112233445566") };

        var match = MainViewModel.FindMatchingBtDevice(endpoint, devices);

        Assert.NotNull(match);
        Assert.Equal("112233445566", match.MacAddress);
    }

    [Fact]
    public void DoesNotMatchWhenOnlyTheDeviceNameContainsTheEndpointName()
    {
        // The old reverse-direction check let a generic endpoint called "Headphones" claim any device
        // whose name happened to contain that word.
        var endpoint = Endpoint("Headphones", "Headphones");
        var devices = new List<BluetoothDeviceInfo> { Bt("Ofek's Headphones XM5", "112233445566") };

        Assert.Null(MainViewModel.FindMatchingBtDevice(endpoint, devices));
    }

    [Fact]
    public void IgnoresVeryShortDeviceNames()
    {
        // A two-character device name is a substring of almost anything.
        var endpoint = Endpoint("Speakers", "Speakers (High Definition Audio)");
        var devices = new List<BluetoothDeviceInfo> { Bt("SP", "112233445566") };

        Assert.Null(MainViewModel.FindMatchingBtDevice(endpoint, devices));
    }

    [Fact]
    public void MatchesNameCaseInsensitively()
    {
        var endpoint = Endpoint("Headset", "jabra evolve2 Hands-Free AG Audio");
        var devices = new List<BluetoothDeviceInfo> { Bt("Jabra Evolve2", "112233445566") };

        Assert.NotNull(MainViewModel.FindMatchingBtDevice(endpoint, devices));
    }

    [Fact]
    public void ReturnsNullForAnEmptyDeviceList()
    {
        var endpoint = Endpoint("Headphones", "WH-1000XM4 Stereo", HeadsetContainer);

        Assert.Null(MainViewModel.FindMatchingBtDevice(endpoint, new List<BluetoothDeviceInfo>()));
    }
}

using BluetoothEditor.Services;

namespace BluetoothEditor.Tests;

/// <summary>
/// Covers <see cref="AudioDeviceService.PickNextDeviceId"/> — the wrap-around and, more importantly,
/// the rule that disconnected endpoints are skipped rather than silently switched to.
/// </summary>
public class RotationCycleTests
{
    private static readonly string[] Rotation = { "speakers", "headset", "monitor" };

    [Fact]
    public void AdvancesToTheNextDeviceInRotationOrder()
    {
        var next = AudioDeviceService.PickNextDeviceId(
            Rotation,
            new HashSet<string>(Rotation),
            currentDefaultId: "speakers");

        Assert.Equal("headset", next);
    }

    [Fact]
    public void WrapsAroundFromTheLastDevice()
    {
        var next = AudioDeviceService.PickNextDeviceId(
            Rotation,
            new HashSet<string>(Rotation),
            currentDefaultId: "monitor");

        Assert.Equal("speakers", next);
    }

    [Fact]
    public void SkipsDevicesThatAreNotActive()
    {
        // The headset is in the rotation but disconnected — cycling must jump straight past it.
        var next = AudioDeviceService.PickNextDeviceId(
            Rotation,
            new HashSet<string> { "speakers", "monitor" },
            currentDefaultId: "speakers");

        Assert.Equal("monitor", next);
    }

    [Fact]
    public void ReturnsNullWhenNothingInRotationIsActive()
    {
        var next = AudioDeviceService.PickNextDeviceId(
            Rotation,
            new HashSet<string> { "some-other-device" },
            currentDefaultId: "some-other-device");

        Assert.Null(next);
    }

    [Fact]
    public void ReturnsNullForAnEmptyRotation()
    {
        var next = AudioDeviceService.PickNextDeviceId(
            Array.Empty<string>(),
            new HashSet<string> { "speakers" },
            currentDefaultId: "speakers");

        Assert.Null(next);
    }

    [Fact]
    public void StartsAtTheFirstCandidateWhenTheDefaultIsOutsideTheRotation()
    {
        var next = AudioDeviceService.PickNextDeviceId(
            Rotation,
            new HashSet<string>(Rotation),
            currentDefaultId: "something-unrelated");

        Assert.Equal("speakers", next);
    }

    [Fact]
    public void HandlesANullDefault()
    {
        var next = AudioDeviceService.PickNextDeviceId(
            Rotation,
            new HashSet<string>(Rotation),
            currentDefaultId: null);

        Assert.Equal("speakers", next);
    }

    [Fact]
    public void StaysOnTheOnlyActiveDevice()
    {
        var next = AudioDeviceService.PickNextDeviceId(
            Rotation,
            new HashSet<string> { "headset" },
            currentDefaultId: "headset");

        Assert.Equal("headset", next);
    }
}

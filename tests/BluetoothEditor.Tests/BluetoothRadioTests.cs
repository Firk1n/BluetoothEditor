using BluetoothEditor.Models;
using BluetoothEditor.Services;

namespace BluetoothEditor.Tests;

public class BluetoothRadioTests
{
    private const string Dongle = @"USB\VID_33FA&PID_0010\A&33EE9320&0&4";
    private const string Onboard = @"USB\VID_0BDA&PID_8922\00E04C885A01";

    private static BluetoothRadioInfo Radio(string id, int problem = RadioProblem.None) =>
        new() { Name = id, InstanceId = id, ProblemCode = problem };

    [Theory]
    [InlineData(@"USB\VID_33FA&PID_0010\A&33EE9320&0&4", true)]
    [InlineData(@"PCI\VEN_8086&DEV_A0F0\3&11583659&0&A3", true)]
    [InlineData(@"usb\vid_33fa&pid_0010\x", true)]
    [InlineData(@"BTHENUM\DEV_FCA89A5B34F7\C&37A850E5&0&BLUETOOTHDEVICE_FCA89A5B34F7", false)]
    [InlineData(@"BTHLE\DEV_94DB56187E4F\C&A2008E9&0&94DB56187E4F", false)]
    [InlineData(@"BTH\MS_BTHBRB\B&6C45E63&2&1", false)]
    [InlineData(null, false)]
    public void IsRadioNode_acceptsOnlyPhysicalAdapters(string? instanceId, bool expected) =>
        Assert.Equal(expected, BluetoothRadioService.IsRadioNode(instanceId));

    [Theory]
    [InlineData(@"USB\VID_33FA&PID_0010\A&33EE9320&0&4", true)]
    [InlineData(@"PCI\VEN_8086&DEV_A0F0\3&11583659&0&A3", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(@"BTHENUM\DEV_FCA89A5B34F7", false)]
    // The ID is passed as a command-line argument to an elevated process, so anything that could
    // break out of the quoted argument has to be rejected before it gets there.
    [InlineData(@"USB\VID_0001 & calc.exe", false)]
    [InlineData(@"USB\VID_0001""", false)]
    [InlineData(@"USB\VID_0001|whoami", false)]
    [InlineData(@"USB\VID_0001;shutdown", false)]
    [InlineData(@"USB\VID_0001^&echo", false)]
    [InlineData(@"USB\VID_0001%PATH%", false)]
    public void IsValidRadioInstanceId_rejectsAnythingUnlikeARealId(string? instanceId, bool expected) =>
        Assert.Equal(expected, BluetoothRadioService.IsValidRadioInstanceId(instanceId));

    [Fact]
    public void IsValidRadioInstanceId_rejectsOverlongInput() =>
        Assert.False(BluetoothRadioService.IsValidRadioInstanceId(@"USB\" + new string('A', 500)));

    [Fact]
    public void Evaluate_withNoPreference_staysOutOfTheWay()
    {
        var radios = new[] { Radio(Dongle), Radio(Onboard, RadioProblem.FailedInstall) };

        Assert.Equal(RadioState.NoPreference, BluetoothRadioService.Evaluate(radios, null));
        Assert.Equal(RadioState.NoPreference, BluetoothRadioService.Evaluate(radios, ""));
    }

    [Fact]
    public void Evaluate_whenPreferredRadioIsUnplugged_reportsMissingRatherThanNeedingAFix()
    {
        // The dongle is out. Disabling the onboard radio here would leave the machine with no
        // Bluetooth at all, so this state must never be actionable.
        var radios = new[] { Radio(Onboard) };

        Assert.Equal(RadioState.PreferredMissing, BluetoothRadioService.Evaluate(radios, Dongle));
    }

    [Fact]
    public void Evaluate_whenPreferredIsActiveAndRivalDisabled_isSatisfied()
    {
        var radios = new[] { Radio(Dongle), Radio(Onboard, RadioProblem.Disabled) };

        Assert.Equal(RadioState.Satisfied, BluetoothRadioService.Evaluate(radios, Dongle));
    }

    [Fact]
    public void Evaluate_withSinglePreferredRadio_isSatisfied() =>
        Assert.Equal(RadioState.Satisfied, BluetoothRadioService.Evaluate(new[] { Radio(Dongle) }, Dongle));

    [Fact]
    public void Evaluate_whenPreferredLostTheBootRace_needsFixing()
    {
        // The exact state observed on the real machine: onboard radio won, dongle stuck at 31.
        var radios = new[] { Radio(Dongle, RadioProblem.FailedInstall), Radio(Onboard) };

        Assert.Equal(RadioState.PreferredNotActive, BluetoothRadioService.Evaluate(radios, Dongle));
    }

    [Fact]
    public void Evaluate_whenPreferredWorksButRivalStillEnabled_isNotHardened()
    {
        // Works today, but nothing stops the rival from winning the next boot.
        var radios = new[] { Radio(Dongle), Radio(Onboard, RadioProblem.FailedInstall) };

        Assert.Equal(RadioState.NotHardened, BluetoothRadioService.Evaluate(radios, Dongle));
    }

    [Fact]
    public void Evaluate_matchesInstanceIdCaseInsensitively()
    {
        var radios = new[] { Radio(Dongle) };

        Assert.Equal(RadioState.Satisfied, BluetoothRadioService.Evaluate(radios, Dongle.ToLowerInvariant()));
    }

    [Theory]
    [InlineData(RadioProblem.None, "Active")]
    [InlineData(RadioProblem.Disabled, "Disabled")]
    [InlineData(RadioProblem.FailedInstall, "Driver not loaded (31)")]
    [InlineData(43, "Problem 43")]
    public void StatusText_describesTheProblemCode(int problemCode, string expected) =>
        Assert.Equal(expected, Radio(Dongle, problemCode).StatusText);

    [Fact]
    public void StatusText_marksThePreferredRadio()
    {
        var radio = Radio(Dongle);
        radio.IsPreferred = true;

        Assert.Equal("Active (preferred)", radio.StatusText);
    }
}

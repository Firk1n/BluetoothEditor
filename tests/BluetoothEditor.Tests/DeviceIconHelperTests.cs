using BluetoothEditor.Helpers;

namespace BluetoothEditor.Tests;

public class DeviceIconHelperTests
{
    [Theory]
    [InlineData("Headphones", "WH-1000XM4 Stereo", "Icon.Headphones")]
    [InlineData("Headset", "Jabra Evolve2 Hands-Free", "Icon.Headset")]
    [InlineData("Speakers", "Realtek High Definition Audio", "Icon.SpeakerHifi")]
    [InlineData("Digital Output", "USB DAC", "Icon.Usb")]
    [InlineData("Speakers", "Built-in Laptop Audio", "Icon.SpeakerHifi")]
    [InlineData("Digital Output", "DELL U2720Q (HDMI)", "Icon.Broadcast")]
    [InlineData("Something", "Completely Unknown", "Icon.SpeakerHifi")]
    public void GuessesOutputIcons(string name, string friendlyName, string expected)
    {
        Assert.Equal(expected, DeviceIconHelper.GuessIcon(name, friendlyName, isInput: false));
    }

    [Theory]
    [InlineData("Microphone", "Blue Yeti", "Icon.Microphone")]
    [InlineData("Camera", "Logitech Webcam C920", "Icon.Webcam")]
    [InlineData("Headset", "Jabra Evolve2 Hands-Free", "Icon.Headset")]
    [InlineData("Line In", "Whatever", "Icon.Microphone")]
    public void GuessesInputIcons(string name, string friendlyName, string expected)
    {
        Assert.Equal(expected, DeviceIconHelper.GuessIcon(name, friendlyName, isInput: true));
    }

    [Fact]
    public void HeadphoneWinsOverSpeakerWhenBothWordsAppear()
    {
        // "Realtek" maps to the speaker icon, but an explicit "headphone" is the stronger signal.
        Assert.Equal("Icon.Headphones",
            DeviceIconHelper.GuessIcon("Headphones", "Realtek Audio Headphone Jack", isInput: false));
    }

    [Theory]
    [InlineData("Icon.SpeakerHifi", false)]
    [InlineData("Icon.Headphones", false)]
    [InlineData(@"C:\Users\Someone\AppData\Roaming\BluetoothEditor\Icons\custom.png", true)]
    [InlineData("", false)]
    public void DistinguishesCustomIconsFromBuiltInKeys(string key, bool expected)
    {
        Assert.Equal(expected, DeviceIconHelper.IsCustomIcon(key));
    }

    [Fact]
    public void ResolvingABuiltInKeyReturnsNull()
    {
        Assert.Null(DeviceIconHelper.ResolveCustomIconPath("Icon.Headphones"));
    }

    [Fact]
    public void ResolvingAMissingCustomIconReturnsNull()
    {
        Assert.Null(DeviceIconHelper.ResolveCustomIconPath(@"C:\definitely\not\here\nope.png"));
    }

    [Theory]
    [InlineData("Icon.SpeakerHifi", "Speaker Hifi")]
    [InlineData("Icon.GameController", "Game Controller")]
    [InlineData("Icon.Cat", "Cat")]
    public void FormatsDisplayNames(string key, string expected)
    {
        Assert.Equal(expected, DeviceIconHelper.GetDisplayName(key));
    }

    [Fact]
    public void CustomIconsFolderLivesUnderAppData()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        Assert.StartsWith(appData, DeviceIconHelper.IconsFolder, StringComparison.OrdinalIgnoreCase);
    }
}

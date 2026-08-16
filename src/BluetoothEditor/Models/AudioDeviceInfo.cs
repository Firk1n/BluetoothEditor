using CommunityToolkit.Mvvm.ComponentModel;

namespace BluetoothEditor.Models;

/// <summary>Which Bluetooth audio profile an endpoint belongs to. Headsets expose one endpoint per profile.</summary>
public enum BluetoothAudioProfile
{
    None,

    /// <summary>A2DP — stereo playback, no microphone.</summary>
    Stereo,

    /// <summary>HFP/HSP — mono playback plus microphone.</summary>
    HandsFree
}

public partial class AudioDeviceInfo : ObservableObject
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string FriendlyName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public string? MacAddress { get; set; }
    public Guid? ContainerId { get; set; }

    [ObservableProperty]
    private bool _isBluetooth;

    [ObservableProperty]
    private BluetoothAudioProfile _profile;

    [ObservableProperty]
    private bool _isInRotation;

    [ObservableProperty]
    private bool _isDefault;

    [ObservableProperty]
    private bool _autoConnectEnabled;

    [ObservableProperty]
    private bool _autoSwitchEnabled;

    [ObservableProperty]
    private string _iconKey = "Icon.SpeakerHifi";

    [ObservableProperty]
    private string _alias = "";

    public string DisplayName => string.IsNullOrEmpty(Alias) ? FriendlyName : Alias;

    /// <summary>Short badge text for the Bluetooth profile, or empty when it isn't a Bluetooth endpoint.</summary>
    public string ProfileLabel => Profile switch
    {
        BluetoothAudioProfile.Stereo => "Stereo",
        BluetoothAudioProfile.HandsFree => "Hands-Free",
        _ => ""
    };

    public bool HasProfile => Profile != BluetoothAudioProfile.None;

    partial void OnAliasChanged(string value)
    {
        OnPropertyChanged(nameof(DisplayName));
    }

    partial void OnProfileChanged(BluetoothAudioProfile value)
    {
        OnPropertyChanged(nameof(ProfileLabel));
        OnPropertyChanged(nameof(HasProfile));
    }

    /// <summary>
    /// Classifies a Bluetooth endpoint by profile from its endpoint names. Windows labels the HFP
    /// endpoint "Hands-Free AG Audio" / "Headset" and the A2DP one "Stereo".
    /// </summary>
    public static BluetoothAudioProfile DetectProfile(string name, string friendlyName)
    {
        var haystack = (name + " " + friendlyName).ToLowerInvariant();
        if (haystack.Contains("hands-free") || haystack.Contains("handsfree") || haystack.Contains("headset"))
            return BluetoothAudioProfile.HandsFree;
        return BluetoothAudioProfile.Stereo;
    }
}

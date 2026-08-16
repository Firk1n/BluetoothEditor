using CommunityToolkit.Mvvm.ComponentModel;

namespace BluetoothEditor.Models;

public partial class BluetoothDeviceInfo : ObservableObject
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string MacAddress { get; set; } = string.Empty;
    public bool IsPaired { get; set; }
    public Guid? ContainerId { get; set; }

    [ObservableProperty]
    private bool _isConnected;

    [ObservableProperty]
    private bool _autoConnectEnabled;
}

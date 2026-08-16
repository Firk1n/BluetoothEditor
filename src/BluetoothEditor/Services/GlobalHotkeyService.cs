using System.Windows;
using System.Windows.Interop;
using BluetoothEditor.Interop;
using BluetoothEditor.Models;

namespace BluetoothEditor.Services;

public class GlobalHotkeyService : IDisposable
{
    private const int HOTKEY_ID_OUTPUT = 9000;
    private const int HOTKEY_ID_INPUT = 9001;
    private IntPtr _windowHandle;
    private HwndSource? _source;
    private bool _isOutputRegistered;
    private bool _isInputRegistered;

    public event Action? HotkeyPressed;
    public event Action? InputHotkeyPressed;

    public void Initialize(Window window)
    {
        var helper = new WindowInteropHelper(window);
        _windowHandle = helper.Handle;
        _source = HwndSource.FromHwnd(_windowHandle);
        _source?.AddHook(WndProc);
    }

    public bool Register(HotkeyBinding binding)
    {
        Unregister();

        var success = HotkeyInterop.RegisterHotKey(
            _windowHandle,
            HOTKEY_ID_OUTPUT,
            binding.Modifiers | HotkeyInterop.MOD_NOREPEAT,
            binding.VirtualKey);

        _isOutputRegistered = success;
        return success;
    }

    public void Unregister()
    {
        if (_isOutputRegistered)
        {
            HotkeyInterop.UnregisterHotKey(_windowHandle, HOTKEY_ID_OUTPUT);
            _isOutputRegistered = false;
        }
    }

    public bool RegisterInput(HotkeyBinding binding)
    {
        UnregisterInput();

        var success = HotkeyInterop.RegisterHotKey(
            _windowHandle,
            HOTKEY_ID_INPUT,
            binding.Modifiers | HotkeyInterop.MOD_NOREPEAT,
            binding.VirtualKey);

        _isInputRegistered = success;
        return success;
    }

    public void UnregisterInput()
    {
        if (_isInputRegistered)
        {
            HotkeyInterop.UnregisterHotKey(_windowHandle, HOTKEY_ID_INPUT);
            _isInputRegistered = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == HotkeyInterop.WM_HOTKEY)
        {
            var id = wParam.ToInt32();
            if (id == HOTKEY_ID_OUTPUT)
            {
                HotkeyPressed?.Invoke();
                handled = true;
            }
            else if (id == HOTKEY_ID_INPUT)
            {
                InputHotkeyPressed?.Invoke();
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        UnregisterInput();
        _source?.RemoveHook(WndProc);
    }
}
